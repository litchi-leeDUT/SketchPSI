using System;
using System.IO;
using System.Text;
using System.Numerics;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Runtime.Intrinsics;
using System.Runtime.InteropServices;
public static partial class BandPsi {
    // If starts are spaced 'step' columns apart, any connected row set with
    // D possible starts in its envelope covers width + step*(D-1) columns.
    // Integer certificate for the finite rank-failure bound with s=j/1000.
    public static bool Certificate(int n,int slots,int width,int step,int j,int bits){
        if(width<step||width>slots||step<=0||j<=0||j>1000||bits<1)return false;
        BigInteger M=(slots-width)/step+1, den=1000, h=j;
        BigInteger num=h*(2*step*den*M-(2*den+h)*n);
        BigInteger div=den*(2*den+h)*M;
        return num>0 && (M*div*BigInteger.Pow(den,width-step)<<bits)
               <=num*BigInteger.Pow(den+h,width-step);
    }
    sealed class Config {
        public int n,m,words,bins,low,j;
        public int Width=>words*64;
        public int segments=1;
        public int Starts=>m/64-segments*(words-1);
        public int Effective=>m-64*(segments-1)*(words-1);
        public int TagWords=>(int)(((long)n*(low+1)+bins+63)/64);
        public bool gauss;
        public Config(int size,int permille,bool quadratic=false,int budget=46){
            Require(size>=1 && size<=(1<<20),"set sizes from 1 to 2^20");
            n=size; bins=(9*n+7)/8;low=40+BitOperations.Log2((uint)(n-1))+((n==1)?0:1);
            if(permille==0) permille=n<4096?500:n<32768?250:n<65536?100:50;
            Require(permille>=5&&permille<=1000,"overhead in permille 5..1000 or 0 for auto");
            m=64*(int)(((long)n*(1000+permille)+63999)/64000);
            m=Math.Max(m,64*((n+64+63)/64));
            if(quadratic&&size>=(1<<18)&&permille>=20){segments=4;m=(m+255)&~255;}
            for(words=1;words<=Math.Min(64,m/64/segments);words++){
                double best=-10000;
                if(quadratic){
                    for(int h=1;h<=1000;h++){
                        double score=GaussianScore(n,Starts,Width,h);
                        if(score>best){best=score;j=h;}
                    }
                    if(best>=47 && GaussianCertificate(n,Effective,Width,j,47)){gauss=true;return;}
                    continue;
                }
                for(int h=1;h<=1000;h++){
                    double s=h/1000.0,g=s*(128/(2+s)-(double)n/Starts);
                    if(g<=0)continue;
                    double score=(Width-64)*Math.Log2(1+s)+Math.Log2(g/Starts);
                    if(score>best){best=score;j=h;}
                }
                if(best>=budget && Certificate(n,m,Width,64,j,budget))return;
            }
            if(m<=4096){words=m/64;j=0;Require(m-n>=64,"dense fallback");return;}
            throw new ArgumentException("No certified width <=4096. Increase permille or use auto.");
        }
    }
    public static string Profile(int n,int permille) {
        var p=new Config(n,permille);
        return string.Join(",",n,permille,p.m,p.Width,p.Starts,p.j,p.bins,p.low,p.TagWords*8);
    }
    // Raw UTF-8 keys are compared with ordinal set semantics. Digesting gives a
    // fixed length item representation, also bound into the final label hash.
    struct Item : IEquatable<Item>{
        public Pair a,b;
        public bool Equals(Item z)=>a.Same(z.a)&&b.Same(z.b);
        public override bool Equals(object v)=>v is Item z && Equals(z);
        public override int GetHashCode()=>HashCode.Combine(a.L,a.H,b.L,b.H);
    }
    static (Item[],string[]) Load(string file,bool receiver){
        var unique=new HashSet<Item>();var list=new List<Item>();
        List<string> lines=receiver?new List<string>():null;
        foreach(string line in File.ReadLines(file,new UTF8Encoding(false,true))){
            Require(line.Length>0,"empty input line");
            var hash=Hash256(1,Encoding.UTF8.GetBytes(line));
            var id=new Item{a=Take(hash),b=Take(hash,16)};
            Require(unique.Add(id),"duplicate item");
            list.Add(id);lines?.Add(line);
            Require(list.Count<=1<<20,"set size");
        }
        return (list.ToArray(),lines?.ToArray());
    }
    sealed class Band {
        public ulong[] rows,values; public int[] starts;
        public long eliminations;
        public Band(Config p){rows=new ulong[p.n*p.words];values=new ulong[p.n];starts=new int[p.n];}
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public void Fill(Config p,Item[] items,Pair sid,ulong domain=0){
            Parallel.For(0,p.n,workers,i=>{
                // One independent RO block supplies start, value and 384 row bits.
                Span<byte> b=stackalloc byte[68],d=stackalloc byte[64];
                Frame(b,17);Put(b,4,sid);Put(b,20,items[i].a);Put(b,36,items[i].b);
                Put64(b,52,domain);ulong trial=0,range=(ulong)p.Starts,cut=(0UL-range)%range;
                do{Put64(b,60,trial++);SHA512.HashData(b,d);}while(U64(d,0)<cut);
                int r=(int)(U64(d,0)%range),segment=r/(p.Starts/p.segments);
                starts[i]=r+segment*(p.words-1);values[i]=U64(d,8);
                var dst=MemoryMarshal.AsBytes(rows.AsSpan(i*p.words,p.words));
                d.Slice(16,Math.Min(48,dst.Length)).CopyTo(dst);
                b[3]=18;
                for(int k=48;k<dst.Length;k+=64){
                    Put64(b,60,(ulong)k);SHA512.HashData(b,d);
                    d[..Math.Min(64,dst.Length-k)].CopyTo(dst[k..]);
                }
            });
        }
        static void XorPivot(ulong[] v,int k,ulong[] a,int off,int length){
            int j=0;
            if(Vector256.IsHardwareAccelerated){
                for(;j+4<=length;j+=4){
                    var x=Vector256.LoadUnsafe(ref v[k+j])^Vector256.LoadUnsafe(ref a[off+j]);
                    x.StoreUnsafe(ref v[k+j]);
                }
            }
            for(;j<length;j++)v[k+j]^=a[off+j];
        }
        // Ascending starts ensure no previously stored pivot can extend to the
        // right of the current row. The first active WORD is aligned, not the bit.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        public ulong[] Solve(Config p,bool verify){
            int w=p.words;
            var buckets=new int[p.m/64];var next=new int[p.n];
            for(int i=0;i<p.n;i++){int s=starts[i];next[i]=buckets[s];buckets[s]=i+1;}
            var matrix=new ulong[p.m*w];var rhs=new ulong[p.m];
            var len=new byte[p.m];
            Parallel.For(0,p.segments,workers,part=>{
            var v=new ulong[w];long ops=0;
            int left=part*(p.m/p.segments),right=left+p.m/p.segments;
            for(int s=left/64;s<right/64-w+1;s++) for(int t=buckets[s];t!=0;t=next[t-1]){
                Array.Copy(rows,(t-1)*w,v,0,w);
                int k=0;ulong y=values[t-1];
                while(true){
                    while(k<w&&v[k]==0)k++;
                    if(k==w)throw new InvalidDataException("rank deficient; abort without retry");
                    int pivot=((s+k)<<6)+BitOperations.TrailingZeroCount(v[k]);
                    if(len[pivot]==0){
                        len[pivot]=(byte)(w-k);
                        Array.Copy(v,k,matrix,pivot*w,w-k);rhs[pivot]=y;break;
                    }
                    if(len[pivot]>w-k)throw new InvalidOperationException("invalid pivot span");
                    XorPivot(v,k,matrix,pivot*w,len[pivot]);y^=rhs[pivot];ops++;
                }
            }
            System.Threading.Interlocked.Add(ref eliminations,ops);
            for(int i=right-1;i>=left;i--)if(len[i]!=0){
                ulong y=rhs[i];rhs[i]=0;
                rhs[i]=y^Dot(matrix,i*w,len[i],rhs,i&~63);
            }
            });
            if(verify)Parallel.For(0,p.n,workers,i=>
                Require(Dot(rows,i*w,w,rhs,starts[i]*64)==values[i],"incorrect OKVS decode"));
            return rhs;
        }
        public ulong Lookup(Config p,int i,ulong[] v)=>Dot(rows,i*p.words,p.words,v,starts[i]*64);
        static ulong Dot(ulong[] a,int b,int len,ulong[] v,int start){
            ulong r=0;
            for(int j=0;j<len;j++){
                ulong mask=a[b+j];int off=start+64*j;
                while(mask!=0){r^=v[off+BitOperations.TrailingZeroCount(mask)];mask&=mask-1;}
            }
            return r;
        }
        public Pair Decode(Config p,int i,Pair[] v){
            Pair r=default;
            for(int j=0;j<p.words;j++){
                ulong mask=rows[i*p.words+j];int off=64*(starts[i]+j);
                while(mask!=0){r^=v[off+BitOperations.TrailingZeroCount(mask)];mask&=mask-1;}
            }
            return r;
        }
    }
}

