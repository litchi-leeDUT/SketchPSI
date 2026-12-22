using System;
using System.Numerics;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Diagnostics;
public static partial class BandPsi {

    // Child seeds are produced together by SHA-256, with a separate tree context.
    // At depth j Y knows every node except the index encoded by j path bits.
    static void Tree(int i,int depth,Pair sid,int hole,Pair baseShare,Pair[] pads,Pair[] ct,Pair[] leaves,bool onlyPuncture=false){
        bool rx=hole>=0;
        int size=1<<depth,off=i*size,path=0;
        Span<byte> input=stackalloc byte[48],children=stackalloc byte[32];
        Put(input,0,sid);Put64(input,16,0x54524545UL);
        if(!rx)leaves[off]=Rand();
        for(int j=0;j<depth;j++){
            int level=1<<j;
            Put64(input,24,((ulong)i<<32)|(uint)j);
            Pair left=default,right=default;
            for(int k=level-1;k>=0;k--){
                if(rx && k==path)continue;
                Put(input,32,leaves[off+k]);Hash256(10,input,children);
                Pair a=Take(children),b=Take(children,16);
                leaves[off+2*k]=a;leaves[off+2*k+1]=b;
                left^=a;right^=b;
            }
            int z=2*(i*depth+j);
            if(rx){
                int c=(hole>>(depth-1-j))&1;
                path=2*path+c;
                leaves[off+(path^1)]=ct[z+c]^pads[z+c]^(c==0?right:left);
                leaves[off+path]=default;
            }else{
                ct[z]=right^pads[z];ct[z+1]=left^pads[z+1];
            }
        }
        Require(onlyPuncture,"small trees only");
    }
}
