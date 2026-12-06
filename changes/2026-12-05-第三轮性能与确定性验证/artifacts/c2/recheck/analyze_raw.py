import re, statistics

LOG = '/tmp/o8-c2-recheck/raw/il-ab.log'
label = None
data = {}  # (side, scen, order, r) -> (iterations, alloc)
for line in open(LOG, encoding='utf-8'):
    line = line.strip()
    m = re.match(r'^(BASE|CURR) (\S+) (r|rev)(\d)$', line)
    if m:
        label = (m.group(1), m.group(2), m.group(3), int(m.group(4)))
        continue
    m = re.match(r'backend=il scenario=(\S+) iterations=(\d+) elapsed=([\d.]+)s allocPerIteration=([\d.]+)B', line)
    if m and label:
        data[label] = (int(m.group(2)), float(m.group(4)), float(m.group(3)))
        label = None

print('runs:', len(data))
scens = sorted({k[1] for k in data})
for scen in scens:
    print(f'== {scen}')
    for side in ('BASE', 'CURR'):
        for order in ('r', 'rev'):
            vals = [data[(side, scen, order, r)][0] for r in (1, 2, 3) if (side, scen, order, r) in data]
            allocs = [data[(side, scen, order, r)][1] for r in (1, 2, 3) if (side, scen, order, r) in data]
            print(f'  {side} {order}: iterations {vals} | alloc {allocs}'
                  + (f' | mean {statistics.mean(vals):.0f}' if vals else ''))
    # forward pairs
    print('  forward (curr/base):')
    for r in (1, 2, 3):
        b = data.get(('BASE', scen, 'r', r)); c = data.get(('CURR', scen, 'r', r))
        if b and c:
            print(f'    r{r}: {c[0]/b[0]-1:+.1%}')
    print('  reverse (curr/base):')
    for r in (1, 2, 3):
        b = data.get(('BASE', scen, 'rev', r)); c = data.get(('CURR', scen, 'rev', r))
        if b and c:
            print(f'    rev{r}: {c[0]/b[0]-1:+.1%}')
    all_ratios = []
    for order in ('r', 'rev'):
        for r in (1, 2, 3):
            b = data.get(('BASE', scen, order, r)); c = data.get(('CURR', scen, order, r))
            if b and c:
                all_ratios.append(c[0] / b[0])
    if all_ratios:
        print(f'  median-of-ratios (6): {statistics.median(all_ratios)-1:+.1%}')
