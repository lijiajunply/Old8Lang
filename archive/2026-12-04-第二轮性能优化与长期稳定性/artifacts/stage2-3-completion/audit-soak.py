"""Audit the completed CSV and plot its memory/resource trajectory; run from any cwd."""
import csv
import json
from pathlib import Path
from statistics import median
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt

root = Path(__file__).resolve().parent
csv_files = list((root / 'soak').glob('*.csv'))
assert len(csv_files) == 1, 'Require one unambiguous current soak'
rows = list(csv.DictReader(csv_files[0].open(encoding='utf-8-sig')))
assert rows[-1]['Phase'] == 'Final', 'Run is not complete'
assert int(rows[-1]['ElapsedSec']) >= 1800, 'Require full 30 minutes'
assert len(rows) >= 31, 'Insufficient 60-second samples'
for a, b in zip(rows, rows[1:]):
    assert 0 <= int(b['ElapsedSec']) - int(a['ElapsedSec']) <= 62
    for field in ('VmIterations', 'IlIterations', 'MpmcBatches'):
        assert int(b[field]) >= int(a[field])
forced = [float(r['ForcedLiveMB']) for r in rows
          if r['Phase'] in ('Steady', 'Final') and r['ForcedLiveMB']]
assert len(forced) >= 6, 'Insufficient steady forced-GC samples'
mid = len(forced) // 2
first, second = median(forced[:mid]), median(forced[mid:])
allowed = max(5, first * .1)
assert second - first <= allowed, 'Live growth exceeds frozen limit'
resource_fields = ('ActiveThreads', 'ThreadPayloads', 'ActiveChannels', 'ActiveResources')
# This run is expected to release every resource at each completed batch boundary.
assert all(int(r[k]) == 0 for r in rows for k in resource_fields)
report = csv_files[0].with_suffix('.md').read_text(encoding='utf-8-sig')
assert '结论: **PASS**' in report, 'Runner did not pass'
result = {
    'csv': str(csv_files[0].relative_to(root)), 'passed': True,
    'duration_seconds': int(rows[-1]['ElapsedSec']), 'samples': len(rows),
    'steady_forced_samples': len(forced), 'first_median_live_mb': first,
    'second_median_live_mb': second, 'growth_mb': second - first,
    'allowed_growth_mb': allowed, 'final': rows[-1],
    'all_sampled_resources_zero': True,
    'note': 'CSV rounded to 0.01 MB; authoritative unrounded gate is in runner report.'
}
(root / 'soak-audit.json').write_text(json.dumps(result, indent=2) + '\n')
minutes = [int(r['ElapsedSec']) / 60 for r in rows]
fig, axes = plt.subplots(2, 1, figsize=(9, 6), sharex=True, constrained_layout=True)
for field, label in [('ManagedHeapMB', 'Natural heap'), ('WorkingSetMB', 'Working set')]:
    axes[0].plot(minutes, [float(r[field]) for r in rows], label=label, alpha=.75)
forced_rows = [r for r in rows if r['ForcedLiveMB']]
axes[0].plot([int(r['ElapsedSec']) / 60 for r in forced_rows],
             [float(r['ForcedLiveMB']) for r in forced_rows], 'o-', label='Forced-GC live')
axes[0].set(ylabel='Memory (MB)', title='Optimized version: 30-minute soak')
axes[0].legend()
axes[1].plot(minutes, [int(r['ActiveResources']) for r in rows], label='Tracked resources')
axes[1].set(xlabel='Elapsed minutes', ylabel='Resources', ylim=(-.1, 1))
for axis in axes:
    axis.axvspan(0, 2, color='gray', alpha=.12)
    axis.grid(alpha=.2)
fig.savefig(root / 'soak-curve.svg')
plt.close(fig)
print(json.dumps(result, indent=2))
