#!/usr/bin/env python3
import csv, glob, json, os, statistics, re

ROOT = "/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-14-Parser十倍提速评估/artifacts/final-5a"
MANIFEST = "/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/tests/TestFiles/Performance/Parser/manifest.json"
RUNS = ["run1", "run2", "run3"]
VERSIONS = ["baseline", "candidate"]

with open(MANIFEST, encoding="utf-8") as f:
    files = json.load(f)["files"]
HOT_ORDER = [e["name"] for e in files if e["category"] != "large-valid"]
LARGE_ORDER = [e["name"] for e in files if e["category"] == "large-valid"]

def parse_time(s):
    m = re.match(r"^([0-9.,]+)\s*(ns|μs|us|ms|s)$", s.strip())
    if not m:
        raise ValueError(s)
    v = float(m.group(1).replace(",", ""))
    unit = m.group(2)
    return {"ns": v / 1000, "μs": v, "us": v, "ms": v * 1000, "s": v * 1_000_000}[unit]

def parse_size(s):
    m = re.match(r"^([0-9.,]+)\s*(B|KB|MB|GB)$", s.strip())
    if not m:
        raise ValueError(s)
    v = float(m.group(1).replace(",", ""))
    unit = m.group(2)
    return {"B": v, "KB": v * 1024, "MB": v * 1024 ** 2, "GB": v * 1024 ** 3}[unit]

def ordered_rows(path):
    with open(path, newline="", encoding="utf-8") as f:
        return list(csv.DictReader(f))

def load():
    data = {}
    for run in RUNS:
        for ver in VERSIONS:
            for path in glob.glob(os.path.join(ROOT, run, ver, "*-report.csv")):
                name = os.path.basename(path)
                rows = ordered_rows(path)
                if "CorpusBatch" in name:
                    for row in rows:
                        metric = row["Method"].strip("'")
                        data.setdefault(("CorpusBatch", metric), {}).setdefault(ver, {})[run] = (
                            parse_time(row["Mean"]), parse_size(row["Allocated"]))
                elif "Hotspot" in name:
                    assert len(rows) == len(HOT_ORDER), (path, len(rows))
                    for metric, row in zip(HOT_ORDER, rows):
                        shown = row["FileName"].strip("'")
                        if "(...)" not in shown:
                            assert shown == metric, (shown, metric)
                        data.setdefault(("Hotspot", metric), {}).setdefault(ver, {})[run] = (
                            parse_time(row["Mean"]), parse_size(row["Allocated"]))
                elif "LargeValid" in name:
                    assert len(rows) == len(LARGE_ORDER), (path, len(rows))
                    for metric, row in zip(LARGE_ORDER, rows):
                        shown = row["FileName"].strip("'")
                        if "(...)" not in shown:
                            assert shown == metric, (shown, metric)
                        data.setdefault(("LargeValid", metric), {}).setdefault(ver, {})[run] = (
                            parse_time(row["Mean"]), parse_size(row["Allocated"]))
    return data

def fmt_us(v):
    return f"{v:,.1f}"

def fmt_alloc(b):
    return f"{b / 1024 ** 2:.2f} MB"

def stats_for(data, key, ver):
    vals = [data[key][ver][r][0] for r in RUNS]
    allocs = [data[key][ver][r][1] for r in RUNS]
    return {
        "values": vals, "median": statistics.median(vals),
        "min": min(vals), "max": max(vals), "alloc_median": statistics.median(allocs),
        "alloc_values": allocs,
    }

def main():
    data = load()
    out = {}
    print("== CorpusBatch ==")
    for metric in ["Tokenize 108 文件", "预分词解析 108 文件", "全流程 108 文件"]:
        row = {}
        for ver in VERSIONS:
            row[ver] = stats_for(data, ("CorpusBatch", metric), ver)
        row["ratio_median"] = row["baseline"]["median"] / row["candidate"]["median"]
        row["per_run_ratio"] = [
            data[("CorpusBatch", metric)]["baseline"][r][0] /
            data[("CorpusBatch", metric)]["candidate"][r][0] for r in RUNS]
        out[metric] = row
        b, c = row["baseline"], row["candidate"]
        print(f"{metric}: base {fmt_us(b['median'])} ({fmt_us(b['min'])}-{fmt_us(b['max'])}) "
              f"vals={[round(x,1) for x in b['values']]}; cand {fmt_us(c['median'])} "
              f"({fmt_us(c['min'])}-{fmt_us(c['max'])}) vals={[round(x,1) for x in c['values']]}; "
              f"ratio {row['ratio_median']:.2f}x per-run {['%.2f' % x for x in row['per_run_ratio']]}; "
              f"alloc {fmt_alloc(b['alloc_median'])}->{fmt_alloc(c['alloc_median'])}")

    for group, order in [("Hotspot", HOT_ORDER), ("LargeValid", LARGE_ORDER)]:
        print(f"== {group} ({len(order)} cases) ==")
        per_file = {}
        for metric in order:
            row = {ver: stats_for(data, (group, metric), ver) for ver in VERSIONS}
            row["ratio_median"] = row["baseline"]["median"] / row["candidate"]["median"]
            row["per_run_ratio"] = [
                data[(group, metric)]["baseline"][r][0] / data[(group, metric)]["candidate"][r][0]
                for r in RUNS]
            per_file[metric] = row
        totals = {ver: [sum(data[(group, m)][ver][r][0] for m in order) for r in RUNS]
                  for ver in VERSIONS}
        ratio_sum = statistics.median(totals["baseline"]) / statistics.median(totals["candidate"])
        out[group] = {"files": per_file, "totals": totals, "ratio_sum": ratio_sum}
        ratios = sorted(v["ratio_median"] for v in per_file.values())
        print(f"sum base {fmt_us(statistics.median(totals['baseline']))} -> cand "
              f"{fmt_us(statistics.median(totals['candidate']))} = {ratio_sum:.2f}x; "
              f"per-file ratio median {statistics.median(ratios):.2f}x range {ratios[0]:.2f}-{ratios[-1]:.2f}x")
        for metric in order:
            v = per_file[metric]
            b, c = v["baseline"], v["candidate"]
            print(f"  {metric}: {fmt_us(b['median'])} -> {fmt_us(c['median'])} "
                  f"({v['ratio_median']:.2f}x) per-run {['%.2f' % x for x in v['per_run_ratio']]} "
                  f"alloc {fmt_alloc(b['alloc_median'])}->{fmt_alloc(c['alloc_median'])}")

    with open(os.path.join(ROOT, "summary.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=2)

if __name__ == "__main__":
    main()
