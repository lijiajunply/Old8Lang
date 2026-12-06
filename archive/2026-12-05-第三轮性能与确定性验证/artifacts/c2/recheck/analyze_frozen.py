import json, glob, statistics

ROOT = '/tmp/o8-c2-recheck/frozen'
SCENS = ('FunctionCall_8Args_30k', 'ObjectFieldAndMethod_20k',
         'ObjectCreateAndField_10k', 'PolymorphicDispatch_10k')

def load(label):
    fs = glob.glob(f'{ROOT}/*{label}*.json')
    if not fs:
        raise SystemExit(f'missing {label}')
    return json.load(open(fs[0], encoding='utf-8-sig'))

for scen in SCENS:
    print(f'== {scen} (IL HotExecute, median ms / alloc B)')
    group = 'f' if scen.startswith('Function') else 'o'
    bmed, cmed, ratios = [], [], []
    for r in (1, 2, 3):
        b = next(p for s in load(f'{group}b{r}')['Scenarios']
                 if s['Name'] == scen
                 for p in s['ExecutePhases'] if p['Backend'] == 'IL' and p['Phase'] == 'HotExecute')
        c = next(p for s in load(f'{group}c{r}')['Scenarios']
                 if s['Name'] == scen
                 for p in s['ExecutePhases'] if p['Backend'] == 'IL' and p['Phase'] == 'HotExecute')
        bmed.append(b['MedianMs']); cmed.append(c['MedianMs'])
        rt = c['MedianMs'] / b['MedianMs']
        ratios.append(rt)
        print(f'  r{r}: base {b["MedianMs"]:.4f} curr {c["MedianMs"]:.4f} -> {rt-1:+.1%} | '
              f'mean {b["MeanMs"]:.4f}->{c["MeanMs"]:.4f} ({c["MeanMs"]/b["MeanMs"]-1:+.1%}) | '
              f'alloc {b["MedianAllocatedBytes"]}->{c["MedianAllocatedBytes"]} | '
              f'n {b["SampleCount"]}/{c["SampleCount"]}')
    print(f'  median base {statistics.median(bmed):.4f} curr {statistics.median(cmed):.4f} '
          f'median-of-ratios {statistics.median(ratios)-1:+.1%}')
