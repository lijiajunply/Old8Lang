import csv, glob, statistics

ROOT = '/tmp/o8-c2-recheck'

def parse_ms(text):
    num, unit = text.replace(',', '').split()
    value = float(num)
    return value / 1000.0 if unit == 'μs' else value

def load(side, launch):
    fs = glob.glob(f'{ROOT}/{side}{launch}/results/*report.csv')
    if not fs:
        raise SystemExit(f'missing csv {side}{launch}')
    out = {}
    with open(fs[0], newline='', encoding='utf-8-sig') as f:
        for row in csv.DictReader(f):
            if row['Method'] != 'Il_HotExecute':
                continue
            scen = row['ScenarioName']
            key = 'ClosureCall_8Captures_50k' if 's_50k' in scen else (
                  'ClosureCreateAndCall_10k' if 'l_10k' in scen else scen)
            out[key] = dict(mean=parse_ms(row['Mean']), alloc=row['Allocated'])
    return out

rows = {}
for side in ('base', 'curr'):
    for r in (1, 2, 3):
        for scen, x in load(side, r).items():
            rows[(side, r, scen)] = x

print('raw (ms mean, alloc):')
for scen in sorted({k[2] for k in rows}):
    print(f'== {scen}')
    for side in ('base', 'curr'):
        vals = []
        for r in (1, 2, 3):
            x = rows[(side, r, scen)]
            vals.append(x['mean'])
            print(f'  {side}{r}: {x["mean"]:.4f} ms  {x["alloc"]}')
        print(f'  {side} spread {(max(vals)-min(vals))/min(vals):.1%}')

print('\npaired curr/base:')
for scen in sorted({k[2] for k in rows}):
    ratios = []
    for r in (1, 2, 3):
        b = rows[('base', r, scen)]['mean']
        c = rows[('curr', r, scen)]['mean']
        ratios.append(c / b)
        print(f'  {scen} r{r}: {c/b-1:+.1%}')
    print(f'  {scen} median-of-ratios {statistics.median(ratios)-1:+.1%}')
