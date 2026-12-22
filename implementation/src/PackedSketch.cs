using System;
using System.Collections.Generic;
using System.Numerics;
using System.Diagnostics;
using System.Threading.Tasks;
public static partial class BandPsi {
    sealed partial class PackedSketch {
        const int Pbits=47;
        public double splitEnd,balEnd,hintEnd,queryEnd,recvEnd; public long prefixMs,privateMs,decodeMs;
        public double queryMs,waitPrefixMs,selMs,splitMs,balMs,hintMs,replyMs,readQueryMs,readCompactMs;
        public int attempt=-1;
        public int? fixedCount;
        public bool? success;
        public int head,low,words;
        public long BytesTotal(int n)=>1L+words*8L+QueryWords(n)*8L+PackedWords*8L;
        public PackedSketch(Config p){
            int h=BitOperations.Log2((uint)(p.n-1))+1;
            head=1<<h;low=Pbits-h;words=(head+p.n*(low+1)+63)/64;
        }
        public static bool TraceOn=>Environment.GetEnvironmentVariable("PSI_TRACE")=="1";
        public static void Tr(string s){if(TraceOn)Console.Error.WriteLine(DateTime.UtcNow.ToString("HH:mm:ss.fff")+" "+s);}
        static ulong Key(Item u,int k){
            if(k>=4){
                Span<byte> input=stackalloc byte[48],h=stackalloc byte[32];
                Put(input,0,u.a);Put(input,16,u.b);Put64(input,32,0x524548415348);Put64(input,40,(ulong)k);
                Hash256(4,input,h);
                return U64(h,0)>>17;
            }
            // Four disjoint 47-bit lanes outside the 40 suffix bits.
            if(k<2)return (k==0?u.b.L:u.b.H)>>17;
            return k==2?((u.a.L>>20)<<3)|(u.b.L&7):((u.a.H>>20)<<3)|(u.b.H&7);
        }
        static ulong Suffix(Item u)=>(u.a.L&Mask20)|((u.a.H&Mask20)<<20);
        // 47-bit keys, suffix carried along. Three-state comparison sort was
        // ~5x slower than this 8-bit LSD pass for n=2^20.
        static void SortKeys(ulong[] keys,ulong[] suffix){
            int n=keys.Length;if(n<2048){Array.Sort(keys,suffix);return;}
            var k2=new ulong[n];var v2=new ulong[n];var count=new int[256];
            var k=keys;var v=suffix;var kt=k2;var vt=v2;
            for(int p=0;p<6;p++){
                Array.Clear(count,0,256);int shift=p*8;
                for(int i=0;i<n;i++)count[(int)((k[i]>>shift)&255UL)]++;
                int sum=0;for(int b=0;b<256;b++){int c=count[b];count[b]=sum;sum+=c;}
                for(int i=0;i<n;i++){int d=(int)((k[i]>>shift)&255UL);int pos=count[d]++;kt[pos]=k[i];vt[pos]=v[i];}
                var t=k;k=kt;kt=t;t=v;v=vt;vt=t;
            }
            if(!ReferenceEquals(k,keys)){Array.Copy(k,keys,n);Array.Copy(v,suffix,n);}
        }
        internal ulong[] Encode(Item[] data,ulong[] suffix){
            int n=data.Length;var keys=new ulong[n];bool ok=false;
            for(attempt=0;attempt<10;attempt++){
                for(int i=0;i<n;i++){keys[i]=Key(data[i],attempt);suffix[i]=Suffix(data[i]);}
                SortKeys(keys,suffix);
                ok=true;
                for(int i=1;i<n;i++)if(keys[i]==keys[i-1]){ok=false;break;}
                if(ok)break;
            }
            Require(ok,"all ten prefix trials collided");
            var msg=new ulong[words];ulong mask=(1UL<<low)-1;
            for(int i=0;i<n;i++){
                WriteBits(msg,i+(int)(keys[i]>>low),1,1);
                WriteBits(msg,n+head+i*low,keys[i]&mask,low);
            }
            return msg;
        }
        int[] Select(ulong[] msg,Item[] data,byte[] pick,ulong[] predicted){
            int n=data.Length;int[] offset=new int[head+1];int k=0;
            for(int i=0;i<n+head;i++)if(ReadBits(msg,i,1)==0){
                Require(k<head,"header");offset[++k]=i+1-k;
            }
            Require(k==head&&offset[k]==n,"prefix count");
            int[] positions=new int[n];Array.Fill(positions,-1);
            for(int i=0;i<n;i++){
                ulong key=Key(data[i],attempt),lo=key&((1UL<<low)-1);int hi=(int)(key>>low);
                int first=offset[hi],last=offset[hi+1];
                while(last-first>8){
                    int mid=(first+last)/2;
                    if(ReadBits(msg,n+head+mid*low,low)<lo)first=mid+1;else last=mid+1;
                }
                for(int j=first;j<last;j++){
                    if(ReadBits(msg,n+head+j*low,low)!=lo)continue;
                    positions[i]=j;
                    // Keep all X aliases, with the first suffix as prediction.
                    if(pick[j]==0){pick[j]=1;predicted[j]=Suffix(data[i]);}
                    break;
                }
            }
            return positions;
        }
        static bool[] Finish(Item[] data,int[] pos,ulong[] actual){
            bool[] hit=new bool[pos.Length];
            for(int i=0;i<pos.Length;i++)if(pos[i]>=0)hit[i]=Suffix(data[i])==actual[pos[i]];
            return hit;
        }
        public bool[] Run(Wire w,Pair sid,Item[] data){
            var timer=Stopwatch.StartNew();int n=data.Length;
            var key=MatrixKey(sid);
            if(w.X){
                // Generate As+e while waiting for Y. Add only the message bit later.
                var secret=Ternary(Dim);
                var plain=Query(key,secret,new byte[n]);
                queryMs=timer.Elapsed.TotalMilliseconds;
                Tr("X query done");
                var tEnter=timer.Elapsed.TotalMilliseconds;
                attempt=w.Recv(1)[0];Require(attempt<10,"trial");
                Tr("X attempt "+attempt);
                var msg=new ulong[words];w.Read(Bytes(msg));
                Tr("X msg read");
                var tRead=timer.Elapsed.TotalMilliseconds;
                waitPrefixMs=tRead-tEnter;
                var pick=new byte[n];var pred=new ulong[n];
                var pos=Select(msg,data,pick,pred);
                Tr("X selected");
                selMs=timer.Elapsed.TotalMilliseconds-tRead;
                prefixMs=timer.ElapsedMilliseconds;
                for(int i=0;i<n;i++)plain[i]^=(ushort)(pick[i]<<15);
                var b=Quantize(sid,plain);Tr("X quantized");w.Send(Bytes(b));Tr("X query sent");
                queryEnd=timer.Elapsed.TotalMilliseconds;var reply=new ulong[PackedWords];w.Read(Bytes(reply));recvEnd=timer.Elapsed.TotalMilliseconds;
                Tr("X reply read");
                var tMark=timer.Elapsed.TotalMilliseconds;
                var moments=ReadCompact(sid,reply,secret,pick);
                Tr("X compact");
                readCompactMs=timer.Elapsed.TotalMilliseconds-tMark;
                privateMs=timer.ElapsedMilliseconds-prefixMs;
                for(int i=0;i<n;i++)if(pick[i]!=0)XorSplit(moments,i,pred[i]);
                success=RepairSplit(moments,pick,pred,out int repaired);fixedCount=repaired;
                Tr("X repaired ok="+success.Value+" count="+repaired);
                Require(success.Value,"local syndrome inconsistency");
                var hit=Finish(data,pos,pred);
                decodeMs=timer.ElapsedMilliseconds-prefixMs-privateMs;
                return hit;
            }else{
                var val=new ulong[n];var msg=Encode(data,val);
                Tr("Y encoded");
                w.Send(new byte[]{(byte)attempt});w.Send(Bytes(msg));
                Tr("Y prefix sent");
                prefixMs=timer.ElapsedMilliseconds;
                var b=new ulong[QueryWords(n)];
                var pending=Task.Run(()=>w.Read(Bytes(b)));
                var bits=SplitBits(val);Tr("Y split");splitEnd=timer.Elapsed.TotalMilliseconds;splitMs=splitEnd-prefixMs;var flags=new byte[2*Pchecks];Balance(bits,n,flags);Tr("Y balance");balEnd=timer.Elapsed.TotalMilliseconds;balMs=balEnd-splitEnd;var hint=Hint(key,bits,n);Tr("Y hint");hintEnd=timer.Elapsed.TotalMilliseconds;hintMs=hintEnd-balEnd;
                pending.GetAwaiter().GetResult();
                Tr("Y query read");
                var tReply=timer.Elapsed.TotalMilliseconds;readQueryMs=tReply-hintEnd;
                var reply=CompactReply(sid,hint,bits,Lift(sid,b,n),flags);Tr("Y compact reply");w.Send(Bytes(reply));Tr("Y reply sent");
                replyMs=timer.Elapsed.TotalMilliseconds-tReply;
                privateMs=timer.ElapsedMilliseconds-prefixMs;
                return null;
            }
        }
    }
}

