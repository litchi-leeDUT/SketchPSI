"""Generate deterministic inputs or check a loopback run with fresh protocol randomness."""
import argparse, os, socket, subprocess, tempfile
from pathlib import Path

def inputs(folder, n):
    for name, values in [('x', range(n)), ('y', range(2*n-129,n-129,-1)),
                         ('expected', range(n-128,n))]:
        with (folder/(name+'.txt')).open('x',encoding='utf8',newline='\n') as out:
            out.writelines(f'item/{i}\n' for i in values)

def trial(folder, n, args):
    inputs(folder,n)
    with socket.socket() as sock:
        sock.bind(('127.0.0.1',0))
        port=str(sock.getsockname()[1])
    env={k:v for k,v in os.environ.items() if not k.startswith('PSI_')}
    flags=[port,str(args.permille),'4','true',str(args.tag82).lower()]
    dll=Path(__file__).resolve().parent/'implementation/bin/Release/net11.0/SketchPSI.dll'
    if not dll.exists():
        raise SystemExit('Build implementation in Release mode first.')
    cmd=['dotnet',str(dll)]
    with subprocess.Popen(cmd+['Y','y.txt','-']+flags,cwd=folder,env=env) as sender:
        try:
            subprocess.run(cmd+['X','x.txt','out.txt']+flags,cwd=folder,env=env,check=True,timeout=600)
            if sender.wait(timeout=60): raise SystemExit('Sender failed')
        finally:
            if sender.poll() is None: sender.kill()
    if sorted((folder/'out.txt').read_text().splitlines())!=sorted((folder/'expected.txt').read_text().splitlines()):
        raise SystemExit('Intersection mismatch')
    print('Verified all 128 common items.')

if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('--log-n',type=int,choices=[16,18,20],default=16)
    p.add_argument('--permille',type=int,choices=[50,85],default=50)
    p.add_argument('--tag82',action='store_true')
    p.add_argument('--generate',type=Path,help='Create inputs only in a new directory')
    args=p.parse_args()
    n=2**args.log_n
    if args.tag82 and args.log_n!=20:p.error('Tag82 requires --log-n 20')
    if args.generate:
        args.generate.mkdir()
        inputs(args.generate,n)
    else:
        with tempfile.TemporaryDirectory() as tmp:trial(Path(tmp),n,args)
