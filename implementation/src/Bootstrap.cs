using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Numerics;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
public static partial class BandPsi {
    const int Groups=16, ExtGroups=16, Trees8=32;
    static Pair[] SmallTrees(Wire w,BaseOT ot,Pair sid){
        Pair[] pads=new Pair[16*Trees8],ct=new Pair[pads.Length],leaves=new Pair[256*Trees8];
        Pair smallSid=HashSeed(sid,0x534d414c,0,default);
        for(int g=0;g<Trees8;g++)for(int j=0;j<8;j++){
            int k=g*8+7-j,off=g*16+2*j;
            if(w.X){pads[off]=ot.zero[k];pads[off+1]=ot.one[k];}
            else pads[off+ot.Bit(k)]=ot.selected[k];
        }
        if(!w.X)w.Read(Bytes(ct));
        Parallel.For(0,Trees8,workers,g=>Tree(g,8,smallSid,w.X?-1:ot.bits[g],default,pads,ct,leaves,true));
        if(w.X)w.Send(Bytes(ct));
        return leaves;
    }
    static byte[][] BitShares(Wire w,Pair sid,Pair[] leaves,BaseOT ot,byte[] choice,int count){
        int start=Groups,groups=ExtGroups,len=(count+7)/8;
        byte[] msg=new byte[len*groups]; if(!w.X)w.Read(msg);
        var parts=new byte[groups][];
        Parallel.For(0,groups,workers,g=>{
            int d=w.X?0:ot.bits[start+g],off=g*len;
            byte[] a=new byte[len*8];
            if(w.X)for(int i=0;i<count;i++)msg[off+i/8]|=(byte)(choice[i]<<(i%8));
            for(int k=0;k<256;k++){
                if(!w.X&&k==d)continue;
                var z=LeafStream(sid,2,g,k,leaves[(start+g)*256+k],len);
                for(int i=0;i<len;i++){
                    if(w.X)msg[off+i]^=z[i];
                    uint v=z[i];while(v!=0){a[8*i+BitOperations.TrailingZeroCount(v)]^=(byte)(k^d);v&=v-1;}
                }
            }
            if(!w.X)for(int i=0;i<count;i++)a[i]^=(byte)(d*((msg[off+i/8]>>(i%8))&1));
            parts[g]=a;
        });
        if(w.X)w.Send(msg);return parts;
    }
}
