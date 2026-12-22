using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Security.Cryptography;
public static partial class BandPsi {
    // Return path: derive an independent random item for every keyed label.
    // The frame binds the full input digest, session and two field coordinates.
    static Item FilterItem(Pair sid,Item x,Pair key){
        Span<byte> b=stackalloc byte[80],h=stackalloc byte[32];
        Put(b,0,sid);Put(b,16,x.a);Put(b,32,x.b);
        Put(b,48,key);Put64(b,64,0x51413634);
        Put64(b,72,0x46494c544552);
        Hash256(11,b,h);
        return new Item{a=Take(h),b=Take(h,16)};
    }
}

