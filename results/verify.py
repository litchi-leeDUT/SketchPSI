"""Run with Python 3.9+ from any directory. No benchmark execution or network access."""
from pathlib import Path
from collections import Counter, defaultdict
from statistics import median
from decimal import Decimal as D, ROUND_HALF_UP
import csv, re, math
base=Path(__file__).resolve().parent
def read(name):
    with (base/name).open(encoding='utf-8',newline='') as f:
        return list(csv.DictReader(f))
def check(ok,item):
    if not ok: raise ValueError(str(item))
def key(x):
    return tuple(x[k] for k in ('scenario','method','n','overlap'))
def fmt(q,digits=3):
    return str(q.quantize(D(1).scaleb(-digits),rounding=ROUND_HALF_UP))
a=read('measurements.csv')
s=read('summary.csv')
paper=(base.parent/'paper'/'SketchPSI.tex').read_text(encoding='utf-8')
history=(base/'historical_tables.tex').read_text(encoding='utf-8')
g=defaultdict(list)
for x in a:
    check(x['verified']=='1' and 0<=int(x['overlap'])<=int(x['n']),key(x))
    check(D(x['max_ms'])==max(D(x['receiver_ms']),D(x['sender_ms'])) and min(D(x['receiver_ms']),D(x['sender_ms']))>0,key(x))
    check(int(x['threads'])==(8 if x['scenario']=='AB8' else 4),key(x))
    g[key(x)].append(x)
count=Counter(x['scenario'] for x in a)
expected=dict(AB4=8,AB8=8,relay_lan=21,relay_r10=21,relay_r40=21,relay_r100=21,
              netem10=18,netem40=18,sweep=42,wifi=18,macwifi=18,tunnel=18,cloudkkrt=3)
check(count==expected and len(a)==235,count)
check(len(g)==len(s)==len(set(map(key,s)))==77 and set(g)==set(map(key,s)),'coverage')
totals={}
times={}
for y in s:
    k=key(y)
    sc,m,n,o=k
    ab=sc.startswith('AB')
    r=g[k]
    check(len(r)==int(y['reps'])==len(set(v['rep'] for v in r))==(4 if ab else 3),k)
    check(y['time']==('slower_endpoint' if ab else 'receiver'),k)
    t=[D(v['max_ms' if ab else 'receiver_ms']) for v in r]
    b=int(y['bytes'])
    check({max(int(v['receiver_bytes']),int(v['sender_bytes'])) for v in r}=={b} and b>0,k)
    check(math.isclose(float(y['bits_per_item']),8*b/int(n),rel_tol=1e-12),k)
    check([D(y[z]) for z in ('min_ms','median_ms','max_ms')]==[min(t),median(t),max(t)],k)
    if int(n)==2**20:
        check(totals.setdefault(m,b)==b,k)
    if sc!='sweep': times[sc,m]=median(t)
    elif int(o)==128:check(fmt(median(t)/1000)+' & '+fmt(D(b)*8/int(n),2) in history,k)
def table(tag):
    return history.split(r'\label{tab:'+tag+'}',1)[1].split(r'\end{tabular}',1)[0]
for tag,envs,methods in [
    ('pair',['relay_lan','relay_r100','relay_r40','relay_r10'],['qa50','qa85','tag82full85','ret','tag82','baxos','ribbon']),
    ('net',['wifi','tunnel','netem40','netem10'],['qa50','qa85','tag82full50','tag82full85','baxos','ribbon','kkrt'])]:
    for m in methods:
        vals=[fmt(times[sc,m]/1000) if (sc,m) in times else '--' for sc in envs]
        if tag=='net':vals=[fmt(D(totals[m])/10**6,2),fmt(D(totals[m])*8/2**20,2)]+vals
        check(' & '.join(vals) in table(tag),(tag,m,vals))
for stage in ['offline','rows','correction','label','return','max']:
    vals=[fmt(median(D(v[stage+'_ms']) for v in g[sc,m,'1048576','128']),1)
          for sc in ['AB4','AB8'] for m in ['v6','v7']]
    check(' & '.join(vals) in table('stages'),(stage,vals))
ret=3801089+1802240+493024
check(ret==totals['ret'] and totals['tag82']==8388608,'return')
for f,size in [('50',8808448),('85',9103360)]:
    check(446658+size+ret==totals['qa'+f] and
          446658+size+8388608==totals['tag82full'+f],f)
