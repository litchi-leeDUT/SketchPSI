using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Diagnostics;
public static partial class BandPsi {
    // SHA random oracle or public-keyed ideal cipher for the matrix. See the v4 proof.
    const int Dim=1824, Group=6, Tile=1024, Stripe=96;
    static ushort[] Ternary(int size){
        var buf=new byte[8192];var result=new ushort[size];int i=0;
        while(i<size){
            RandomNumberGenerator.Fill(buf);
            foreach(byte x in buf){if(x==255)continue;result[i++]=(ushort)(x%3-1);if(i==size)break;}
        }
        CryptographicOperations.ZeroMemory(buf);return result;
    }
    // Stream one 96-column stripe at a time. The old path materialized a
    // 3.7 MiB row tile in L3 and then read it back; the stripe buffer is 192 KiB
    // and stays in L2 while the dot products consume it.
    sealed class QueryWorker : IDisposable {
        public PublicRows rows;
        public ushort[] buf=new ushort[Tile*Stripe];
        public Vector256<ushort>[] sums=new Vector256<ushort>[Tile];
        public QueryWorker(byte[] key){rows=new PublicRows(key);}
        public void Dispose()=>rows.Dispose();
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static ushort[] Query(byte[] key,ushort[] secret,byte[] pick){
        var b=Ternary(pick.Length);
        if(!useIC){
            Parallel.For(0,(pick.Length+Tile-1)/Tile,workers,()=>new PublicRows(key),(k,loop,p)=>{
                int start=k*Tile,count=Math.Min(pick.Length-start,Tile);
                p.Fill(start,count);
                for(int i=0;i<count;i++){
                    var sum=Vector256<ushort>.Zero;
                    for(int d=0;d<Dim;d+=16)sum+=Vector256.LoadUnsafe(ref secret[d])*Vector256.LoadUnsafe(ref p.mat[i*Dim+d]);
                    int pos=start+i;
                    b[pos]=(ushort)(b[pos]+Vector256.Sum(sum)+(pick[pos]<<15));
                }
                return p;
            },p=>p.Dispose());
            return b;
        }
        Parallel.For(0,(pick.Length+Tile-1)/Tile,workers,()=>new QueryWorker(key),(k,loop,q)=>{
            int start=k*Tile,count=Math.Min(pick.Length-start,Tile);
            Array.Clear(q.sums,0,count);
            for(int d=0;d<Dim;d+=Stripe){
                q.rows.Stripes(q.buf,start,count,d,Dim/8);
                for(int i=0;i<count;i++){
                    var acc=q.sums[i];
                    for(int j=0;j<Stripe;j+=16)
                        acc+=Vector256.LoadUnsafe(ref secret[d+j])*Vector256.LoadUnsafe(ref q.buf[i*Stripe+j]);
                    q.sums[i]=acc;
                }
            }
            for(int i=0;i<count;i++){
                int pos=start+i;
                b[pos]=(ushort)(b[pos]+Vector256.Sum(q.sums[i])+(pick[pos]<<15));
            }
            return q;
        },q=>q.Dispose());
        return b;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Plus96(ushort[] x,int o,ushort[] y,int r){
        ref ushort a=ref x[o];ref ushort b=ref y[r];
        (Vector256.LoadUnsafe(ref a)+Vector256.LoadUnsafe(ref b)).StoreUnsafe(ref a);
        (Vector256.LoadUnsafe(ref a,16)+Vector256.LoadUnsafe(ref b,16)).StoreUnsafe(ref a,16);
        (Vector256.LoadUnsafe(ref a,32)+Vector256.LoadUnsafe(ref b,32)).StoreUnsafe(ref a,32);
        (Vector256.LoadUnsafe(ref a,48)+Vector256.LoadUnsafe(ref b,48)).StoreUnsafe(ref a,48);
        (Vector256.LoadUnsafe(ref a,64)+Vector256.LoadUnsafe(ref b,64)).StoreUnsafe(ref a,64);
        (Vector256.LoadUnsafe(ref a,80)+Vector256.LoadUnsafe(ref b,80)).StoreUnsafe(ref a,80);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void AddSix(ushort[] x,int o,Vector256<ushort> s0,Vector256<ushort> s1,Vector256<ushort> s2,Vector256<ushort> s3,Vector256<ushort> s4,Vector256<ushort> s5){
        (Vector256.LoadUnsafe(ref x[o])+s0).StoreUnsafe(ref x[o]);
        (Vector256.LoadUnsafe(ref x[o],16)+s1).StoreUnsafe(ref x[o],16);
        (Vector256.LoadUnsafe(ref x[o],32)+s2).StoreUnsafe(ref x[o],32);
        (Vector256.LoadUnsafe(ref x[o],48)+s3).StoreUnsafe(ref x[o],48);
        (Vector256.LoadUnsafe(ref x[o],64)+s4).StoreUnsafe(ref x[o],64);
        (Vector256.LoadUnsafe(ref x[o],80)+s5).StoreUnsafe(ref x[o],80);
    }
    sealed class HintWorker : IDisposable {
        public PublicRows rows;
        public ushort[] local,table=new ushort[64*Stripe];
        public int groups;
        // Per worker: row indices grouped by 6-bit pattern for every check
        // group, plus the 64 bucket boundaries. Regrouping is done once per
        // tile and reused for all 19 column stripes.
        int[] order,bounds;
        public HintWorker(byte[] key,int groupCount){rows=new PublicRows(key);groups=groupCount;local=new ushort[Dim*groups*Group];order=new int[groups*Tile];bounds=new int[groups*65];}
        public void Dispose()=>rows.Dispose();
        // Partition the A rows by 6-bit patterns. Regrouping lets each bucket
        // be accumulated in registers and written to the six outputs once,
        // instead of read-modify-writing a 12 KiB table for every input row.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Accumulate(int start,int n,byte[] bits){
            int count=Math.Min(n-start,Tile);
            if(!useIC){
                rows.Fill(start,count);
                for(int d=0;d<Dim;d+=Stripe){
                    for(int g=0;g<groups;g++){
                        Array.Clear(table);
                        int pos=g*n+start;
                        for(int i=0;i<count;i++)Plus96(table,bits[pos+i]*Stripe,rows.mat,i*Dim+d);
                        for(int j=Group-1;j>=0;j--){
                            int stride=1<<j,outPos=(g*Group+j)*Dim+d;
                            for(int k=0;k<stride;k++){
                                int off=(k+stride)*Stripe;
                                Plus96(local,outPos,table,off);
                                if(j>0)Plus96(table,k*Stripe,table,off);
                            }
                        }
                    }
                }
                return;
            }
            Span<int> cursor=stackalloc int[64];
            for(int g=0;g<groups;g++){
                int bo=g*65;Array.Clear(bounds,bo,65);
                int pos=g*n+start;
                for(int i=0;i<count;i++)bounds[bo+1+bits[pos+i]]++;
                for(int b=0;b<64;b++)bounds[bo+b+1]+=bounds[bo+b];
                for(int b=0;b<64;b++)cursor[b]=bounds[bo+b];
                int oo=g*Tile;
                for(int i=0;i<count;i++){int b=bits[pos+i];order[oo+cursor[b]++]=i;}
            }
            for(int d=0;d<Dim;d+=Stripe){
                rows.Stripes(rows.mat,start,count,d,Dim/8);
                for(int g=0;g<groups;g++){
                    int outBase=(g*Group)*Dim+d;
                    int bo=g*65,oo=g*Tile;
                    for(int b=0;b<64;b++){
                        int p0=bounds[bo+b],p1=bounds[bo+b+1];
                        if(p0==p1)continue;
                        Vector256<ushort> s0=default,s1=default,s2=default,s3=default,s4=default,s5=default;
                        for(int t=p0;t<p1;t++){
                            ref ushort r=ref rows.mat[order[oo+t]*Stripe];
                            s0+=Vector256.LoadUnsafe(ref r);
                            s1+=Vector256.LoadUnsafe(ref r,16);
                            s2+=Vector256.LoadUnsafe(ref r,32);
                            s3+=Vector256.LoadUnsafe(ref r,48);
                            s4+=Vector256.LoadUnsafe(ref r,64);
                            s5+=Vector256.LoadUnsafe(ref r,80);
                        }
                        if((b&1)!=0)AddSix(local,outBase,s0,s1,s2,s3,s4,s5);
                        if((b&2)!=0)AddSix(local,outBase+Dim,s0,s1,s2,s3,s4,s5);
                        if((b&4)!=0)AddSix(local,outBase+2*Dim,s0,s1,s2,s3,s4,s5);
                        if((b&8)!=0)AddSix(local,outBase+3*Dim,s0,s1,s2,s3,s4,s5);
                        if((b&16)!=0)AddSix(local,outBase+4*Dim,s0,s1,s2,s3,s4,s5);
                        if((b&32)!=0)AddSix(local,outBase+5*Dim,s0,s1,s2,s3,s4,s5);
                    }
                }
            }
        }
    }
    static ushort[] Hint(byte[] key,byte[] bits,int n){
        int groups=bits.Length/n;
        var hint=new ushort[Dim*groups*Group];
        Parallel.For(0,(n+Tile-1)/Tile,workers,()=>new HintWorker(key,groups),(k,loop,h)=>{
            h.Accumulate(k*Tile,n,bits);return h;
        },h=>{
            lock(hint)for(int j=0;j<hint.Length;j++)hint[j]+=h.local[j];
            h.Dispose();
        });
        return hint;
    }
}
