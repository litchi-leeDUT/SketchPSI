using System;
using System.Numerics;
using System.Security.Cryptography;
using System.Threading.Tasks;
public static partial class BandPsi {
    const int Qbits=14, Hbits=9, PackedWords=(Pchecks*(2+Hbits*Dim+16)+63)/64;
    static int QueryWords(int n)=>(Qbits*n-n/4+63)/64;
    // Independent public random-oracle streams for query and hint rounding.
    static byte[] Dither(Pair sid,int count,bool query){
        byte[] bytes=new byte[(count+31)&~31];
        Span<byte> b=stackalloc byte[32];
        Put(b,0,sid);Put64(b,16,query?0x51444954484552UL:0x48444954484552UL);
        for(int i=0;i<bytes.Length;i+=32){
            Put64(b,24,(ulong)i);
            Hash256(3,b,bytes.AsSpan(i,32));
        }
        return bytes;
    }
    static uint Qround(ushort b,byte p)=>((uint)(b+(p&3)+1+((p>>2)&1))>>2)&16383;
    static ushort Qlift(uint q,byte p)=>(ushort)((int)(q<<2)-(p&3));
    static uint Coarse(ushort b,byte p)=>((uint)(b+(p&7)+3+((p>>3)&1))>>3)&8191;
    static ushort Restore(uint q,byte p)=>(ushort)((int)(q<<3)-(p&7));
    static uint Hround(ushort h,byte p)=>((uint)(h+(p&127)+64)>>7)&511;
    static ushort Hlift(uint h,byte p)=>(ushort)((int)(h<<7)-(p&127));
    static ulong[] Quantize(Pair sid,ushort[] b){
        var pad=Dither(sid,b.Length,true);var x=new ulong[QueryWords(b.Length)];
        int cut=b.Length/4;
        for(int i=0;i<cut;i++)WriteBits(x,13*i,Coarse(b[i],pad[i]),13);
        for(int i=cut;i<b.Length;i++)WriteBits(x,i*Qbits-cut,Qround(b[i],pad[i]),Qbits);
        return x;
    }
    static ushort[] Lift(Pair sid,ulong[] msg,int n){
        var pad=Dither(sid,n,true);var b=new ushort[n];
        int cut=n/4;
        for(int i=0;i<cut;i++)b[i]=Restore((uint)ReadBits(msg,13*i,13),pad[i]);
        for(int i=cut;i<n;i++)b[i]=Qlift((uint)ReadBits(msg,i*Qbits-cut,Qbits),pad[i]);
        return b;
    }
    // Complement each column independently in the two rounding regions.
    static void Balance(byte[] bits,int n,byte[] flags){
        Parallel.For(0,Pgroups,workers,g=>{
            Span<int> counts=stackalloc int[64];
            for(int region=0;region<2;region++){
                int first=g*n+(region==0?0:n/4),len=region==0?n/4:n-n/4;
                var span=bits.AsSpan(first,len);
                counts.Clear();
                foreach(byte v in span)counts[v]++;
                byte mask=0;
                for(int j=0;j<Group;j++){
                    int k=0;
                    for(int b=0;b<64;b++)if(((b>>j)&1)!=0)k+=counts[b];
                    if(k>len/2){mask|=(byte)(1<<j);flags[region*Pchecks+g*Group+j]=1;}
                }
                if(mask!=0)for(int i=0;i<len;i++)span[i]^=mask;
            }
        });
    }
    static ulong[] CompactReply(Pair sid,ushort[] hint,byte[] bits,ushort[] b,byte[] flags){
        var output=new ulong[PackedWords];
        int at=0,n=b.Length;
        foreach(byte f in flags)WriteBits(output,at++,f,1);
        var pad=Dither(sid,hint.Length,false);
        for(int i=0;i<hint.Length;i++){
            WriteBits(output,at,Hround(hint[i],pad[i]),Hbits);at+=Hbits;
        }
        var tab=new uint[64];
        for(int g=0;g<Pgroups;g++){
            Array.Clear(tab);
            for(int i=0;i<n;i++)tab[bits[g*n+i]]+=b[i];
            for(int j=0;j<Group;j++){
                uint t=0;for(int k=0;k<64;k++)if(((k>>j)&1)!=0)t+=tab[k];
                WriteBits(output,at,(ushort)t,16);at+=16;
            }
        }
        Require((at+63)/64==output.Length,"packed answer length");
        return output;
    }
    static uint[] ReadCompact(Pair sid,ulong[] reply,ushort[] secret,byte[] pick){
        var s=new uint[3*Limit];int at=2*Pchecks;
        var pad=Dither(sid,Dim*Pchecks,false);
        uint small=0,large=0;
        for(int i=0;i<pick.Length/4;i++)small^=pick[i];
        for(int i=pick.Length/4;i<pick.Length;i++)large^=pick[i];
        for(int j=0;j<Pchecks;j++){
            uint z=(uint)ReadBits(reply,2*Pchecks+Dim*Pchecks*Hbits+j*16,16);
            for(int k=0;k<Dim;k++){
                uint a=Hlift((uint)ReadBits(reply,at,Hbits),pad[j*Dim+k]);
                z-=a*secret[k];at+=Hbits;
            }
            uint bit=(((z+16384)>>15)&1)^(small&(uint)ReadBits(reply,j,1))^(large&(uint)ReadBits(reply,Pchecks+j,1));
            s[j/20]|=bit<<(j%20);
        }
        return s;
    }
}
