using System;
using System.Runtime.Intrinsics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using X86AES=System.Runtime.Intrinsics.X86.Aes;

public static partial class BandPsi {
    // Portable AES-128 used when x86 AES-NI is not available (e.g. arm64).
    static readonly byte[] AesSbox = new byte[256]{
        0x63,0x7c,0x77,0x7b,0xf2,0x6b,0x6f,0xc5,0x30,0x01,0x67,0x2b,0xfe,0xd7,0xab,0x76,
        0xca,0x82,0xc9,0x7d,0xfa,0x59,0x47,0xf0,0xad,0xd4,0xa2,0xaf,0x9c,0xa4,0x72,0xc0,
        0xb7,0xfd,0x93,0x26,0x36,0x3f,0xf7,0xcc,0x34,0xa5,0xe5,0xf1,0x71,0xd8,0x31,0x15,
        0x04,0xc7,0x23,0xc3,0x18,0x96,0x05,0x9a,0x07,0x12,0x80,0xe2,0xeb,0x27,0xb2,0x75,
        0x09,0x83,0x2c,0x1a,0x1b,0x6e,0x5a,0xa0,0x52,0x3b,0xd6,0xb3,0x29,0xe3,0x2f,0x84,
        0x53,0xd1,0x00,0xed,0x20,0xfc,0xb1,0x5b,0x6a,0xcb,0xbe,0x39,0x4a,0x4c,0x58,0xcf,
        0xd0,0xef,0xaa,0xfb,0x43,0x4d,0x33,0x85,0x45,0xf9,0x02,0x7f,0x50,0x3c,0x9f,0xa8,
        0x51,0xa3,0x40,0x8f,0x92,0x9d,0x38,0xf5,0xbc,0xb6,0xda,0x21,0x10,0xff,0xf3,0xd2,
        0xcd,0x0c,0x13,0xec,0x5f,0x97,0x44,0x17,0xc4,0xa7,0x7e,0x3d,0x64,0x5d,0x19,0x73,
        0x60,0x81,0x4f,0xdc,0x22,0x2a,0x90,0x88,0x46,0xee,0xb8,0x14,0xde,0x5e,0x0b,0xdb,
        0xe0,0x32,0x3a,0x0a,0x49,0x06,0x24,0x5c,0xc2,0xd3,0xac,0x62,0x91,0x95,0xe4,0x79,
        0xe7,0xc8,0x37,0x6d,0x8d,0xd5,0x4e,0xa9,0x6c,0x56,0xf4,0xea,0x65,0x7a,0xae,0x08,
        0xba,0x78,0x25,0x2e,0x1c,0xa6,0xb4,0xc6,0xe8,0xdd,0x74,0x1f,0x4b,0xbd,0x8b,0x8a,
        0x70,0x3e,0xb5,0x66,0x48,0x03,0xf6,0x0e,0x61,0x35,0x57,0xb9,0x86,0xc1,0x1d,0x9e,
        0xe1,0xf8,0x98,0x11,0x69,0xd9,0x8e,0x94,0x9b,0x1e,0x87,0xe9,0xce,0x55,0x28,0xdf,
        0x8c,0xa1,0x89,0x0d,0xbf,0xe6,0x42,0x68,0x41,0x99,0x2d,0x0f,0xb0,0x54,0xbb,0x16};
    static readonly byte[] AesRcon={0x00,0x01,0x02,0x04,0x08,0x10,0x20,0x40,0x80,0x1b,0x36};
    static byte XTime(byte x)=>(byte)((x<<1)^((x&0x80)!=0?0x1b:0));
    static Vector128<byte> AesSub(Vector128<byte> x){
        Span<byte> a=stackalloc byte[16],r=stackalloc byte[16];
        x.CopyTo(a);for(int i=0;i<16;i++)r[i]=AesSbox[a[i]];
        return Vector128.Create((ReadOnlySpan<byte>)r);
    }
    static Vector128<byte> AesShift(Vector128<byte> x){
        Span<byte> a=stackalloc byte[16],r=stackalloc byte[16];
        x.CopyTo(a);
        for(int c=0;c<4;c++)for(int row=0;row<4;row++)r[c*4+row]=a[((c+row)&3)*4+row];
        return Vector128.Create((ReadOnlySpan<byte>)r);
    }
    static Vector128<byte> AesMix(Vector128<byte> x){
        Span<byte> a=stackalloc byte[16],r=stackalloc byte[16];
        x.CopyTo(a);
        for(int c=0;c<4;c++){
            byte a0=a[4*c],a1=a[4*c+1],a2=a[4*c+2],a3=a[4*c+3];
            byte t=(byte)(a0^a1^a2^a3);
            r[4*c]=(byte)(a0^t^XTime((byte)(a0^a1)));
            r[4*c+1]=(byte)(a1^t^XTime((byte)(a1^a2)));
            r[4*c+2]=(byte)(a2^t^XTime((byte)(a2^a3)));
            r[4*c+3]=(byte)(a3^t^XTime((byte)(a3^a0)));
        }
        return Vector128.Create((ReadOnlySpan<byte>)r);
    }
    static Vector128<byte> SoftEnc(Vector128<byte> x,Vector128<byte> k)=>AesMix(AesShift(AesSub(x)))^k;
    static Vector128<byte> SoftEncLast(Vector128<byte> x,Vector128<byte> k)=>AesShift(AesSub(x))^k;
    static Vector128<byte>[] SoftSchedule(Vector128<byte> key){
        var rk=new Vector128<byte>[11];
        Span<byte> b=stackalloc byte[16];key.CopyTo(b);rk[0]=key;
        for(int i=1;i<=10;i++){
            byte t0=(byte)(AesSbox[b[13]]^AesRcon[i]);
            byte t1=AesSbox[b[14]],t2=AesSbox[b[15]],t3=AesSbox[b[12]];
            b[0]^=t0;b[1]^=t1;b[2]^=t2;b[3]^=t3;
            for(int j=4;j<16;j++)b[j]^=b[j-4];
            rk[i]=Vector128.Create((ReadOnlySpan<byte>)b);
        }
        return rk;
    }
    static Vector128<byte> X86ExpandKey(Vector128<byte> k,Vector128<byte> a){
        var t=System.Runtime.Intrinsics.X86.Sse2.Shuffle(a.AsUInt32(),255).AsByte();
        var z=System.Runtime.Intrinsics.X86.Sse2.ShiftLeftLogical128BitLane(k,4);
        k^=z;z=System.Runtime.Intrinsics.X86.Sse2.ShiftLeftLogical128BitLane(z,4);
        k^=z;return k^System.Runtime.Intrinsics.X86.Sse2.ShiftLeftLogical128BitLane(z,4)^t;
    }
    static Vector128<byte>[] X86Schedule(Vector128<byte> key){
        var rk=new Vector128<byte>[11];rk[0]=key;
        rk[1]=X86ExpandKey(rk[0],X86AES.KeygenAssist(rk[0],1));
        rk[2]=X86ExpandKey(rk[1],X86AES.KeygenAssist(rk[1],2));
        rk[3]=X86ExpandKey(rk[2],X86AES.KeygenAssist(rk[2],4));
        rk[4]=X86ExpandKey(rk[3],X86AES.KeygenAssist(rk[3],8));
        rk[5]=X86ExpandKey(rk[4],X86AES.KeygenAssist(rk[4],16));
        rk[6]=X86ExpandKey(rk[5],X86AES.KeygenAssist(rk[5],32));
        rk[7]=X86ExpandKey(rk[6],X86AES.KeygenAssist(rk[6],64));
        rk[8]=X86ExpandKey(rk[7],X86AES.KeygenAssist(rk[7],128));
        rk[9]=X86ExpandKey(rk[8],X86AES.KeygenAssist(rk[8],27));
        rk[10]=X86ExpandKey(rk[9],X86AES.KeygenAssist(rk[9],54));
        return rk;
    }
    static readonly bool SoftAesForced=Environment.GetEnvironmentVariable("PSI_SOFT_AES")=="1";
    static bool ForceSoft()=>SoftAesForced;
    static readonly bool ArmAesOk=System.Runtime.Intrinsics.Arm.Aes.IsSupported;
    static Vector128<byte> ArmEnc(Vector128<byte> x,Vector128<byte> k)=>System.Runtime.Intrinsics.Arm.Aes.MixColumns(System.Runtime.Intrinsics.Arm.Aes.Encrypt(x,Vector128<byte>.Zero))^k;
    static Vector128<byte> ArmEncLast(Vector128<byte> x,Vector128<byte> k)=>System.Runtime.Intrinsics.Arm.Aes.Encrypt(x,Vector128<byte>.Zero)^k;
    static Vector128<byte> AesEnc(Vector128<byte> x,Vector128<byte> k)=>(X86AES.IsSupported&&!ForceSoft())?X86AES.Encrypt(x,k):(ArmAesOk&&!ForceSoft())?ArmEnc(x,k):SoftEnc(x,k);
    static Vector128<byte> AesEncLast(Vector128<byte> x,Vector128<byte> k)=>(X86AES.IsSupported&&!ForceSoft())?X86AES.EncryptLast(x,k):(ArmAesOk&&!ForceSoft())?ArmEncLast(x,k):SoftEncLast(x,k);
    static Vector128<byte>[] AesSchedule(Vector128<byte> key)=>(X86AES.IsSupported&&!ForceSoft())?X86Schedule(key):SoftSchedule(key);
    static Vector128<byte> AesTwist(Vector128<byte> x){
        if(System.Runtime.Intrinsics.X86.Sse2.IsSupported && !ForceSoft()){
            var t=System.Runtime.Intrinsics.X86.Sse2.Shuffle(x.AsUInt32(),78).AsByte();
            return t^System.Runtime.Intrinsics.X86.Sse2.ShiftLeftLogical128BitLane(t,8);
        }
        Span<byte> a=stackalloc byte[16],r=stackalloc byte[16];
        x.CopyTo(a);
        for(int i=0;i<8;i++){r[i]=a[i+8];r[8+i]=(byte)(a[i]^a[i+8]);}
        return Vector128.Create((ReadOnlySpan<byte>)r);
    }
    // Self-check: soft path against hardware path (both where available).
    public static void AesCheck(){
        var rng=new Random(7);byte[] key=new byte[16],data=new byte[16];
        rng.NextBytes(key);rng.NextBytes(data);
        var kkV=Vector128.Create((ReadOnlySpan<byte>)key);var dV=Vector128.Create((ReadOnlySpan<byte>)data);
        var soft=SoftSchedule(kkV);var hard=X86AES.IsSupported?X86Schedule(kkV):null;
        bool keysOk=true;
        if(hard!=null)for(int i=0;i<11;i++){
            keysOk&=soft[i]==hard[i];
            Span<byte> sb=stackalloc byte[16],hb=stackalloc byte[16];
            soft[i].CopyTo(sb);hard[i].CopyTo(hb);
            if(soft[i]!=hard[i])Console.WriteLine("i="+i+" soft="+Convert.ToHexString(sb)+" hard="+Convert.ToHexString(hb));
        }
        var s=SoftEnc(dV,soft[0]);var h=X86AES.IsSupported?X86AES.Encrypt(dV,hard[0]):s;
        bool roundOk=s==h;
        var sl=SoftEncLast(dV,soft[10]);var hl=X86AES.IsSupported?X86AES.EncryptLast(dV,hard[10]):sl;
        bool lastOk=sl==hl;
        var tw=AesTwist(dV);
        var twh=System.Runtime.Intrinsics.X86.Sse2.IsSupported?System.Runtime.Intrinsics.X86.Sse2.Shuffle(dV.AsUInt32(),78).AsByte()^System.Runtime.Intrinsics.X86.Sse2.ShiftLeftLogical128BitLane(System.Runtime.Intrinsics.X86.Sse2.Shuffle(dV.AsUInt32(),78).AsByte(),8):tw;
        bool twistOk=tw==twh;
        bool mulOk=true;
        for(int i=0;i<2000;i++){
            ulong a=((ulong)(uint)rng.Next()<<32)|(uint)rng.Next();
            ulong b=((ulong)(uint)rng.Next()<<32)|(uint)rng.Next();
            bool fast=System.Runtime.Intrinsics.X86.Pclmulqdq.IsSupported;
            if(Slow(a,b)!=Mul(a,b)){
                mulOk=false;
                if(mulOk==false){Console.WriteLine("mul-mismatch a="+a.ToString("x")+" b="+b.ToString("x")+" slow="+Slow(a,b).ToString("x")+" fast="+Mul(a,b).ToString("x")+" fastok="+fast);break;}
            }
        }
        bool gf20Ok=true;
        for(int i=0;i<2000;i++){
            uint a=(uint)rng.Next()&Mask20,b=(uint)rng.Next()&Mask20;
            if(Slow20(a,b)!=F20(a,b)){gf20Ok=false;Console.WriteLine("gf20-mismatch a="+a+" b="+b+" slow="+Slow20(a,b)+" fast="+F20(a,b));break;}
        }
        bool armOk=true;
        if(ArmAesOk && !ForceSoft()){
            armOk=(SoftEnc(dV,soft[0])==ArmEnc(dV,soft[0]))&&(SoftEncLast(dV,soft[10])==ArmEncLast(dV,soft[10]));
        }
        Console.WriteLine("keys="+keysOk+" round="+roundOk+" last="+lastOk+" twist="+twistOk+" mul="+mulOk+" gf20="+gf20Ok+" arm="+armOk+" armok="+ArmAesOk+" x86aes="+X86AES.IsSupported);
    }
    public static void DomCheck(string hex){
        byte[] seed=Convert.FromHexString(hex);
        using var pr=new PublicRows(seed);
        pr.Fill(0,128);
        Span<byte> raw=MemoryMarshal.AsBytes(pr.mat.AsSpan(0,128*Dim));
        Console.WriteLine("dom="+Convert.ToHexString(SHA256.HashData(raw)));
        Pair sid=Take(seed,0);
        var ikey=new IKey(sid,0x100000000UL);
        var v=Vector128.Create(0x0123456789ABCDEFUL,0xFEDCBA9876543210UL).AsByte();
        var e=ikey.Enc(v);
        Span<byte> b=stackalloc byte[16];e.CopyTo(b);
        Console.WriteLine("ikey="+Convert.ToHexString(b));
        AesTwist(v).CopyTo(b);
        Console.WriteLine("twist="+Convert.ToHexString(b));
        var keys=AesSchedule(v);
        keys[10].CopyTo(b);
        Console.WriteLine("rk10="+Convert.ToHexString(b));
    }
}
