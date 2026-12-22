using System;
using System.Runtime.Intrinsics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using X86AES=System.Runtime.Intrinsics.X86.Aes;
using System.Security.Cryptography;
public static partial class BandPsi {
    // Byte framing: 'S', 'P', version, purpose. Frames 1..12 use SHA-256,
    // 13..15 and 17..18 use SHA-512. Within a purpose, fields have fixed offsets.
    static void Frame(Span<byte> b,byte type){
        b[0]=83;b[1]=80;b[2]=3;b[3]=type;
    }
    static void Hash256(byte type,ReadOnlySpan<byte> x,Span<byte> h){
        int len=checked(x.Length+4);
        Span<byte> b=len<=256?stackalloc byte[len]:new byte[len];
        Frame(b,type);x.CopyTo(b[4..]);SHA256.HashData(b,h);
    }
    static byte[] Hash256(byte type,ReadOnlySpan<byte> x){
        var h=new byte[32];Hash256(type,x,h);return h;
    }
    static byte[] MatrixKey(Pair sid){
        var r=new byte[16];Put(r,0,sid);return r;
    }
    // Public matrix only. Public sid is the key, modelled as a fresh
    // ideal permutation. No secret-key PRG claim is made for this stream.
    static bool useIC=true;
    sealed class PublicRows : IDisposable {
        readonly byte[] session;
        public ushort[] mat=new ushort[Tile*Dim];
        readonly Vector128<byte>[] rk=new Vector128<byte>[11];
        public PublicRows(byte[] seed){
            Require(seed.Length==16,"session");session=seed;
            if(!useIC)return;
            // Public key schedule, expanded once per worker (x86 AES-NI or portable AES).
            var ks=AesSchedule(Vector128.LoadUnsafe(ref seed[0]));
            for(int i=0;i<11;i++)rk[i]=ks[i];
        }
        // 12 consecutive counters per 96-word stripe, independently encryptable.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Stripes(ushort[] dest,int start,int count,int d,int step){
            ref byte dst=ref Unsafe.As<ushort,byte>(ref dest[0]);
            var init=Vector128.Create((ulong)start*(Dim/8)+(ulong)(d/8),0x3458505354414d41UL);
            var jump=Vector128.Create((ulong)step,0UL);
            for(int r=0;r<count;r++){
                var key=rk[0];
                var a0=(init+Vector128.Create(0UL,0UL)).AsByte()^key;
                var a1=(init+Vector128.Create(1UL,0UL)).AsByte()^key;
                var a2=(init+Vector128.Create(2UL,0UL)).AsByte()^key;
                var a3=(init+Vector128.Create(3UL,0UL)).AsByte()^key;
                var a4=(init+Vector128.Create(4UL,0UL)).AsByte()^key;
                var a5=(init+Vector128.Create(5UL,0UL)).AsByte()^key;
                var a6=(init+Vector128.Create(6UL,0UL)).AsByte()^key;
                var a7=(init+Vector128.Create(7UL,0UL)).AsByte()^key;
                var a8=(init+Vector128.Create(8UL,0UL)).AsByte()^key;
                var a9=(init+Vector128.Create(9UL,0UL)).AsByte()^key;
                var a10=(init+Vector128.Create(10UL,0UL)).AsByte()^key;
                var a11=(init+Vector128.Create(11UL,0UL)).AsByte()^key;
                for(int j=1;j<10;j++){
                    key=rk[j];
                    a0=AesEnc(a0,key);
                    a1=AesEnc(a1,key);
                    a2=AesEnc(a2,key);
                    a3=AesEnc(a3,key);
                    a4=AesEnc(a4,key);
                    a5=AesEnc(a5,key);
                    a6=AesEnc(a6,key);
                    a7=AesEnc(a7,key);
                    a8=AesEnc(a8,key);
                    a9=AesEnc(a9,key);
                    a10=AesEnc(a10,key);
                    a11=AesEnc(a11,key);
                }
                key=rk[10];init+=jump;
                AesEncLast(a0,key).StoreUnsafe(ref dst,0);
                AesEncLast(a1,key).StoreUnsafe(ref dst,16);
                AesEncLast(a2,key).StoreUnsafe(ref dst,32);
                AesEncLast(a3,key).StoreUnsafe(ref dst,48);
                AesEncLast(a4,key).StoreUnsafe(ref dst,64);
                AesEncLast(a5,key).StoreUnsafe(ref dst,80);
                AesEncLast(a6,key).StoreUnsafe(ref dst,96);
                AesEncLast(a7,key).StoreUnsafe(ref dst,112);
                AesEncLast(a8,key).StoreUnsafe(ref dst,128);
                AesEncLast(a9,key).StoreUnsafe(ref dst,144);
                AesEncLast(a10,key).StoreUnsafe(ref dst,160);
                AesEncLast(a11,key).StoreUnsafe(ref dst,176);
                dst=ref Unsafe.Add(ref dst,192);
            }
        }
        public void Fill(int start,int rows){
            if(useIC){
                Stripes(mat,start,rows*(Dim/Stripe),0,Stripe/8);return;
            }
            var b=Bytes(mat).Slice(0,rows*Dim*2);
            Span<byte> input=stackalloc byte[28];Frame(input,13);session.AsSpan().CopyTo(input[4..]);
            ulong ctr=(ulong)start*(Dim/32);
            for(int i=0;i<b.Length;i+=64){
                Put64(input,20,ctr++);SHA512.HashData(input,b.Slice(i,64));
            }
        }
        public void Dispose(){}
    }
    static void StreamBytes(Pair sid,int kind,int group,int k,Pair seed,ulong counter,Span<byte> dest){
        Span<byte> b=stackalloc byte[52];Frame(b,14);Put(b,4,sid);
        Put64(b,20,((ulong)kind<<48)|((ulong)group<<16)|(uint)k);Put(b,28,seed);
        Require(dest.Length%64==0,"stream size");
        for(int i=0;i<dest.Length;i+=64){
            Put64(b,44,counter++);SHA512.HashData(b,dest.Slice(i,64));
        }
    }
    static byte[] LeafStream(Pair sid,int kind,int group,int k,Pair seed,int count){
        var v=new byte[(count+63)&~63];StreamBytes(sid,kind,group,k,seed,0,v);return v;
    }
}

