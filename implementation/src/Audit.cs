using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Text;
public static partial class BandPsi {
    static Pair Hello(Wire w,string mode){
        byte[] msg=Hash256(12,Encoding.ASCII.GetBytes("SPSI-R6-QA384-S4|"+mode));
        RandomNumberGenerator.Fill(msg.AsSpan(16));
        w.Send(msg);byte[] other=w.Recv(32);
        Require(other.AsSpan(0,16).SequenceEqual(msg.AsSpan(0,16)),"profile mismatch");
        return Take(msg,16)^Take(other,16);
    }
}


