// Research software: fixed, distinct inputs; semi-honest peers on local TCP only.
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Collections.Generic;

public static partial class BandPsi {
    [StructLayout(LayoutKind.Sequential)]
    struct Pair {
        public ulong L,H;
        public Pair(ulong a,ulong b){L=a;H=b;}
        public static Pair operator ^(Pair a,Pair b)=>new Pair(a.L^b.L,a.H^b.H);
        public Pair Times(ulong a)=>new Pair(Mul(L,a),Mul(H,a));
        public bool Same(Pair b)=>L==b.L&&H==b.H;
    }
    static void Require(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);}
    static Span<byte> Bytes<T>(T[] a) where T:unmanaged => MemoryMarshal.AsBytes(a.AsSpan());
    static void Put64(Span<byte> b,int i,ulong value)=>BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(i),value);
    static ulong U64(ReadOnlySpan<byte> b,int i)=>BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(i));
    static void Put(Span<byte> b,int i,Pair p){Put64(b,i,p.L);Put64(b,i+8,p.H);}
    static Pair Take(ReadOnlySpan<byte> b,int i=0)=>new Pair(U64(b,i),U64(b,i+8));
    static Pair Rand()=>Take(RandomNumberGenerator.GetBytes(16));
    static ulong Slow(ulong a,ulong b){
        ulong p=0;
        for(int k=0;k<64;k++){p^=(0UL-(b&1))&a;b>>=1;a=(a<<1)^((0UL-(a>>63))&27);}
        return p;
    }
    // Reduction mod x^64+x^4+x^3+x+1, two folds.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ulong Mul(ulong a,ulong b){
        if(!Pclmulqdq.IsSupported)return Slow(a,b);
        var p=Pclmulqdq.CarrylessMultiply(Vector128.CreateScalar(a),Vector128.CreateScalar(b),0);
        var poly=Vector128.CreateScalar(27UL);
        var f=Pclmulqdq.CarrylessMultiply(p,poly,1);
        var g=Pclmulqdq.CarrylessMultiply(f,poly,1);
        return p.GetElement(0)^f.GetElement(0)^g.GetElement(0);
    }
    static ParallelOptions workers;
    sealed class Wire : IDisposable {
        public bool X;
        TcpClient client;
        NetworkStream channel;
        public long sent,received;
        public long Total=>sent+received;
        public Wire(bool receiver,int port){
            X=receiver;
            string host=Environment.GetEnvironmentVariable("PSI_HOST");
            IPAddress connectIp=IPAddress.Loopback;
            if(!string.IsNullOrEmpty(host)) connectIp=IPAddress.Parse(host);
            bool listen = Environment.GetEnvironmentVariable("PSI_LISTEN")=="1" ? X : !X;
            if(!listen){
                for(int k=0;;k++){
                    client=new TcpClient(AddressFamily.InterNetwork);
                    try{client.Connect(connectIp,port);break;}
                    catch(SocketException){client.Dispose();if(k>=150)throw;Thread.Sleep(100);}
                }
            } else {
                IPAddress bindIp=string.IsNullOrEmpty(host)?IPAddress.Loopback:IPAddress.Any;
                using var listener=new TcpListener(bindIp,port);
                listener.Start(1);
                using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                client=listener.AcceptTcpClientAsync(cancel.Token).AsTask().GetAwaiter().GetResult();
            }
            client.NoDelay=true;client.ReceiveTimeout=1800000;client.SendTimeout=1800000;
            channel=client.GetStream();
        }
        // Optional benchmark delivery hook. Null in both production peers.
        public Action<bool,int,bool> delivery=null;
        public void Send(ReadOnlySpan<byte> p){delivery?.Invoke(X,p.Length,true);channel.Write(p);sent+=p.Length;}
        public void Read(Span<byte> p){channel.ReadExactly(p);received+=p.Length;delivery?.Invoke(!X,p.Length,false);}
        public byte[] Recv(int n){byte[] p=new byte[n];Read(p);return p;}
        public void Dispose(){channel.Dispose();client.Dispose();}
    }
    static Pair HashSeed(Pair sid,ulong domain,ulong index,Pair key){
        Span<byte> b=stackalloc byte[48],t=stackalloc byte[32];
        Put(b,0,sid);Put64(b,16,domain);Put64(b,24,index);Put(b,32,key);
        Hash256(8,b,t);return Take(t);
    }
    // P-256 base random OTs: X sends independent A=aG and C=xG. Y sends B=bG+cC.
    // X hashes aB and a(B-C). Y hashes bA under the selected branch.
    static readonly BigInteger Prime=BigInteger.Parse("0FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF",System.Globalization.NumberStyles.HexNumber);
    static BigInteger Mod(BigInteger a)=>(a%Prime+Prime)%Prime;
    static byte[] Enc(BigInteger x){
        byte[] v=Mod(x).ToByteArray(true,true),b=new byte[32];v.CopyTo(b,32-v.Length);return b;
    }
    static ECPoint Plus(ECPoint u,ECPoint v,bool sub){
        BigInteger x=new BigInteger(u.X,true,true),y=new BigInteger(u.Y,true,true);
        BigInteger z=new BigInteger(v.X,true,true),w=new BigInteger(v.Y,true,true);
        if(sub)w=Mod(-w);
        Require(x!=z,"degenerate public points");
        var s=Mod((w-y)*BigInteger.ModPow(Mod(z-x),Prime-2,Prime));
        var x3=Mod(s*s-x-z);
        return new ECPoint{X=Enc(x3),Y=Enc(s*(x-x3)-y)};
    }
    // Batch the affine point additions with a single field inversion. The
    // original per-point Plus() performed 256 modular exponentiations per
    // party; Montgomery's trick leaves the same curve points and one inversion.
    static ECPoint[] PlusBatch(ECPoint[] u,ECPoint v,bool sub){
        int n=u.Length;if(n==0)return Array.Empty<ECPoint>();
        var xs=new BigInteger[n];var ys=new BigInteger[n];var ds=new BigInteger[n];var nums=new BigInteger[n];
        var z=new BigInteger(v.X,true,true);var w=new BigInteger(v.Y,true,true);if(sub)w=Mod(-w);
        for(int i=0;i<n;i++){
            xs[i]=new BigInteger(u[i].X,true,true);ys[i]=new BigInteger(u[i].Y,true,true);
            ds[i]=Mod(z-xs[i]);Require(ds[i]!=0,"degenerate public points");
            nums[i]=Mod(w-ys[i]);
        }
        var pref=new BigInteger[n];BigInteger prod=BigInteger.One;
        for(int i=0;i<n;i++){pref[i]=prod;prod=Mod(prod*ds[i]);}
        var inv=BigInteger.ModPow(prod,Prime-2,Prime);var invs=new BigInteger[n];
        for(int i=n-1;i>=0;i--){invs[i]=Mod(inv*pref[i]);inv=Mod(inv*ds[i]);}
        var res=new ECPoint[n];
        for(int i=0;i<n;i++){
            var s=Mod(nums[i]*invs[i]);
            var x3=Mod(s*s-xs[i]-z);
            res[i]=new ECPoint{X=Enc(x3),Y=Enc(s*(xs[i]-x3)-ys[i])};
        }
        return res;
    }
    static ECPoint Point(byte[] b,int i)=>new ECPoint{X=b.AsSpan(i,32).ToArray(),Y=b.AsSpan(i+32,32).ToArray()};
    static void PackPoint(byte[] b,int i,ECPoint p){p.X.CopyTo(b,i);p.Y.CopyTo(b,i+32);}
    static Pair Key(ECDiffieHellman priv,ECPoint pub,Pair sid,int i,int bit){
        using var peer=ECDiffieHellman.Create(new ECParameters{Curve=ECCurve.NamedCurves.nistP256,Q=pub});
        using var pk=peer.PublicKey;
        var shared=priv.DeriveRawSecretAgreement(pk);
        Span<byte> b=stackalloc byte[56];Put(b,0,sid);Put64(b,16,(ulong)(2*i+bit));
        Require(shared.Length==32,"raw P-256 coordinate length");shared.CopyTo(b.Slice(24));
        CryptographicOperations.ZeroMemory(shared);
        return Take(Hash256(9,b));
    }
    sealed class BaseOT {
        public Pair[] zero,one,selected;
        public byte[] bits;
        public int Bit(int i)=>(bits[i/8]>>(i%8))&1;
    }
    static BaseOT Setup(Wire w,Pair sid,int num=256) {
        var ot=new BaseOT();
        if(w.X){
            ot.zero=new Pair[num];ot.one=new Pair[num];
            using var a=ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            ECPoint A=a.ExportParameters(false).Q;
            using var x=ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            ECPoint C=x.ExportParameters(false).Q;
            var p=new byte[128];PackPoint(p,0,A);PackPoint(p,64,C);w.Send(p);
            PackedSketch.Tr("T ot sent");
            var r=w.Recv(64*num);
            PackedSketch.Tr("T ot recv");
            var priv=a.ExportParameters(true);
            try{
                var Bs=new ECPoint[num];
                for(int i=0;i<num;i++)Bs[i]=Point(r,i*64);
                var BC=PlusBatch(Bs,C,true);
                PackedSketch.Tr("T ot batch");
                Parallel.For(0,num,workers,()=>ECDiffieHellman.Create(priv),(i,state,local)=>{
                    ot.zero[i]=Key(local,Bs[i],sid,i,0);ot.one[i]=Key(local,BC[i],sid,i,1);
                    return local;
                },local=>local.Dispose());
                PackedSketch.Tr("T ot done");
            }finally{CryptographicOperations.ZeroMemory(priv.D);}
        }else{
            ot.bits=RandomNumberGenerator.GetBytes(num/8);ot.selected=new Pair[num];
            var points=w.Recv(128); ECPoint A=Point(points,0),C=Point(points,64);var r=new byte[64*num];
            var bs=new ECDiffieHellman[num];var Bs=new ECPoint[num];
            try{
                Parallel.For(0,num,workers,i=>{
                    var b=ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
                    bs[i]=b;Bs[i]=b.ExportParameters(false).Q;
                });
                var BC=PlusBatch(Bs,C,false);
                Parallel.For(0,num,workers,i=>{
                    int c=ot.Bit(i);
                    PackPoint(r,i*64,c==0?Bs[i]:BC[i]);
                    ot.selected[i]=Key(bs[i],A,sid,i,c);
                });
            }finally{for(int i=0;i<num;i++)bs[i]?.Dispose();}
            w.Send(r);
        }
        return ot;
    }
}
