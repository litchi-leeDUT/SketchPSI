using System;
using System.Text;
using System.Text.Json;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Security.Cryptography;
public static partial class BandPsi {
    // Low-compute control. At n=2^20, 20 header bits and 62 low bits.
    static bool[] Plain82(Wire w,Config p,Item[] x){
        Require(p.n==1<<20,"Tag82 comparison scale");
        var keys=new Tag[p.n];
        for(int i=0;i<p.n;i++)keys[i]=new Tag{hi=(int)(x[i].a.L>>44),lo=x[i].a.H&((1UL<<62)-1)};
        if(!w.X){w.Send(Bytes(Pack(p,keys)));return null;}
        var buf=new ulong[p.TagWords];w.Read(Bytes(buf));return Match(p,keys,buf);
    }
    // 80-bit one-way control: 20 header bits and 60 remainder bits.
    static bool[] Plain80(Wire w,Config p,Item[] x){
        Require(p.n==1<<20,"Tag80 comparison scale");
        var keys=new Tag[p.n];
        for(int i=0;i<p.n;i++)keys[i]=new Tag{hi=(int)(x[i].a.L>>44),lo=x[i].a.H&((1UL<<60)-1)};
        if(!w.X){w.Send(Bytes(Pack(p,keys)));return null;}
        var buf=new ulong[p.TagWords];w.Read(Bytes(buf));return Match(p,keys,buf);
    }
    // 81-bit one-way control: 20 header bits and 61 remainder bits.
    static bool[] Plain81(Wire w,Config p,Item[] x){
        Require(p.n==1<<20,"Tag81 comparison scale");
        var keys=new Tag[p.n];
        for(int i=0;i<p.n;i++)keys[i]=new Tag{hi=(int)(x[i].a.L>>44),lo=x[i].a.H&((1UL<<61)-1)};
        if(!w.X){w.Send(Bytes(Pack(p,keys)));return null;}
        var buf=new ulong[p.TagWords];w.Read(Bytes(buf));return Match(p,keys,buf);
    }
    public static void Session64(bool receiver,string input,string output,int port,int permille,int threads,bool verify,bool tag82){
        useIC=true;
        Require(BitConverter.IsLittleEndian,"little-endian machine required");
        workers=new ParallelOptions{MaxDegreeOfParallelism=threads};
        var (items,lines)=Load(input,receiver);
        var p=new Config(items.Length,permille,true);
        var qs=new PackedSketch(p);
        if(tag82){p.low=62;p.bins=1<<20;}
        Require(!receiver || !File.Exists(output),"use a new output file");
        using var w=new Wire(receiver,port);
        var watch=Stopwatch.StartNew();
        Pair sid=Hello(w,"V6-P47-T4-Q13x1-Q14x3-"+(useIC?"IC-":"SHA-")+string.Join("-",tag82,p.n,p.m,p.Width,p.segments,"QA13-384",Dim,Hbits,Qbits,Pchecks));
        PackedSketch.Tr("S hello");
        var c=QACorr(w,p.m,sid);
        PackedSketch.Tr("S qacorr");
        w.Send(new byte[]{1});Require(w.Recv(1)[0]==1,"barrier");
        PackedSketch.Tr("S barrier");
        long offlineMs=watch.ElapsedMilliseconds,offline=w.Total,preSent=w.sent;
        var b=new Band(p);b.Fill(p,items,sid);
        PackedSketch.Tr("S bandfill");
        
        long rowsMs=watch.ElapsedMilliseconds-offlineMs;
        long before=watch.ElapsedMilliseconds;
        var packed=new ulong[p.m];
        if(receiver){
            PackedSketch.Tr("S solve begin");
            var correction=b.Solve(p,verify);
            PackedSketch.Tr("S solve end");
            for(int i=0;i<p.m;i++)packed[i]=correction[i]^c.U[i];
            w.Send(Bytes(packed));
        }else{
            w.Read(Bytes(packed));
            for(int i=0;i<p.m;i++)c.V[i]^=c.Delta.Times(packed[i]);
        }
        PackedSketch.Tr("S packed synced");
        long correctionMs=watch.ElapsedMilliseconds-before;
        before=watch.ElapsedMilliseconds;
        var digests=new Item[p.n];
        Parallel.For(0,p.n,workers,i=>{
            Pair v=default;
            for(int j=0;j<p.words;j++){
                ulong mask=b.rows[i*p.words+j];int off=(b.starts[i]+j)<<6;
                while(mask!=0){v^=c.V[off+System.Numerics.BitOperations.TrailingZeroCount(mask)];mask&=mask-1;}
            }
            if(!receiver)v^=c.Delta.Times(b.values[i]);
            digests[i]=FilterItem(sid,items[i],v);
        });
        long labelMs=watch.ElapsedMilliseconds-before;
        PackedSketch.Tr("S digests");
        bool[] hit=tag82?Plain82(w,p,digests):qs.Run(w,sid,digests);
        PackedSketch.Tr("S run end");
        long totalMs=watch.ElapsedMilliseconds;
        Require(w.Total-offline==8L*packed.Length+(tag82?8L*p.TagWords:qs.BytesTotal(p.n)),"bad online bytes");
        Require(offline==66+c.baseBytes+c.smallBytes+c.noiseBytes+c.extBytes+c.treeBytes,"bad offline byte count");
        if(receiver){
            using var sink=new StreamWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false));
            for(int i=0;i<p.n;i++)if(hit[i])sink.WriteLine(lines[i]);
        }
        Console.WriteLine(JsonSerializer.Serialize(new {
            role=receiver?"X":"Y",field=64,n=p.n,m=p.m,width=p.Width,segments=p.segments,startCount=p.Starts,certJ=p.j,gauss=p.gauss,version=6,revision="QA384-S4",matrix="IC",
            tag82,dimension=tag82?0:Dim,replyBits=tag82?0:Hbits,checks=tag82?0:Pchecks,prefixB=tag82?8*p.TagWords:1+8*qs.words,queryB=tag82?0:QueryWords(p.n)*8,replyB=tag82?0:PackedWords*8,
            returnMs=totalMs-before-labelMs,attempt=qs.attempt,prefixMs=qs.prefixMs,privateMs=qs.privateMs,decodeMs=qs.decodeMs,queryMs=qs.queryMs,waitPrefixMs=qs.waitPrefixMs,selMs=qs.selMs,splitMs=qs.splitMs,balMs=qs.balMs,hintMs=qs.hintMs,replyMs=qs.replyMs,readQueryMs=qs.readQueryMs,readCompactMs=qs.readCompactMs,corrected=qs.fixedCount,
            weight=Weight,qaLength=Nqa,threads,verify,
            baseOT=c.baseBytes,smallGgm=c.smallBytes,baseVole=c.noiseBytes,extension=c.extBytes,trees=c.treeBytes,
            setupBytes=offline,setupSent=preSent,onlineSent=w.sent-preSent,onlineBytes=w.Total-offline,
            sent=w.sent,received=w.received,totalBytes=w.Total,onlineBpi=8.0*(w.Total-offline)/p.n,totalBpi=8.0*w.Total/p.n,
            c.bootstrapMs,c.seedMs,c.routeMs,c.wideMs,c.mergeMs,c.fftMs,offlineMs,rowsMs,correctionMs,labelMs,onlineMs=totalMs-offlineMs,totalMs,
            eliminations=b.eliminations,intersection=receiver?(int?)hit.Count(z=>z):null,
            peakMiB=Process.GetCurrentProcess().PeakWorkingSet64/1048576
        }));
    }
    // Deterministic error-injection audit for the split decoder.
    public static void SplitAudit(){
        int N=512;
        int[][] combos={
            new[]{0,0,0},new[]{1,0,0},new[]{2,1,0},new[]{4,0,0},new[]{0,2,0},
            new[]{1,2,0},new[]{5,0,0},
            new[]{1,1,1},new[]{2,1,1},new[]{2,2,2},new[]{1,2,1}};
        foreach(var c in combos){
            int r=c[0],h=c[1],ov=c[2];
            byte[] pick=new byte[N];for(int i=0;i<N;i++)pick[i]=1;
            uint[] s=new uint[3*Limit];
            ulong[] truth=new ulong[N];
            for(int i=0;i<r;i++){
                uint lo=(uint)(((i+1)*97+13)&Mask20);if(lo==0)lo=1;
                uint a=lo;for(int j=0;j<2*Limit;j++){s[j]^=a;a=F20(a,(uint)i);}
                truth[i]^=lo;
            }
            for(int k=0;k<h;k++){
                int i = k<ov ? k : r+(k-ov);
                uint hi=(uint)(((i+1)*193+29)&Mask20);if(hi==0)hi=1;
                uint b=hi;for(int j=0;j<Limit;j++){s[2*Limit+j]^=b;b=F20(b,(uint)i);}
                truth[i]^=(ulong)hi<<20;
            }
            ulong[] predicted=new ulong[N];
            bool ok=RepairSplit(s,pick,predicted,out int count);
            bool match=true;for(int i=0;i<N;i++)if(predicted[i]!=truth[i])match=false;
            Console.WriteLine("r="+r+" h="+h+" ov="+ov+" ok="+ok+" count="+count+" recovered="+match);
        }
    }
}


