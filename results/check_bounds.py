"""Reproduce the finite arithmetic in SketchPSI. Python 3.10+, standard library.
Inputs are the manuscript's event counts. This is not a proof of the counts,
of the simulation games, of hardness, or of source/binary correspondence.
"""
from fractions import Fraction as F
from math import factorial as fac, comb, isqrt, ceil, log2
if not __debug__: raise SystemExit("Run without -O.")
n=2**20
delta=F(1,2**40)
def inv(k):return F(1,2**k)
# Corollary on the one-message bound and random cover.
U=2**256
assert delta+F((n-1)**2,U-1)<inv(39)
assert (delta+F(n*n,U))/n<=inv(60)*(1+inv(176))
assert F(2*(n-1),U)<inv(233)
gap=n*(101*inv(39)+inv(175)+inv(233))
assert gap<F(193,10**6)<1
rho=inv(60)*(1-F(1,4*n))
assert 64*(1-F(1,4))==48 and F(8,3)**48>2**62 and n*rho+inv(62)==delta
print('One-way (bits per batch)',60*n,60*n+6)
# Upper bound for the rounding tail, using upward-rounded fixed point
# products and a lower Taylor sum for exp(2^14*x).
D=2**192
x=F(49,10000)
def cosh_upper(z):
    z=abs(z)
    assert z<1
    terms=sum(z**i/fac(i) for i in range(0,25,2))
    return terms+z**26/fac(26)/(1-z*z/(27*28))
def tern(z):return (1+2*cosh_upper(z))/3
fine=tern(x)*cosh_upper(x)*cosh_upper(x/2)**2
coarse=fine*cosh_upper(2*x)
hint=sum(tern(a*x) for a in range(-63,65))/128
def mul(a,b):return (a*b+D-1)//D
def upperpower(v,k):
    a=ceil(v*D)
    out=D
    while k:
        if k&1:out=mul(out,a)
        a=mul(a,a)
        k//=2
    return out
num=mul(mul(upperpower(fine,393216),upperpower(coarse,131072)),upperpower(hint,1824))
den=sum((2**14*x)**j/fac(j) for j in range(257))
noise=480*F(num,D)/den
assert noise<inv(49)
print('Log2 rounding upper bound',round(log2(float(noise)),5))
cap=sum(inv(7*(i+j)+20*j)/fac(i)/fac(j) for j in range(4) for i in [max(0,5-2*j)])
ret=cap+inv(80)+inv(47)+inv(49)
assert cap<F(268,1000)*delta and (ret+inv(215))/(1-inv(215))<delta
prefix=29*n+8
query=55*n//4
answer=64*ceil(F(240*(2+9*1824+16),64))
bits=prefix+query+answer
assert bits==48770824 and answer==3944192
assert [round(100*(1-bits/(c*n)),2) for c in (60,62,63,64)]==[22.48,24.98,26.17,27.33]
for m,w,M,s,expected,tablelog in [(1101056,640,17168,F(97,1000),15351459,-53.04),
                                (1137920,384,17760,F(170,1000),15646371,-49.25)]:
    assert 446658+8*m+bits//8==expected
    assert m//64-4*(w//64-1)==M
    a=n*s*s/(2*(1+s)*M*M)
    g=s*(128/(2+s)-F(n,M))
    root=isqrt(ceil(F(22,7)/a)-1)+1
    pr=M*(1+s)**(64-w)*(1+root)*2**ceil(F(145,100)*min(0,g)**2/(4*a))
    assert pr<inv(47) and round(log2(float(pr)),2)==tablelog
    print('Table cells, rank log2, total bytes',m,tablelog,expected)
N=3**13
hall=2*sum(comb(384,k)*comb(512,k-1)*F(k-1,512)**(4*k) for k in range(5,385))
assert hall<inv(71)
# Bound (1+1/512)^N by exp(N/512). The Taylor upper bound
# exp(1/512) <= 1/(1-1/512) allows a small rational block check.
assert F(512,511)**1024<8
assert 512*8**ceil(F(N,1024))*F(4,5)**16384<inv(200)
Q=2**64
J=Q+2**36
K0=16*1024+6
BL=n*1824//8
BA=32*ceil(F(N,128))+8*ceil(F(N,16))
assert (BL,BA)==(239075328,1195760)
def beta(b):return comb(b,2)*inv(128)
# The P-256 group order minus one exceeds 2^255.
# Appendix C. Check the prose and the accounting identity, conditional on
# the manual coverage of the comparisons and their query caps.
from pathlib import Path
paper=(Path(__file__).resolve().parents[1]/"paper"/"SketchPSI.tex").read_text(encoding="utf8")
ledger=" ".join(paper.split(r'\label{app:ledger}',1)[1].split(r'\section{',1)[0].split())
s1,rest=ledger.split("In S1, ",1)[1].split("In L2, ",1)
l2,l3=rest.split("At the final split in L3, ",1)
# Check that each of the eight descriptions and the multiplicities remain present.
# The text checks cannot establish the underlying security assumptions.
descriptions=[
    (s1,"OT index and branch identify the unselected pad"),
    (s1,"tree and level locate the hidden parent in a small tree"),
    (s1,"type, octet, leaf and block identify the call that uses the missing seed"),
    (l2,"tree and level likewise locate the interior parent"),
    (l3,"left and right keys select separate entries for the last parent of a given tree"),
    (l3,"tree, level and branch identify the other hash pad"),
    (l3,"tree and conversion key identify the missing leaf"),
]
for view,phrase in descriptions:
    assert view.count(phrase)==1,phrase
# The left and right keys in the shared sentence count separately.
n_families=len(descriptions)+1
assert n_families==8 and r"8\cdot2\cdot2\cdot4 J_q/2^{128}=128J_q/2^{128}" in ledger
hidden=n_families*2*2*4
assert hidden==128
terms={
    "hidden entries":hidden*J*inv(128),
    "occupied keys":8*K0*J*inv(128),
    "digest and label collisions":4*J*J*inv(256),
    "point query":2*Q*inv(255),
    "group exceptions":12*256*inv(255),
    "row rejection":inv(120),
    "matrix":2*beta(BL),
    "setup":4*beta(BA),
}
eps_H=sum(terms.values())
first_label_hit=Q*inv(128)
sim=eps_H+first_label_hit
# Fourth revision, with the same conservative group denominator.
assert sim==(128+8*K0)*J*inv(128)+4*J*J*inv(256)+Q*inv(128)+(2*Q+12*256)*inv(255)+inv(120)+2*beta(BL)+4*beta(BA)
correct=(inv(47)+hall+inv(200)+ret+sim)/delta
privacy=correct+n*inv(64)/delta
lg_corr=inv(47)+hall+inv(200)
lg_priv=n*inv(64)+first_label_hit
assert privacy*delta==lg_corr+lg_priv+ret+eps_H
print("Appendix C: 8 families, grouped and ungrouped charges agree exactly.")
assert sim<inv(46) and correct<F(300,1000) and privacy<F(363,1000)
print('Allowances in units of 2^-40',float(correct),float(privacy))
print('All arithmetic checks passed.')
