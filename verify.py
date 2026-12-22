import hashlib, subprocess, sys
from pathlib import Path
root=Path(__file__).resolve().parent
for line in (root/'SHA256SUMS').read_text().splitlines():
    digest,name=line.split('  ',1)
    if hashlib.sha256((root/name).read_bytes()).hexdigest()!=digest:
        raise SystemExit('Checksum mismatch in '+name)
print('Manifest verified.',flush=True)
for script in ['verify.py','check_bounds.py']:
    subprocess.run([sys.executable,'-B',str(root/'results'/script)],check=True)
