using System;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

public static partial class BandPsi {
    // w = X^((2^64-1)/3) modulo X^64+X^4+X^3+X+1.
    const ulong Omega=0x19c9369f278adc02UL;
    // Ternary transform. No inverse is needed. Applying it to the
    // syndrome instead of transmitting coefficients is a bijection.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Stage(Pair[] v,int h,int first,int end){
        for(int r=first;r<end;r+=3*h){
            for(int i=r;i<r+h;i++){
                Pair x=v[i],b=v[i+h],c=v[i+2*h],s=b^c;
                Pair z=x^s.Times(Omega);
                v[i]=x^s;v[i+h]=z^c;v[i+2*h]=z^b;
            }
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Stage(ulong[] v,int h,int first,int end){
        for(int r=first;r<end;r+=3*h){
            for(int i=r;i<r+h;i++){
                ulong x=v[i],b=v[i+h],c=v[i+2*h],s=b^c;
                ulong z=x^Mul(Omega,s);
                v[i]=x^s;v[i+h]=z^c;v[i+2*h]=z^b;
            }
        }
    }
    static void Transform(Pair[] v,ulong[] u,int size){
        int tile=Math.Min(size,2187);
        Parallel.For(0,size/tile,workers,k=>{
            int l=k*tile,r=l+tile;
            for(int h=1;h<tile;h*=3){
                Stage(v,h,l,r);
                if(u!=null)Stage(u,h,l,r);
            }
        });
        for(int h=tile;h<size;h*=3){
            int span=h;
            Parallel.For(0,size/(3*span),workers,k=>{
                int l=k*(3*span),r=l+3*span;
                Stage(v,span,l,r);
                if(u!=null)Stage(u,span,l,r);
            });
        }
    }
    static void Combine(ulong[] a,Pair[] v0,Pair[] v1,ulong[] u0,ulong[] u1,int m){
        Parallel.For(0,(m+4095)/4096,workers,k=>{
            int end=Math.Min(m,4096*(k+1));
            for(int i=k*4096;i<end;i++){
                v0[i]^=v1[i].Times(a[i]);
                if(u0!=null)u0[i]^=Mul(a[i],u1[i]);
            }
        });
    }
}
