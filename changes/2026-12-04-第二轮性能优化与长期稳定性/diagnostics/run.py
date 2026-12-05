"""Run from any directory; independent processes, rotate startup order, preserve raw samples."""
import hashlib
import json
from pathlib import Path
import platform
import subprocess
import time
import tempfile

here = Path(__file__).resolve().parent
root = here.parents[2]
out = here.parent / 'artifacts' / 'completion'
out.mkdir(exist_ok=True)
dll = here / 'bin/Release/net10.0/Diagnostics.dll'
app = root / 'Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll'
temporary = tempfile.TemporaryDirectory(prefix='old8-stage5-')
script = Path(temporary.name) / 'startup.old8'
script.write_text('result:int <- 0\nfor i <- 0, i < 100, i <- i + 1 { result <- result + i }\nPrintLine(result)\n')
identity = {'head': subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=root, text=True).strip(),
            'platform': platform.platform(), 'dotnet': subprocess.check_output(['dotnet', '--info'], text=True),
            'sha256': {str(p.relative_to(root)): hashlib.sha256(p.read_bytes()).hexdigest() for p in [dll, app]}}
(out / 'identity.json').write_text(json.dumps(identity, indent=2))
commands = {'minimal': ['dotnet', str(dll), 'minimal'], 'profile': ['dotnet', str(dll), 'startup']}
commands.update({mode: ['dotnet', str(app), mode, str(script)] for mode in ['-f', '-il', '-vm']})
rows = []
for round in range(11):
    names = list(commands)
    names = names[round % len(names):] + names[:round % len(names)]
    for name in names:
        start = time.perf_counter()
        result = subprocess.run(commands[name], capture_output=True, text=True, check=True, timeout=60)
        ms = (time.perf_counter() - start) * 1000
        stdout = result.stdout.strip()
        detail = json.loads(stdout) if name == 'profile' else None
        if name != 'profile' and '4950' not in stdout.splitlines():
            raise RuntimeError((name, stdout, result.stderr))
        rows.append({'round': round, 'name': name, 'ms': ms, 'detail': detail})
(out / 'startup.json').write_text(json.dumps(rows, indent=2))
temporary.cleanup()
for round in range(3):
    result = subprocess.run(['dotnet', str(dll), 'channels'], capture_output=True, text=True, check=True, timeout=300)
    (out / f'channels-{round}.json').write_text(json.dumps(json.loads(result.stdout), indent=2))
print('Startup 55 processes; channels 3 processes complete; all count/checksum checks passed.')