for m,b in [('ret','tag82'),('qa85','tag82full85'),('qa50','baxos'),('qa50','ribbon'),('qa50','kkrt')]:
    pct=fmt(100*(1-D(totals[m])/totals[b]),2)
    check(pct+r'\%' in paper,(m,b,pct))
    print(m,'vs',b,'bytes saved',pct+'%')
labels=re.findall(r'\\label\{([^}]+)\}',paper)
refs=re.findall(r'\\(?:eqref|ref)\{([^}]+)\}',paper)
check(len(labels)==len(set(labels)) and set(refs)<=set(labels),'labels and references')
cited={k.strip() for group in re.findall(r'\\cite(?:\[[^\]]*\])?\{([^}]+)\}',paper) for k in group.split(',')}
bib=re.findall(r'\\bibitem\{([^}]+)\}',paper)
check(len(bib)==len(set(bib)) and cited==set(bib),cited.symmetric_difference(bib))
print('OK:',len(a),'rows,',len(g),'groups,',len(bib),'citation keys. CSV and selected TeX tables agree.')
import wifi_tables as wifi
wifi.verify()
for rate,delta,wins in [('direct',-599,0),('100',-53,2),('40',273,5),('20',732,5),('10',1753,5)]:
    dt=[x['difference_ms'] for x in wifi.paired if str(x['link_mbps'])==rate]
    check(len(dt)==5 and median(dt)==delta and sum(v>0 for v in dt)==wins,rate)
for k,pct in [(18,'27.5'),(20,'43.9')]:
    corr=wifi.stats[k,10,'qa50']['median_ms']
    ribbon=wifi.stats[k,10,'rr22_ribbon']['median_ms']
    check(wifi.fmt(100*(1-corr/ribbon),1)==pct and pct+r'\%' in paper,(k,pct))
print('New and historical campaigns checked separately.')
million=[r for r in wifi.summary if r['log2_n']==20]
check(len(million)==18 and sum(r['count'] for r in million)==90 and all(r['median_ms']==r['slower_end_median_ms'] for r in million),'slower endpoint sensitivity')
check(fmt(100*(1-D(totals['qa50'])/totals['tag82full50']),2)=='12.99' and '12.99\\%' in paper,'5 percent control')
for workers,percentage in [(4,'20.0'),(8,'15.1')]:
    sc='AB'+str(workers)
    check(fmt(100*(1-times[sc,'v7']/times[sc,'v6']),1)==percentage and percentage+r'\%' in paper,sc)
print('Verified all 18 million-item endpoint summaries and both build comparisons.')

for method in ['qa50','qa85']:
    sweep=[r for r in a if r['scenario']=='sweep' and r['method']==method and int(r['n'])==2**20]
    check(Counter(int(r['overlap']) for r in sweep)=={k:3 for k in [0,128,104857,524288,1048576]},method)
    check(all(max(int(r['receiver_bytes']),int(r['sender_bytes']))==totals[method] for r in sweep),method)
for link,val in [('netem10','1.87'),('netem40','-0.57')]:
    diff=fmt((times[link,'tag82full50']-times[link,'qa50'])/1000,2)
    check(diff==val and diff.lstrip('-')+r'\,s' in paper,link)
