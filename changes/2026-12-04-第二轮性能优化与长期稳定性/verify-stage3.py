#!/usr/bin/env python3
"""从仓库根运行；对两个原始快照与当前版本顺序进行三轮独立进程采样。"""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile

ROOT = Path(__file__).resolve().parents[2]
CHANGE = Path(__file__).resolve().parent
OUT = CHANGE / 'artifacts/stage3-verification'
CATALOG = Path('Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs')
DLL = Path('Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll')


def run(command, cwd, log, env=None):
    with log.open('w') as output:
        subprocess.run(command, cwd=cwd, stdout=output, stderr=subprocess.STDOUT, check=True, env=env)


def validate_bdn(directory):
    files = list((directory / 'results').glob('*full-compressed.json'))
    if len(files) != 1:
        raise RuntimeError(f'BDN result missing or ambiguous: {directory}')
    benchmarks = json.loads(files[0].read_text())['Benchmarks']
    if len(benchmarks) != 3:
        raise RuntimeError(f'Expected three closure benchmarks, found {len(benchmarks)}')
    for benchmark in benchmarks:
        if not benchmark['Statistics'] or benchmark['Statistics']['N'] <= 0:
            raise RuntimeError(f'No valid samples: {benchmark["FullName"]}')
        launches = {m['LaunchIndex'] for m in benchmark['Measurements']
                    if m['IterationMode'] == 'Workload' and m['IterationStage'] == 'Result'}
        if launches != {1, 2, 3}:
            raise RuntimeError(f'Expected three successful launches: {benchmark["FullName"]}')
    return files[0]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--reuse-controls', action='store_true')
    parser.add_argument('--bdn-only', action='store_true')
    parser.add_argument('--versions', help='可选逗号分隔版本名，默认全部')
    args = parser.parse_args()
    OUT.mkdir(parents=True, exist_ok=True)
    if args.reuse_controls:
        controls = json.loads((OUT / 'controls.json').read_text())
        base = Path(controls['root'])
    else:
        base = Path(tempfile.mkdtemp(prefix='old8-stage3-control-'))
        controls = {'root': str(base), 'controls': {'before-stage3': '4a68ce76', 'before-followup': 'afe1b319', 'stage3-only': '5da73725'},
                    'catalogOverlay': 'current CrossModeScenarioCatalog.cs (adds ClosureCapturedDelegate_50k only)'}
        for label, revision in controls['controls'].items():
            dest = base / label
            dest.mkdir()
            archive = subprocess.Popen(['git', 'archive', revision], cwd=ROOT, stdout=subprocess.PIPE)
            with tarfile.open(fileobj=archive.stdout, mode='r|') as files:
                files.extractall(dest, filter='data')
            if archive.wait() != 0:
                raise RuntimeError('git archive failed')
            shutil.copyfile(ROOT / CATALOG, dest / CATALOG)
            (dest / CATALOG).touch()
        (OUT / 'controls.json').write_text(json.dumps(controls, indent=2))
    roots = {label: base / label for label in controls['controls']}
    roots['after'] = ROOT
    if args.versions:
        roots = {label: roots[label] for label in args.versions.split(',')}
    for label, checkout in roots.items():
        if args.bdn_only and checkout != ROOT:
            # 只统一场景筛选器，不改 Setup/HotExecute 的测量体。
            rel = Path('Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs')
            shutil.copyfile(ROOT / rel, checkout / rel)
            (checkout / rel).touch()
        run(['dotnet', 'build', 'Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj', '-c', 'Release'],
            checkout, OUT / f'{label}-build.txt')
    if args.bdn_only:
        env = dict(os.environ, OLD8_BENCH_SCENARIOS='ClosureCall_8Captures_50k,ClosureCapturedDelegate_50k,ClosureCreateAndCall_10k')
        for label, checkout in roots.items():
            directory = OUT / ('bdn-' + label)
            previous = {p: p.stat().st_mtime_ns for p in (directory / 'results').glob('*full-compressed.json')}
            run(['dotnet', str(checkout / DLL), '--cross-mode', '--filter', '*Il_HotExecute*',
                 '--launchCount', '3', '--warmupCount', '5', '--iterationCount', '15',
                 '--iterationTime', '100', '--exporters', 'json', '--artifacts', str(OUT / ('bdn-' + label))],
                checkout, OUT / ('bdn-' + label + '.txt'), env=env)
            result = validate_bdn(directory)
            if result.stat().st_mtime_ns == previous.get(result):
                raise RuntimeError(f'BDN did not write a fresh result: {directory}')
        print('PASS: three scenarios and three successful BDN launches per selected version')
        return
    # 构建和测量分离，轮换版本顺序；每条命令均启动新进程并校验所有结果。
    labels = list(roots)
    for round_index in range(3):
        order = labels[round_index:] + labels[:round_index]
        for label in order:
            run(['dotnet', str(roots[label] / DLL), '--cross-mode-report', '--filter', 'Closure',
                 '--warmup', '30', '--rounds', '51', '--label', f'verify-{label}-r{round_index + 1}',
                 '--out', str(OUT)], roots[label], OUT / f'{label}-r{round_index + 1}.txt')
    print(f'PASS: {3 * len(roots)} independent processes; raw reports: {OUT}')


if __name__ == '__main__':
    main()
