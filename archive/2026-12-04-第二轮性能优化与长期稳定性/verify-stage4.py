#!/usr/bin/env python3
"""仓库根运行。相同 HEAD 的候选关闭/入口/最终版本，顺序测量，不与测试争用 CPU。"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile

ROOT = Path(__file__).resolve().parents[2]
OUT = Path(__file__).resolve().parent / 'artifacts/stage4-completion'
DLL = Path('Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll')


def run(cmd, cwd, log, env=None):
    with log.open('w') as output:
        subprocess.run(cmd, cwd=cwd, env=env, stdout=output, stderr=subprocess.STDOUT, check=True)


def setup():
    base = Path(tempfile.mkdtemp(prefix='old8-stage4-'))
    revision = subprocess.check_output(['git', 'rev-parse', '3d8a0761'], cwd=ROOT, text=True).strip()
    for label in ['before', 'entry']:
        dest = base / label
        dest.mkdir()
        archive = subprocess.Popen(['git', 'archive', revision], cwd=ROOT, stdout=subprocess.PIPE)
        with tarfile.open(fileobj=archive.stdout, mode='r|') as files:
            files.extractall(dest, filter='data')
        if archive.wait() != 0:
            raise RuntimeError('git archive failed')
        if label == 'before':
            p = dest / 'Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs'
            source = p.read_text()
            a = source.index('        // 原生 List<object> 高频操作')
            b = source.index('        // 首先尝试', a)
            p.write_text(source[:a] + source[b:])
            p = dest / 'Old8Lang.Runtime/Execution/OperationHelpers/InstanceMethodTypeResolver.cs'
            source = p.read_text()
            a = source.index('        // 原生 List<object> 高频方法')
            b = source.index('        var method = ResolveInstanceMethod', a)
            p.write_text(source[:a] + source[b:])
            p = dest / 'Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs'
            source = p.read_text()
            a = source.index('                    // 热路径：int 局部槽')
            b = source.index('                    expression.Accept(this);', a)
            p.write_text(source[:a] + source[b:])
    controls = {'root': str(base), 'revision': revision,
                'before': 'HEAD with stage4 collection inference/emission and integer-add emission disabled; stage3 fixes retained',
                'entry': 'HEAD unchanged execution code', 'after': 'workspace patch',
                'overlay': 'identical current CrossMode/*.cs; adds opt-in stage4 catalog and exposes existing realworld definitions'}
    (OUT / 'controls.json').write_text(json.dumps(controls, indent=2))
    return controls


def validate_bdn(directory, count=3, expected_launches=None):
    expected_launches = expected_launches or {1, 2, 3}
    files = list((directory / 'results').glob('*full-compressed.json'))
    if len(files) != 1:
        raise RuntimeError(f'BDN output missing: {directory}')
    records = json.loads(files[0].read_text())['Benchmarks']
    if len(records) != count:
        raise RuntimeError(f'Expected {count} scenarios, got {len(records)}')
    for record in records:
        launches = {m['LaunchIndex'] for m in record['Measurements']
                    if m['IterationMode'] == 'Workload' and m['IterationStage'] == 'Result'}
        if not record['Statistics'] or launches != expected_launches:
            raise RuntimeError(f'BDN invalid samples: {record["FullName"]}')


def summarize():
    import statistics
    result = {'custom': {}, 'bdn': {}, 'scaling': {}}
    for version in ['before', 'entry', 'after']:
        rounds = []
        for i in range(1, 4):
            paths = list(OUT.glob(f'cross_mode_{version}-r{i}_*.json'))
            if len(paths) != 1:
                raise RuntimeError(f'Missing or duplicate round: {version}/{i}')
            report = json.loads(paths[0].read_text(encoding='utf-8-sig'))
            if report['HasFailures'] or len(report['Scenarios']) != 18:
                raise RuntimeError(f'Invalid report: {paths[0]}')
            rounds.append(report)
        for scenario in rounds[0]['Scenarios']:
            name = scenario['Name']
            metrics = [next(m for sc in r['Scenarios'] if sc['Name'] == name
                            for m in sc['ExecutePhases'] if m['Backend'] == 'IL' and m['Phase'] == 'HotExecute')
                       for r in rounds]
            result['custom'].setdefault(name, {})[version] = {
                'ms': statistics.median(m['MedianMs'] for m in metrics),
                'bytes': statistics.median(m['MedianAllocatedBytes'] for m in metrics),
                'roundMs': [m['MedianMs'] for m in metrics],
                'roundBytes': [m['MedianAllocatedBytes'] for m in metrics]}
    for version in ['before', 'after']:
        directory = OUT / ('bdn-' + version)
        validate_bdn(directory)
        for path in (directory / 'results').glob('*full-compressed.json'):
            for record in json.loads(path.read_text(encoding='utf-8-sig'))['Benchmarks']:
                name = record['Parameters'].split('=', 1)[1]
                groups = {}
                for m in record['Measurements']:
                    if m['IterationMode'] == 'Workload' and m['IterationStage'] == 'Result':
                        groups.setdefault(m['LaunchIndex'], []).append(m['Nanoseconds'] / m['Operations'])
                result['bdn'].setdefault(name, {})[version] = {
                    'meanUs': record['Statistics']['Mean'] / 1000,
                    'medianUs': record['Statistics']['Median'] / 1000,
                    'cvPercent': record['Statistics']['StandardDeviation'] / record['Statistics']['Mean'] * 100,
                    'bytes': record['Memory']['BytesAllocatedPerOperation'],
                    'launchMeanUs': [statistics.mean(groups[i]) / 1000 for i in sorted(groups)]}
    directory = OUT / 'bdn-scaling-after'
    if directory.exists():
        validate_bdn(directory, 9, {1})
        for path in (directory / 'results').glob('*full-compressed.json'):
            for record in json.loads(path.read_text(encoding='utf-8-sig'))['Benchmarks']:
                name = record['Parameters'].split('=', 1)[1]
                result['scaling'][name] = {'meanUs': record['Statistics']['Mean'] / 1000,
                    'bytes': record['Memory']['BytesAllocatedPerOperation']}
    (OUT / 'summary.json').write_text(json.dumps(result, indent=2))
    lines = ['# 阶段 4 同环境测量汇总', '', '自定义报告为三轮中位数的中位数；BDN 为清洗后样本均值。', '',
             '| 场景 | before ms/B | entry ms/B | after ms/B | after 相对 before 时间/分配 |',
             '|---|---:|---:|---:|---:|']
    for name, versions in result['custom'].items():
        a, b = versions['after'], versions['before']
        values = [f"{versions[v]['ms']:.4f} / {versions[v]['bytes']:,.0f}" for v in ['before', 'entry', 'after']]
        lines.append(f"| {name} | " + ' | '.join(values) + f" | {(a['ms']/b['ms']-1)*100:+.1f}% / {(a['bytes']/b['bytes']-1)*100:+.1f}% |")
    lines += ['', '| BDN 场景 | before µs/B | after µs/B | 时间/分配 |', '|---|---:|---:|---:|']
    for name, versions in result['bdn'].items():
        b, a = versions['before'], versions['after']
        lines.append(f"| {name} | {b['meanUs']:.2f} / {b['bytes']:,.0f} | {a['meanUs']:.2f} / {a['bytes']:,.0f} | {(a['meanUs']/b['meanUs']-1)*100:+.1f}% / {(a['bytes']/b['bytes']-1)*100:+.1f}% |")
    (OUT / 'summary.md').write_text('\n'.join(lines) + '\n')
    print('PASS: complete rounds, all backends validated; summary.json and summary.md written')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--setup', action='store_true')
    parser.add_argument('--summarize', action='store_true')
    parser.add_argument('--bdn', action='store_true')
    parser.add_argument('--object-recheck', action='store_true', help='isolated object timing recheck; preserves the first full BDN result')
    parser.add_argument('--scaling', action='store_true', help='final-only 9 complementary size scenarios, one BDN launch each')
    parser.add_argument('--versions', default='before,entry,after')
    args = parser.parse_args()
    OUT.mkdir(parents=True, exist_ok=True)
    if args.summarize:
        summarize()
        return
    controls = setup() if args.setup else json.loads((OUT / 'controls.json').read_text())
    base = Path(controls['root'])
    roots = {'before': base / 'before', 'entry': base / 'entry', 'after': ROOT}
    roots = {label: roots[label] for label in args.versions.split(',')}
    for label, checkout in roots.items():
        if checkout != ROOT:
            for source in (ROOT / 'Old8Lang.Benchmarks/Benchmarks/CrossMode').glob('*.cs'):
                shutil.copyfile(source, checkout / source.relative_to(ROOT))
        run(['dotnet', 'build', 'Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj', '-c', 'Release'],
            checkout, OUT / f'{label}-build.txt')
    patch = subprocess.check_output(['git', 'diff', '--', 'Old8Lang.Compiler', 'Old8Lang.Runtime', 'Old8Lang.Benchmarks'], cwd=ROOT)
    (OUT / 'code.patch').write_bytes(patch)
    identity = {'revision': controls['revision'], 'patchSha256': hashlib.sha256(patch).hexdigest(),
                'sourceSha256': {str(p.relative_to(ROOT)): hashlib.sha256(p.read_bytes()).hexdigest()
                                 for p in (ROOT / 'Old8Lang.Benchmarks/Benchmarks/CrossMode').glob('*.cs')},
                'binaries': {label: {name: hashlib.sha256((checkout / DLL.parent / name).read_bytes()).hexdigest()
                                    for name in ['Old8Lang.Compiler.dll', 'Old8Lang.Runtime.dll', 'Old8Lang.Benchmarks.dll']}
                             for label, checkout in roots.items()}}
    if (OUT / 'identity.json').exists():
        previous = json.loads((OUT / 'identity.json').read_text())
        identity['binaries'] = dict(previous.get('binaries', {}), **identity['binaries'])
    (OUT / 'identity.json').write_text(json.dumps(identity, indent=2))
    env = dict(os.environ, OLD8_BENCH_STAGE4='1')
    if args.bdn or args.scaling or args.object_recheck:
        env['OLD8_BENCH_SCENARIOS'] = 'CollectionList_10k,Stage4_Object_5000,Stage4_Filter_5000'
        if args.object_recheck:
            env['OLD8_BENCH_SCENARIOS'] = 'Stage4_Object_5000'
        if args.scaling:
            env['OLD8_BENCH_SCENARIOS'] = ','.join(f'Stage4_{task}_{size}' for task, sizes in [
                ('List', [1000, 5000, 20000]), ('Filter', [1000, 10000, 20000]), ('Object', [1000, 10000, 20000])] for size in sizes)
        for label, checkout in roots.items():
            prefix = 'bdn-scaling-' if args.scaling else 'bdn-object-recheck-' if args.object_recheck else 'bdn-'
            directory = OUT / (prefix + label)
            run(['dotnet', str(checkout / DLL), '--cross-mode', '--filter', '*Il_HotExecute*',
                 '--launchCount', '1' if args.scaling else '3', '--warmupCount', '15', '--iterationCount', '25', '--iterationTime', '250',
                 '--exporters', 'json', '--artifacts', str(directory)], checkout, OUT / f'{prefix}{label}.txt', env)
            validate_bdn(directory, 9 if args.scaling else 1 if args.object_recheck else 3, {1} if args.scaling else {1, 2, 3})
        print('PASS: valid BDN samples for all requested scenarios and launches')
        return
    labels = list(roots)
    for round_index in range(3):
        for label in labels[round_index:] + labels[:round_index]:
            run(['dotnet', str(roots[label] / DLL), '--cross-mode-report', '--filter', 'Stage4',
                 '--warmup', '30', '--rounds', '51', '--label', f'{label}-r{round_index + 1}', '--out', str(OUT)],
                roots[label], OUT / f'{label}-r{round_index + 1}.txt', env)
    print('PASS: 18 scenarios, all backends, 3 independent processes per version')


if __name__ == '__main__':
    main()