small=wifi.stats[16,10,'qa50']['median_ms']/wifi.stats[16,10,'rr22_ribbon']['median_ms']
check(fmt(100*(small-1),1)=='19.6' and r'19.6\%' in paper,'small-set penalty')
n,d=2**20,1824
bits=(29*n+8,13*(n//4)+14*(3*n//4),64*((240*(2+9*d+16)+63)//64))
check(bits==tuple(8*x for x in (3801089,1802240,493024)) and sum(bits)==8*ret,'message sizes')
for formula in (r'29n+8',r'13n/4+14(3n/4)',r'3{,}944{,}192',r'48{,}770{,}824'):
    check(formula in paper,formula)
protocol=paper.split(r'\label{fig:flow}',1)[1].split(r'\end{figure}',1)[0]
check('bytes' not in protocol and protocol.count(r'\to ')==3,'protocol layout')
check(paper.count(r'\begin{tabular}')==3 and 'Hidden data' not in paper,'tables')
print('Checked message sizes, small-set penalty, 30 overlap runs and both loss comparisons.')

# Decoder records are separate from both CSV campaigns.
import json
ev=base/'evidence'
logs=json.loads((ev/'independent_bench.json').read_text())['rows']
check([r['rep'] for r in logs]==[0,1,2],'decoder trials')
for method,size,time in [('independent',6268913,'4.04'),('split',6096353,'3.18')]:
    trials=[r['returns'][method] for r in logs]
    for t in trials:
        check(t['verified'] and all(t[k]['totalBytes']==size and t[k]['threads']==8 and t[k]['n']==2**20 for k in 'XY'),method)
    check(fmt(median(D(str(t['wallMs'])) for t in trials)/1000,2)==time and time in paper,method)
    check(f'{size:,}' in paper,method)
check(fmt(100*(1-D(6096353)/6268913),2)=='2.75' and r'2.75\%' in paper,'decoder saving')
cases=[]
for line in (ev/'split_audit.txt').read_text().splitlines():
    z=dict(kv.split('=') for kv in line.split())
    r,h=int(z['r']),int(z['h'])-int(z['ov'])
    cases.append((r,h,z['recovered']=='True'))
check(len(cases)==11 and sum(ok and r+2*h<=4 for r,h,ok in cases)==9,'injected patterns')
check([(r,h) for r,h,ok in cases if not ok]==[(1,2),(5,0)],'outside examples')
for role,target in [('x',692),('y',525)]:
    peaks=[]
    for row in wifi.trials:
        if row['method']!='qa50' or int(row['n'])!=2**20:continue
        record=json.loads((ev/'memory'/(row['run_id']+'_'+role+'.json')).read_text())
        check(record['role']==role.upper() and record['totalBytes']==int(row['bytes']) and D(record['totalMs'])==D(row[role+'_ms']),row['run_id'])
        peaks.append(record['peakMiB'])
    check(len(peaks)==25 and median(peaks)==target and str(target)+r'\,MiB' in paper,role)
ab=[row for row in a if row['scenario']=='AB4' and row['method']=='v7']
for col,value in zip(('offline','rows','correction','label','return'),('0.88','0.69','0.60','0.81','1.57')):
    check(fmt(median(D(row[col+'_ms']) for row in ab)/1000,2)==value and value+r'\,s' in paper,col)
print('Verified 6 decoder trials, 11 injections, 50 peak working sets and 5 stage medians.')
# Verify the separate same-host campaign.
fastpsi_runs = read('evidence/fastpsi/FASTPSI_FINAL_TABLE.csv')
fastpsi_summary = read('evidence/fastpsi/FASTPSI_FINAL_TABLE_MEDIANS.csv')
fastpsi_cells = defaultdict(list)
for row in fastpsi_runs:
    check(row['verified'] == 'True' and row['intersection'] == row['output_lines'] == '128'
          and row['x_exit'] == row['y_exit'] == '0', row['run'])
    fastpsi_cells[row['method'], row['link']].append(row)
check(len(fastpsi_runs) == 90 and len(fastpsi_cells) == len(fastpsi_summary) == 18,
      'same-host campaign coverage')
for row in fastpsi_summary:
    cell = fastpsi_cells[row['method'], row['link']]
    check(sorted(int(run['rep']) for run in cell) == list(range(1, 6)), row)
    check(median(D(run['receiver_ms']) for run in cell) == D(row['receiver_ms_median'])
          and {run['total_bytes'] for run in cell} == {row['total_bytes']}, row)
host = {(row['method'], row['link']): (D(row['receiver_ms_median']), D(row['total_bytes']))
        for row in fastpsi_summary}
table = paper.split(r'\label{tab:xeon}', 1)[1].split(r'\end{tabular}', 1)[0]
names = {
    'KKRT16': 'KKRT16', 'RR22-Baxos': 'RR22 Baxos', 'RR22-Ribbon': 'RR22 Ribbon',
    'FastPSI': r'FastPSI~\cite{fastpsi}',
    'SketchPSI-5%': r'\scheme{} (0.952)', 'SketchPSI-8.5%': r'\scheme{} (0.921)',
}
expected_rows = []
for method, label in names.items():
    t10, b10 = host[method, '10Mbps']
    t100, b100 = host[method, '100Mbps']
    check(b10 == b100, (method, 'links disagree on volume'))
    expected_rows.append(' & '.join((label, fmt(b10 / 1000000, 2),
                                     fmt(t10 / 1000, 3), fmt(t100 / 1000, 3))) + r'\\')
check(table.split(r'\midrule', 1)[1].split(r'\bottomrule', 1)[0].strip().splitlines()
      == expected_rows, 'same-host comparison table')
sketch, fast = (host[m, '10Mbps'] for m in ('SketchPSI-5%', 'FastPSI'))
for x, y, percentage in zip(sketch, fast, ('45.9', '56.0')):
    check(fmt(100 * (1 - x / y), 1) == percentage and percentage + r'\%' in paper,
          ('same-host reduction', percentage))
print('Verified 90 same-host trials, 18 medians and both reported FastPSI reductions.')
