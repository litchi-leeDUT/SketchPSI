using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Runtime.Intrinsics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
public static partial class BandPsi {
    // Fixed-weight errors. The public map allocates storage only.
    // It does not constrain the sampled support to be regular.
    const int Nqa=1594323, Weight=384, Choices=4, Fan=128, Bins=Choices*Fan;
    const int Levels=14, Capacity=1<<Levels, Count=2*Bins;
    static ulong[] Tape(Pair sid,ulong domain,int count){
        var dst=new ulong[(count+15)&~15];
        var key=new IKey(sid,domain);
        Span<Vector128<byte>> ctr=stackalloc Vector128<byte>[8];
        var outp=MemoryMarshal.Cast<ulong,Vector128<byte>>(dst.AsSpan());
        for(int i=0;i<outp.Length;i+=8){
            for(int j=0;j<8;j++)ctr[j]=Vector128.Create((ulong)(i+j),0UL).AsByte();
            key.Eight(ref ctr[0],ref outp[i]);
        }
        return dst;
    }
    static int[][] Maps(Pair sid){
        var map=new int[Choices][];
        Parallel.For(0,Choices,workers,j=>{
            var bytes=Bytes(Tape(sid,0x200000000UL+(uint)j,(Nqa+7)/8));
            var next=new int[Fan];var loc=map[j]=new int[Nqa];
            for(int i=0;i<Nqa;i++){
                int h=bytes[i]&127,k=next[h]++;
                Require(k<Capacity,"public bucket overflow");
                loc[i]=((j*Fan+h)<<Levels)+k;
            }
        });
        return map;
    }
    // A maximum matching by augmenting paths. No retries or opening the map
    // chosen for an individual support point. Public map shared by both errors.
    static bool Assign(int id,int[] points,int[][] map,int[] owner,int[] where,int[] seen,int epoch){
        for(int k=0;k<Choices;k++){
            int z=map[k][points[id]],bin=z>>Levels;
            if(seen[bin]==epoch)continue;
            seen[bin]=epoch;
            if(owner[bin]<0||Assign(owner[bin],points,map,owner,where,seen,epoch)){
                owner[bin]=id;where[bin]=z&(Capacity-1);return true;
            }
        }
        return false;
    }
    static bool MatchSupport(int[] pts,int[][] map,int[] owner,int[] where){
        Array.Fill(owner,-1);var seen=new int[Bins];
        for(int i=0;i<pts.Length;i++)if(!Assign(i,pts,map,owner,where,seen,i+1))return false;
        return true;
    }
    static void Place(int poly,int[][] map,int[] holes,ulong[] payload,ulong[] values){
        var pts=new int[Weight];var used=new HashSet<int>();var owner=new int[Bins];var where=new int[Bins];
        Span<byte> bytes=stackalloc byte[8];
        for(int k=0;k<Weight;k++){
            int i;do{i=RandomNumberGenerator.GetInt32(Nqa);}while(!used.Add(i));
            pts[k]=i;ulong v;do{RandomNumberGenerator.Fill(bytes);v=U64(bytes,0);}while(v==0);
            values[i]=v;
        }
        Require(MatchSupport(pts,map,owner,where),"fixed-weight placement failure");
        for(int j=0;j<Bins;j++){
            int g=j+poly*Bins;
            if(owner[j]>=0){holes[g]=where[j];payload[g]=values[pts[owner[j]]];}
            else holes[g]=RandomNumberGenerator.GetInt32(Capacity);
        }
    }
    static void Merge(int[][] map,Pair[] leaves,Pair[] dst){
        var a=map[0];var b=map[1];var c=map[2];var d=map[3];
        Parallel.For(0,(Nqa+4095)/4096,workers,block=>{
            int end=Math.Min(Nqa,(block+1)*4096);
            for(int i=block*4096;i<end;i++)dst[i]=leaves[a[i]]^leaves[b[i]]^leaves[c[i]]^leaves[d[i]];
        });
    }
}
