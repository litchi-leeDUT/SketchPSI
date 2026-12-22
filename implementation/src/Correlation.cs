using System;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Runtime.Intrinsics;
using System.Runtime.InteropServices;
public static partial class BandPsi {
    sealed class Correlations {
        public Pair[] V;public ulong[] U;public Pair Delta;
        public double bootstrapMs,seedMs,routeMs,wideMs,mergeMs,fftMs;
        public long baseBytes,smallBytes,noiseBytes,extBytes,treeBytes;
    }
    // Group g contributes d_g * X^(8*(g%8)) to one of the two field lanes.
    static Pair[] NoiseShares(Wire w,Pair sid,Pair[] leaves,BaseOT ot,ulong[] payload){
        var msg=new ulong[Groups*Count];if(!w.X)w.Read(Bytes(msg));
        var parts=new ulong[Groups*Count];
        Parallel.For(0,Groups,workers,g=>{
            int d=w.X?0:ot.bits[g],pos=g*Count;
            var tmp=new ulong[Count];
            if(w.X)Array.Copy(payload,0,msg,pos,Count);
            for(int k=0;k<256;k++){
                if(!w.X&&k==d)continue;
                StreamBytes(sid,1,g,k,leaves[g*256+k],0,Bytes(tmp));
                ulong scalar=(ulong)(k^d)<<(8*(g%8));
                for(int i=0;i<Count;i++){
                    if(w.X)msg[pos+i]^=tmp[i];
                    parts[pos+i]^=Mul(scalar,tmp[i]);
                }
            }
            if(!w.X)for(int i=0;i<Count;i++)parts[pos+i]^=Mul((ulong)d<<(8*(g%8)),msg[pos+i]);
        });
        if(w.X)w.Send(Bytes(msg));
        var s=new Pair[Count];
        for(int g=0;g<8;g++)for(int i=0;i<Count;i++)s[i]^=new Pair(parts[g*Count+i],parts[(g+8)*Count+i]);
        return s;
    }
    static Correlations QACorr(Wire w,int m,Pair sid){
        Require(0<m&&m<=Nqa,"QA capacity");
        var c=new Correlations();var watch=Stopwatch.StartNew();
        long tick=w.Total;var ot=Setup(w,sid,8*Trees8);c.baseBytes=w.Total-tick;
        PackedSketch.Tr("Q setup");
        tick=w.Total;var leaves=SmallTrees(w,ot,sid);c.smallBytes=w.Total-tick;
        PackedSketch.Tr("Q smalltrees");
        if(!w.X)c.Delta=Take(ot.bits);
        Pair root=w.X?default:Take(ot.bits,Groups);
        c.bootstrapMs=watch.Elapsed.TotalMilliseconds;
        var map=Maps(sid);
        PackedSketch.Tr("Q maps");
        var multiplier=Tape(sid,0x300000000UL,Nqa);
        var holes=new int[Count];var payload=new ulong[Count];
        var U=new ulong[2][];var V=new Pair[2][];
        if(w.X){
            for(int j=0;j<2;j++)Place(j,map,holes,payload,U[j]=new ulong[Nqa]);
        }else Array.Fill(holes,-1);
        c.routeMs=watch.Elapsed.TotalMilliseconds-c.bootstrapMs;
        PackedSketch.Tr("Q place");
        var choices=new byte[Count*Levels];
        if(w.X)for(int g=0;g<Count;g++)for(int j=0;j<Levels;j++)
            choices[g*Levels+j]=(byte)((holes[g]>>(Levels-1-j))&1);
        tick=w.Total;var shortV=NoiseShares(w,sid,leaves,ot,payload);c.noiseBytes=w.Total-tick;
        PackedSketch.Tr("Q noise");
        tick=w.Total;var masks=BitShares(w,sid,leaves,ot,choices,choices.Length);c.extBytes=w.Total-tick;
        PackedSketch.Tr("Q bitshares");
        var cot=new Pair[choices.Length];var b=Bytes(cot);
        for(int g=0;g<16;g++)for(int i=0;i<choices.Length;i++)b[16*i+g]=masks[g][i];
        c.seedMs=watch.Elapsed.TotalMilliseconds-c.bootstrapMs-c.routeMs;
        tick=w.Total;
        var buf=new Pair[Bins*Capacity];
        var ct=new Pair[Bins*(Levels+1)];var end=new Pair[Bins];
        for(int j=0;j<2;j++){
            double t=watch.Elapsed.TotalMilliseconds;
            if(w.X){w.Read(Bytes(ct));w.Read(Bytes(end));}
            PackedSketch.Tr("Q tree start "+j);
            Parallel.For(0,Bins,workers,()=>new Vector128<byte>[Capacity],(slot,loop,scratch)=>{
                int g=j*Bins+slot;
                EmitTree(sid,g,slot,sid,holes[g],root,shortV[g],cot,ct,end,buf,scratch);
                return scratch;
            },scratch=>{});
            PackedSketch.Tr("Q tree emit "+j);
            if(!w.X){w.Send(Bytes(ct));w.Send(Bytes(end));}
            c.wideMs+=watch.Elapsed.TotalMilliseconds-t;t=watch.Elapsed.TotalMilliseconds;
            Merge(map,buf,V[j]=new Pair[Nqa]);c.mergeMs+=watch.Elapsed.TotalMilliseconds-t;
            PackedSketch.Tr("Q tree "+j);
        }
        c.treeBytes=w.Total-tick;
        double start=watch.Elapsed.TotalMilliseconds;
        for(int j=0;j<2;j++)Transform(V[j],U[j],Nqa);
        Combine(multiplier,V[0],V[1],U[0],U[1],m);
        PackedSketch.Tr("Q fft");
        c.V=V[0][..m];if(w.X)c.U=U[0][..m];
        c.fftMs=watch.Elapsed.TotalMilliseconds-start;
        return c;
    }
}
