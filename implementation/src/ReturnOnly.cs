using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using System.Threading.Tasks;

public static partial class BandPsi {
    // Prototype mode: the label-generation phase has run elsewhere (e.g. the
    // maintained RR22/VOLE OPRF) and produced one 32-byte label per input line.
    // This mode runs only the return protocol on those labels.
    // One-way Tag82 return on externally supplied labels. No resetup handshake
    // is performed because this comparison isolates the return layer.
    public static void SessionLabelsTag82(bool receiver,string input,string labelFile,string output,int port,int threads){
        workers=new ParallelOptions{MaxDegreeOfParallelism=threads};
        var (items,lines)=Load(input,receiver);
        var raw=File.ReadAllBytes(labelFile);
        Require(raw.Length==items.Length*32,"label byte count");
        var labels=new Item[items.Length];
        for(int i=0;i<labels.Length;i++)labels[i]=new Item{a=Take(raw,i*32),b=Take(raw,i*32+16)};
        Require(!receiver || !File.Exists(output),"use a new output file");
        var p=new Config(items.Length,50,true);
        p.low=62;p.bins=1<<20;
        using var w=new Wire(receiver,port);
        var watch=Stopwatch.StartNew();
        bool[] hit=Plain82(w,p,labels);
        long totalMs=watch.ElapsedMilliseconds;
        if(receiver){
            using var sink=new StreamWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false));
            for(int i=0;i<p.n;i++)if(hit[i])sink.WriteLine(lines[i]);
        }
        Console.WriteLine(JsonSerializer.Serialize(new {
            role=receiver?"X":"Y",mode="external-labels-tag82",n=p.n,tagWords=p.TagWords,
            permille=50,threads,totalMs,totalBytes=w.Total,returnBytes=w.Total,
            intersection=receiver?(int?)hit.Count(z=>z):null,
            peakMiB=Process.GetCurrentProcess().PeakWorkingSet64/1048576
        }));
    }

    public static void SessionLabelsTag81(bool receiver,string input,string labelFile,string output,int port,int threads){
        workers=new ParallelOptions{MaxDegreeOfParallelism=threads};
        var (items,lines)=Load(input,receiver);
        var raw=File.ReadAllBytes(labelFile);
        Require(raw.Length==items.Length*32,"label byte count");
        var labels=new Item[items.Length];
        for(int i=0;i<labels.Length;i++)labels[i]=new Item{a=Take(raw,i*32),b=Take(raw,i*32+16)};
        Require(!receiver || !File.Exists(output),"use a new output file");
        var p=new Config(items.Length,50,true);
        p.low=61;p.bins=1<<20;
        using var w=new Wire(receiver,port);
        var watch=Stopwatch.StartNew();
        bool[] hit=Plain81(w,p,labels);
        long totalMs=watch.ElapsedMilliseconds;
        if(receiver){
            using var sink=new StreamWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false));
            for(int i=0;i<p.n;i++)if(hit[i])sink.WriteLine(lines[i]);
        }
        Console.WriteLine(JsonSerializer.Serialize(new {
            role=receiver?"X":"Y",mode="external-labels-tag81",n=p.n,tagWords=p.TagWords,
            permille=50,threads,totalMs,totalBytes=w.Total,returnBytes=w.Total,
            intersection=receiver?(int?)hit.Count(z=>z):null,
            peakMiB=Process.GetCurrentProcess().PeakWorkingSet64/1048576
        }));
    }

    public static void SessionLabelsTag80(bool receiver,string input,string labelFile,string output,int port,int threads){
        workers=new ParallelOptions{MaxDegreeOfParallelism=threads};
        var (items,lines)=Load(input,receiver);
        var raw=File.ReadAllBytes(labelFile);
        Require(raw.Length==items.Length*32,"label byte count");
        var labels=new Item[items.Length];
        for(int i=0;i<labels.Length;i++)labels[i]=new Item{a=Take(raw,i*32),b=Take(raw,i*32+16)};
        Require(!receiver || !File.Exists(output),"use a new output file");
        var p=new Config(items.Length,50,true);
        p.low=60;p.bins=1<<20;
        using var w=new Wire(receiver,port);
        var watch=Stopwatch.StartNew();
        bool[] hit=Plain80(w,p,labels);
        long totalMs=watch.ElapsedMilliseconds;
        if(receiver){
            using var sink=new StreamWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false));
            for(int i=0;i<p.n;i++)if(hit[i])sink.WriteLine(lines[i]);
        }
        Console.WriteLine(JsonSerializer.Serialize(new {
            role=receiver?"X":"Y",mode="external-labels-tag80",n=p.n,tagWords=p.TagWords,
            permille=50,threads,totalMs,totalBytes=w.Total,returnBytes=w.Total,
            intersection=receiver?(int?)hit.Count(z=>z):null,
            peakMiB=Process.GetCurrentProcess().PeakWorkingSet64/1048576
        }));
    }

    public static void SessionLabels(bool receiver,string input,string labelFile,string output,int port,int permille,int threads,string sessionHex=null){
        workers=new ParallelOptions{MaxDegreeOfParallelism=threads};
        var (items,lines)=Load(input,receiver);
        var raw=File.ReadAllBytes(labelFile);
        Require(raw.Length==items.Length*32,"label byte count");
        var labels=new Item[items.Length];
        for(int i=0;i<labels.Length;i++)labels[i]=new Item{a=Take(raw,i*32),b=Take(raw,i*32+16)};
        Require(!receiver || !File.Exists(output),"use a new output file");
        var p=new Config(items.Length,permille,true);
        var qs=new PackedSketch(p);
        using var w=new Wire(receiver,port);
        var watch=Stopwatch.StartNew();
        bool sessionBound=!string.IsNullOrEmpty(sessionHex);
        Pair sid;
        if(sessionBound){
            var sessionBytes=Convert.FromHexString(sessionHex);
            Require(sessionBytes.Length==16,"session hex length");
            // The OPRF phase and the benchmark harness supply a fresh shared
            // session identifier; the return protocol uses it directly without
            // a second handshake.
            sid=Take(sessionBytes);
        }else{
            sid=Hello(w,"EXT-LABEL-RETURN-v1-"+string.Join("-",p.n,p.m,p.Width,p.segments,permille));
        }
        long handshakeMs=watch.ElapsedMilliseconds;
        long handshakeBytes=w.Total;
        bool[] hit=qs.Run(w,sid,labels);
        long totalMs=watch.ElapsedMilliseconds;
        if(receiver){
            using var sink=new StreamWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false));
            for(int i=0;i<p.n;i++)if(hit[i])sink.WriteLine(lines[i]);
        }
        Console.WriteLine(JsonSerializer.Serialize(new {
            role=receiver?"X":"Y",mode="external-labels",sessionBound,n=p.n,m=p.m,width=p.Width,segments=p.segments,
            permille,threads,attempt=qs.attempt,fixedCount=qs.fixedCount,
            handshakeMs,handshakeBytes,returnMs=totalMs-handshakeMs,totalMs,totalBytes=w.Total,
            returnBytes=w.Total-handshakeBytes,
            queryMs=qs.queryMs,waitPrefixMs=qs.waitPrefixMs,selMs=qs.selMs,prefixMs=qs.prefixMs,
            privateMs=qs.privateMs,decodeMs=qs.decodeMs,hintMs=qs.hintMs,replyMs=qs.replyMs,
            readQueryMs=qs.readQueryMs,readCompactMs=qs.readCompactMs,
            intersection=receiver?(int?)hit.Count(z=>z):null,
            peakMiB=Process.GetCurrentProcess().PeakWorkingSet64/1048576
        }));
    }
}
