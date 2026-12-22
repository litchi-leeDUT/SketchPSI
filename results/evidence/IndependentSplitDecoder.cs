using System;
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
public static partial class BandPsi {
    const int Limit=4, Pchecks=324, Pgroups=Pchecks/Group;
    const uint Mask20=(1u<<20)-1;
    // GF(2^20) with x^20+x^3+1. Locator zero is valid.
    static uint Slow20(uint a,uint b){
        uint z=0;
        for(int i=0;i<20;i++){
            z^=a&(0u-(b&1));b>>=1;
            a=((a<<1)&Mask20)^(9u&(0u-(a>>19)));
        }
        return z;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint F20(uint a,uint b){
        if(!Pclmulqdq.IsSupported)return Slow20(a,b);
        ulong x=Pclmulqdq.CarrylessMultiply(Vector128.CreateScalar((ulong)a),Vector128.CreateScalar((ulong)b),0).GetElement(0);
        ulong h=x>>20;
        x=(x&Mask20)^h^(h<<3);h=x>>20;
        return (uint)((x&Mask20)^h^(h<<3));
    }
    static uint Inverse20(uint a){
        Require(a!=0,"GF20 inverse");
        uint b=1;
        for(int i=0;i<19;i++){a=F20(a,a);b=F20(b,a);}
        return b;
    }
    static bool Solve20(uint[,] a,int n,out uint[] x){
        x=new uint[n];
        for(int i=0;i<n;i++){
            int p=i;while(p<n&&a[p,i]==0)p++;
            if(p==n)return false;
            if(p!=i)for(int k=i;k<=n;k++)(a[p,k],a[i,k])=(a[i,k],a[p,k]);
            uint b=Inverse20(a[i,i]);
            for(int k=i;k<=n;k++)a[i,k]=F20(b,a[i,k]);
            for(int j=0;j<n;j++)if(i!=j){
                uint v=a[j,i];
                for(int k=i;k<=n;k++)a[j,k]^=F20(v,a[i,k]);
            }
        }
        for(int i=0;i<n;i++)x[i]=a[i,n];
        return true;
    }
    static bool Amplitudes(uint[] s,int[] roots,out uint[] values){
        int t=roots.Length;
        var v=new uint[t,t+1];
        for(int j=0;j<t;j++){
            uint a=1;
            for(int i=0;i<t;i++){v[i,j]=a;a=F20(a,(uint)roots[j]);}
            v[j,t]=s[j];
        }
        if(!Solve20(v,t,out values))return false;
        var c=new uint[s.Length];
        for(int j=0;j<t;j++){
            uint y=values[j];
            for(int i=0;i<c.Length;i++){c[i]^=y;y=F20(y,(uint)roots[j]);}
        }
        return s.AsSpan().SequenceEqual(c);
    }
    static bool Locate20(uint[] s,byte[] pick,out int[] roots,out uint[] v){
        roots=Array.Empty<int>();v=Array.Empty<uint>();
        bool zero=true;foreach(uint c in s)zero&=c==0;
        if(zero)return true;
        for(int t=s.Length/2;t>=1;t--){
            var h=new uint[t,t+1];
            for(int i=0;i<t;i++)for(int j=0;j<=t;j++)h[i,j]=s[i+j];
            if(!Solve20(h,t,out var a))continue;
            var candidate=new int[t];int found=0;
            for(int i=0;i<pick.Length&&found<t;i++)if(pick[i]!=0){
                uint y=1;for(int j=t-1;j>=0;j--)y=F20(y,(uint)i)^a[j];
                if(y==0)candidate[found++]=i;
            }
            if(found!=t||!Amplitudes(s,candidate,out v))continue;
            roots=candidate;return true;
        }
        return false;
    }
    // First 8 equations locate up to 4 errors in the low halves. Difference
    // the next 4 equations once per known location. The residual exposes any
    // missed high-only errors, provided |known|+2*|missed| <= 4.
    static bool RepairSplit(uint[] s,byte[] pick,ulong[] predicted,out int count){
        count=0;
        if(!Locate20(s[..(2*Limit)],pick,out var lowRoots,out var lo))return false;
        if(!Locate20(s[(2*Limit)..(4*Limit)],pick,out var highRoots,out var hi))return false;
        for(int j=0;j<lowRoots.Length;j++)predicted[lowRoots[j]]^=lo[j];
        for(int j=0;j<highRoots.Length;j++)predicted[highRoots[j]]^=((ulong)hi[j]<<20);
        count=lowRoots.Length+highRoots.Length;return true;
    }
    static void XorSplit(Span<uint> words,int i,ulong val){
        uint a=(uint)val&Mask20,b=(uint)(val>>20);
        for(int j=0;j<2*Limit;j++){words[j]^=a;a=F20(a,(uint)i);}
        for(int j=0;j<2*Limit;j++){words[2*Limit+j]^=b;b=F20(b,(uint)i);}
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static byte[] SplitBits(ulong[] values){
        int n=values.Length;
        var result=new byte[Pgroups*n];
        Parallel.For(0,(n+Tile-1)/Tile,workers,k=>{
            Span<uint> v=stackalloc uint[4*Limit];
            for(int i=k*Tile;i<Math.Min(n,(k+1)*Tile);i++){
                v.Clear();XorSplit(v,i,values[i]);
                for(int j=0;j<5;j++){
                    ulong h=v[3*j]|((ulong)v[3*j+1]<<20)|((ulong)v[3*j+2]<<40);
                    for(int k2=0;k2<10;k2++){result[(j*10+k2)*n+i]=(byte)(h&63);h>>=6;}
                }
                // Word 15 occupies bits 300..319; the final two 6-bit groups
                // are zero-padded, giving 324 checks and 54 groups.
                ulong tail=v[15];
                for(int k2=0;k2<4;k2++){result[(50+k2)*n+i]=(byte)(tail&63);tail>>=6;}
            }
        });
        return result;
    }
}
