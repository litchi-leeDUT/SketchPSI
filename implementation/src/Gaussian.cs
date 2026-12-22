using System;
using System.Numerics;

public static partial class BandPsi {
    // Quadratic (finite-population) correction for a start grid of stride 64.
    // d >= g, A=n*s^2/(2*(1+s)*M^2). Bound the interval sum over D>=1 by
    // (1+ceil(sqrt((22/7)/A))) * 2^ceil(1.45*min(0,g)^2/(4*A)).
    // Floating point is used only to propose parameters. Verify by cross-products.
    static double GaussianScore(int n,int M,int width,int j){
        double s=j/1000.0, g=Math.Min(0,s*(128/(2+s)-(double)n/M));
        double A=n*s*s/(2*(1+s)*M*M);
        return (width-64)*Math.Log2(1+s)-Math.Log2(M*(1+Math.Ceiling(Math.Sqrt((22.0/7)/A))))-Math.Ceiling(1.45*g*g/(4*A));
    }
    static BigInteger CeilDiv(BigInteger a,BigInteger b)=>(a+b-1)/b;
    public static bool GaussianCertificate(int n,int slots,int width,int j,int bits){
        if(n<=0||slots<width||width<64||width%64!=0||j<=0||j>1000||bits<1)return false;
        BigInteger M=(slots-width)/64+1,h=j,t=1000;
        BigInteger u=(BigInteger)n*h*h,v=2*t*(t+h)*M*M; // A=u/v
        BigInteger q=BigInteger.Max(0,h*((2*t+h)*n-128*t*M)),r=t*(2*t+h)*M;
        BigInteger shift=CeilDiv(29*q*q*v,80*r*r*u);
        if(shift>width)return false;
        BigInteger l=0,b=1;
        while(7*b*b*u<22*v)b*=2;
        while(b-l>1){
            BigInteger mid=(l+b)/2;
            if(7*mid*mid*u>=22*v)b=mid;else l=mid;
        }
        return (M*(1+b)*BigInteger.Pow(t,width-64)<<(bits+(int)shift))<=BigInteger.Pow(t+h,width-64);
    }
    // Ceil of the geometric rank bound in units of 2^-54.
    static BigInteger RankUnits(Config p){
        if(p.gauss)return 128;  // each quadratic certificate checks 2^-47
        if(p.j==0)return 1;
        BigInteger M=p.Starts,h=p.j,t=1000;
        BigInteger num=h*(128*t*M-(2*t+h)*p.n),div=t*(2*t+h)*M;
        return CeilDiv(M*div*BigInteger.Pow(t,p.Width-64)<<54,num*BigInteger.Pow(t+h,p.Width-64));
    }
}
