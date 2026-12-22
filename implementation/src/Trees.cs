using System;
using System.Buffers;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using X86AES=System.Runtime.Intrinsics.X86.Aes;
using System.Numerics;

public static partial class BandPsi {
    // All keys are public. Matrix uses sid, other permutations use distinct XOR offsets.
    sealed class IKey {
        readonly Vector128<byte>[] rk=new Vector128<byte>[11];
        public IKey(Pair sid,ulong id) {
            var ks=AesSchedule(Vector128.Create(sid.L^id,sid.H^0x3556454143495053UL).AsByte());
            for(int i=0;i<11;i++)rk[i]=ks[i];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector128<byte> Enc(Vector128<byte> x){
            x^=rk[0];
            for(int i=1;i<10;i++)x=AesEnc(x,rk[i]);
            return AesEncLast(x,rk[10]);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Eight(ref Vector128<byte> input,ref Vector128<byte> output){
            var k=rk[0];
            var a0=Unsafe.Add(ref input,0)^k;
            var a1=Unsafe.Add(ref input,1)^k;
            var a2=Unsafe.Add(ref input,2)^k;
            var a3=Unsafe.Add(ref input,3)^k;
            var a4=Unsafe.Add(ref input,4)^k;
            var a5=Unsafe.Add(ref input,5)^k;
            var a6=Unsafe.Add(ref input,6)^k;
            var a7=Unsafe.Add(ref input,7)^k;
            for(int i=1;i<10;i++){
                k=rk[i];
                a0=AesEnc(a0,k);
                a1=AesEnc(a1,k);
                a2=AesEnc(a2,k);
                a3=AesEnc(a3,k);
                a4=AesEnc(a4,k);
                a5=AesEnc(a5,k);
                a6=AesEnc(a6,k);
                a7=AesEnc(a7,k);
            }
            k=rk[10];
            Unsafe.Add(ref output,0)=AesEncLast(a0,k);
            Unsafe.Add(ref output,1)=AesEncLast(a1,k);
            Unsafe.Add(ref output,2)=AesEncLast(a2,k);
            Unsafe.Add(ref output,3)=AesEncLast(a3,k);
            Unsafe.Add(ref output,4)=AesEncLast(a4,k);
            Unsafe.Add(ref output,5)=AesEncLast(a5,k);
            Unsafe.Add(ref output,6)=AesEncLast(a6,k);
            Unsafe.Add(ref output,7)=AesEncLast(a7,k);
        }
    }
    static Vector128<byte> V(Pair p)=>Vector128.Create(p.L,p.H).AsByte();
    static Pair P(Vector128<byte> x)=>Unsafe.As<Vector128<byte>,Pair>(ref x);
    // J(a,b)=(b,a+b). Both J and J+I are invertible. The identity
    // feed-forward would expose the inverse of an inner right sibling.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<byte> Twist(Vector128<byte> x)=>AesTwist(x);
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void EmitTree(Pair master,int g,int slot,Pair sid,int hole,Pair root,Pair baseShare,
                 Pair[] cot,Pair[] ct,Pair[] end,Pair[] dst,Vector128<byte>[] scratch){
        int depth=Levels,size=Capacity,off=slot*size,path=0;
        bool rx=hole>=0;
        var tmp=scratch;tmp[0]=V(root);
        ulong keyBase=0x100000000UL|((ulong)g<<8);
        Span<Vector128<byte>> a=stackalloc Vector128<byte>[8],b=stackalloc Vector128<byte>[8];
        for(int j=0;j<depth;j++){
            bool last=j==depth-1;
            var lk=new IKey(master,keyBase+(uint)j);
            var rk=last?new IKey(master,keyBase+32):null;
            var lsum=Vector128<byte>.Zero;var rsum=lsum;
            int top=1<<j;
            if(top<8){
                for(int k=top-1;k>=0;k--){
                    var x=tmp[k];var l=lk.Enc(x)^Twist(x);var r=l^x;
                    tmp[2*k]=l;tmp[2*k+1]=r;lsum^=l;rsum^=r;
                }
            }else{
                for(int k=top-8;k>=0;k-=8){
                    lk.Eight(ref tmp[k],ref a[0]);
                    if(last)rk.Eight(ref tmp[k],ref b[0]);
                    for(int i=7;i>=0;i--){
                        var x=tmp[k+i];
                        var l=last?a[i]^x:a[i]^Twist(x);var r=last?b[i]^x:l^x;
                        tmp[2*(k+i)]=l;tmp[2*(k+i)+1]=r;lsum^=l;rsum^=r;
                    }
                }
            }
            int idx=g*depth+j,pos=slot*(depth+1)+j;
            if(rx){
                // Remove both outputs of the dummy parent.
                lsum^=tmp[path*2];rsum^=tmp[path*2+1];
                int c=(hole>>(depth-1-j))&1;
                Pair parity=last?ct[pos+c]^HashSeed(sid,0x4c415354,(ulong)(2*idx+c),cot[idx]):ct[pos]^cot[idx];
                path=path*2+c;tmp[path^1]=V(parity)^(c==0?rsum:lsum);tmp[path]=default;
            }else if(last){
                ct[pos]=P(rsum)^HashSeed(sid,0x4c415354,(ulong)(2*idx),cot[idx]);
                ct[pos+1]=P(lsum)^HashSeed(sid,0x4c415354,(ulong)(2*idx+1),cot[idx]^root);
            }else ct[pos]=P(rsum)^cot[idx];
        }
        var lo=new IKey(master,keyBase+33);
        var acc=Vector128<byte>.Zero;
        for(int k=0;k<size;k+=8){
            lo.Eight(ref tmp[k],ref a[0]);
            for(int j=0;j<8;j++){
                var v=a[j]^tmp[k+j];acc^=v;dst[off+k+j]=P(v);
            }
        }
        if(!rx)end[slot]=baseShare^P(acc);
        else dst[off+hole]^=baseShare^P(acc)^end[slot];
    }
}
