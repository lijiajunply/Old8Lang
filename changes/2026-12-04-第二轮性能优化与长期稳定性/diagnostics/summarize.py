import json
from pathlib import Path
from statistics import median

out = Path(__file__).resolve().parent.parent / 'artifacts/completion'
startup = json.loads((out / 'startup.json').read_text())
lines = ['# 阶段 5 诊断汇总', '', 'Release / .NET 10 / Apple M4；原始身份见 identity.json。', '',
         '## 启动', '', '每项 11 次独立进程，按轮次轮换顺序。计时为父进程启动至退出，OS 文件缓存可能为热。', '',
         '| 入口 | 中位数 ms |', '|---|---:|']
for name in ['minimal', 'profile', '-f', '-il', '-vm']:
    lines.append(f"| {name} | {median(r['ms'] for r in startup if r['name'] == name):.3f} |")
profiles = [r['detail'] for r in startup if r['detail']]
lines += ['', 'profile 分段包含首次 JIT/按需加载；方法进入前 JIT 不在分段内，不能把分段之和当成完整启动归因。', '',
          '| 分段 | 中位数 ms |', '|---|---:|']
for key in profiles[0]:
    lines.append(f'| {key} | {median(r[key] for r in profiles):.3f} |')
lines += ['', '## 并发', '', '3 个独立进程，每配置预热 3 次、采样 11 次；下表为轮内中位数的中位数。',
          '三端均使用容量 2048、object 消息，内容 i%1000，所有批次校验 count 与 checksum。此校验不证明逐消息唯一性。',
          'Native/ResourceManager 使用相同专用 Thread+启动门，VM 使用其既有线程池；后端差异包含调度和资源包装。',
          '原生使用 ReadAsync 阻塞，ResourceManager 使用无限等待，VM 使用既有 10ms 轮询；不是严格锁开销微基准。',
          'CPU/墙钟比来自进程累计 CPU 时间，仅用于区分忙碌和等待，不等同于锁栈采样。', '',
          '| 规模 | 后端 | 拓扑 | 1P1C ms | 2P2C ms | 4P4C ms | 8P8C ms |', '|---|---|---|---:|---:|---:|---:|']
rounds = [json.loads((out / f'channels-{i}.json').read_text()) for i in range(3)]
assert all(len(r) == 528 for r in rounds)
for weak in [False, True]:
    for backend in ['Native', 'ResourceManager', 'VM']:
        for sharded in [False, True]:
            values = []
            for workers in [1, 2, 4, 8]:
                values.append(median(median(r['ms'] for r in rows if r['backend'] == backend and r['sharded'] == sharded
                                           and r['weak'] == weak and r['workers'] == workers) for rows in rounds))
            lines.append('| ' + ' | '.join(['每工作者10k' if weak else '固定40k', backend,
                                           '分片' if sharded else '共享'] + [f'{v:.3f}' for v in values]) + ' |')
lines += ['', '决定：启动延迟装配延期，模块注册占比不足以支持 ≥10% 的端到端目标；解析/JIT 等成本需另案细分。',
          '并发引擎变更延期：共享 Channel 的竞争同时出现在 C#；分片是应用拓扑选择，不能透明替换共享队列。',
          'ResourceManager 额外包装与轮询仍有成本，但本次未取得锁栈归因及语义等价替代方案，不宣称其全由锁竞争导致。',
          '未实施运行时候选，不存在可报告的前后优化收益；三轮是拓扑诊断，不是代码优化 A/B。']
(out / 'diagnostics-summary.md').write_text('\n'.join(lines) + '\n')
print('\n'.join(lines))
