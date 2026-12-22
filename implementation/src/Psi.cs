using System;
using System.Text;
using System.Text.Json;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
public static partial class BandPsi {
    struct Tag : IComparable<Tag> {
        public int hi;public ulong lo;
        public int CompareTo(Tag other)=>hi==other.hi?lo.CompareTo(other.lo):hi.CompareTo(other.hi);
    }
    static void WriteBits(ulong[] a,int at,ulong v,int bits){
        int i=at>>6,s=at&63;a[i]|=v<<s;if(s+bits>64)a[i+1]|=v>>(64-s);
    }
    static ulong ReadBits(ulong[] a,int at,int bits){
        int i=at>>6,s=at&63;ulong v=a[i]>>s;
        if(s+bits>64)v|=a[i+1]<<(64-s);
        return v&((1UL<<bits)-1);
    }
    // Multiset encoding with unary bucket sizes. Sort low parts WITHIN each
    // bucket too, so no relative input ordering is sent when high parts repeat.
    static ulong[] Pack(Config p,Tag[] tags){
        int[] ends=new int[p.bins];foreach(var t in tags)ends[t.hi]++;
        int total=0;for(int k=0;k<p.bins;k++){total+=ends[k];ends[k]=total;}
        ulong[] rem=new ulong[p.n];foreach(var t in tags)rem[--ends[t.hi]]=t.lo;
        var payload=new ulong[p.TagWords];
        for(int b=0;b<p.bins;b++){
            int first=ends[b],last=b==p.bins-1?p.n:ends[b+1];
            if(last-first>1)Array.Sort(rem,first,last-first);
            for(int j=first;j<last;j++){
                WriteBits(payload,b+j,1,1);WriteBits(payload,p.n+p.bins+j*p.low,rem[j],p.low);
            }
        }
        return payload;
    }
    static bool[] Match(Config p,Tag[] tags,ulong[] payload){
        int[] offsets=new int[p.bins+1];int b=0;
        for(int i=0;i<p.n+p.bins;i++)if(ReadBits(payload,i,1)==0){
            Require(++b<=p.bins,"invalid unary length");offsets[b]=i+1-b;
        }
        Require(b==p.bins && offsets[b]==p.n,"invalid tag shape");
        var hit=new bool[p.n];
        for(int i=0;i<p.n;i++){
            Tag t=tags[i];
            for(int j=offsets[t.hi];j<offsets[t.hi+1];j++)
                if(ReadBits(payload,p.n+p.bins+j*p.low,p.low)==t.lo){hit[i]=true;break;}
        }
        return hit;
    }
    public static void LocalTests(){
        workers=new ParallelOptions{MaxDegreeOfParallelism=3};
        foreach(int n in new[]{1,7,61,256,1000,4096,9973,65536}){
            var p=new Config(n,0);
            var a=new Tag[n];for(int i=0;i<n;i++)a[i]=new Tag{hi=i%3==0?0:p.bins-1,lo=(ulong)(i%67)};
            var f=Pack(p,a);Array.Reverse(a);
            Require(Pack(p,a).SequenceEqual(f),"order");
            Require(Match(p,a,f).All(z=>z),"codec positive");
            for(int i=0;i<n;i++)a[i].lo=1UL<<(p.low-1);
            Require(!Match(p,a,f).Any(z=>z),"codec negative");
            var x=new Item[n];for(int i=0;i<n;i++)x[i]=new Item{a=new Pair((ulong)i,5)};
            var band=new Band(p);band.Fill(p,x,new Pair(1,2));band.Solve(p,true);
            if(n>1){
                Array.Clear(band.rows,0,p.words);bool rejected=false;
                try{band.Solve(p,false);}catch(InvalidDataException){rejected=true;}catch(AggregateException e) when(e.GetBaseException() is InvalidDataException){rejected=true;}
                Require(rejected,"zero row not rejected");
            }
        }
        Console.WriteLine("PASS 8 sizes, exact OKVS decode, rank abort, tag multiset, padding and order");
    }
}

