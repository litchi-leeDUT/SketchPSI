"""Recompute the new campaign and its typeset tables. No access to the benchmark hosts."""
from pathlib import Path
from decimal import Decimal as D, ROUND_HALF_UP
from statistics import median
from collections import defaultdict
import csv,sys
base=Path(__file__).resolve().parent
def read(name):
    with (base/name).open(encoding='utf-8-sig',newline='') as f:return list(csv.DictReader(f))
def fmt(q,n=3):return str(D(q).quantize(D(1).scaleb(-n),rounding=ROUND_HALF_UP))
def sec(ms):return fmt(D(ms)/1000)
def require(ok,why):
    if not ok:raise ValueError(why)
def export(name,data,write):
    if write:
        with (base/name).open('w',encoding='utf-8',newline='') as f:
            w=csv.DictWriter(f,fieldnames=data[0]);w.writeheader();w.writerows(data)
    else:require(read(name)==[{k:str(v) for k,v in r.items()} for r in data],name)
trials=read('wifi_trials.csv')
require(len(trials)==len({x['run_id'] for x in trials})==190,'duplicate/missing')
g=defaultdict(dict)
for x in trials:
    n=int(x['n'])
    k=n.bit_length()-1
    uid=x['run_id']
    r=int(x['mbps_each'] or '0')
    m=x['method']
    require(n==2**k and x['overlap']=='128' and x['verified'].lower()=='true' and x['topology']=='wifi' and x['attempt']=='1',uid)
    require(x['link']==('relay' if r else 'direct') and int(x['added_rtt_ms'])==(40 if r else 0),uid)
    require(max(D(x['x_ms']),D(x['y_ms']))==D(x['max_ms']),uid)
    require(max(int(x['x_total_bytes']),int(x['y_total_bytes']))==int(x['bytes']),uid)
    require(abs(D(x['bits_per_item'])-D(x['bytes'])*8/n)<D('1e-9'),uid)
    require(x['owner']==('B' if k==20 and m in ('qa50','tag82full50') else 'C'),uid)
    g[k,r,m][int(x['rep'])]=x
rates=(0,100,40,20,10)
names={'kkrt16':'KKRT16','rr22_baxos':'RR22 Baxos','rr22_ribbon':'RR22 Ribbon','qa50':r'\scheme{} (0.952)','qa85':r'\scheme{} (0.921)'}
scale={(k,r,m) for k in (16,18,20) for r in (0,10) for m in names}
matched={(20,r,m) for r in rates for m in ['qa50','tag82full50']}
require(set(g)==scale|matched and len(scale&matched)==2,'design')
summary=[]
stats={}
for key,runs in sorted(g.items()):
    k,r,m=key
    require(set(runs)==set(range(1,6)),key)
    require(len({x['bytes'] for x in runs.values()})==1,'inconsistent bytes')
    b=int(runs[1]['bytes'])
    t=[D(x['x_ms']) for x in runs.values()]
    z=dict(log2_n=k,link_mbps=r or 'direct',method=m,count=len(t),bytes=b,bits_per_item=fmt(D(b)*8/(2**k),4),
           min_ms=min(t),median_ms=median(t),max_ms=max(t),sender_median_ms=median(D(x['y_ms']) for x in runs.values()),
           slower_end_median_ms=median(D(x['max_ms']) for x in runs.values()))
    stats[key]=z
    summary.append(z)
paired=[]
pair_lines=[]
for row,r in enumerate(rates):
    q=g[20,r,'qa50'];t=g[20,r,'tag82full50']
    ds=[]
    for rep in range(1,6):
        u,v=q[rep],t[rep]
        require(u['block']==v['block'] and int(u['bytes'])==15351459 and int(v['bytes'])==17643714,u['block'])
        d=D(v['x_ms'])-D(u['x_ms'])
        ds.append(d)
        paired.append(dict(block=u['block'],link_mbps=r or 'direct',rep=rep,qa50_ms=u['x_ms'],tag82_ms=v['x_ms'],difference_ms=d))
    w=sum(x>0 for x in ds)
    med=median(ds)
    tag=stats[20,r,'tag82full50']['median_ms']
    qa=stats[20,r,'qa50']['median_ms']
    name=str(r)+' Mbps' if r else 'Direct'
    pair_lines.append(f'{name} & {sec(tag)} & {sec(qa)} & ${med:+.0f}$ & ${min(ds):+.0f}$ & ${max(ds):+.0f}$ & {w}/5'+r'\\')
scale_lines=[]
for m,name in names.items():
    cells=[]
    for k in (16,18,20):
        a,b=stats[k,0,m],stats[k,10,m]
        require(a['bytes']==b['bytes'],m)
        cells.extend([fmt(D(a['bytes'])*8/2**k,1),sec(b['median_ms'])])
    scale_lines.append(name+' & '+' & '.join(cells)+r'\\')
def verify(write=False):
    export('wifi_summary.csv',summary,write)
    export('paired_differences.csv',paired,write)
    paper=(base.parent/'paper'/'SketchPSI.tex').read_text(encoding='utf-8')
    # Table 1 is the 10 Mbps slice. Table 2 shows the rate-limited runs.
    for label,expected in [('mainwifi',scale_lines),('matched',[line for line in pair_lines if not line.startswith('Direct ')])]:
        table=paper.split(r'\label{tab:'+label+'}',1)[1].split(r'\end{tabular}',1)[0]
        rows=[line for line in table.splitlines() if ' & ' in line and line.endswith(r'\\') and line.split(' & ')[0] in list(names.values())+['Direct']+[str(r)+' Mbps' for r in rates if r]]
        require(rows==expected,(label,rows,expected))
    require(sum(x['link']=='direct' for x in trials)==80 and sum(x['link']=='relay' for x in trials)==110,'link counts')
    print('Checked 190 unique Wi-Fi trials, 38 cells, 25 pairs, 30 scale cells including two shared cells. Tables agree.')
    print(*pair_lines,sep='\n')
if __name__=='__main__':verify('--write' in sys.argv)
