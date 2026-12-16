import sys
from pathlib import Path

if len(sys.argv) != 2:
    raise SystemExit('usage: generate_workloads.py <output-directory>')
out = Path(sys.argv[1])
out.mkdir(parents=True, exist_ok=True)

# many functions
n = 200
lines = ['// generated workload: many functions', 'total:int <- 0']
for i in range(n):
    lines += [
        f'func f{i}(a:int, b:int) -> int {{',
        f'    r <- a + b + {i}',
        '    if r > 100 {',
        '        return r * 2',
        '    } else {',
        '        return r',
        '    }',
        '}',
    ]
for i in range(n):
    lines.append(f'total <- total + f{i}({i % 7 + 1}, {i % 5 + 1})')
lines.append('PrintLine(total)')
(out / 'many_funcs_200.old8').write_text('\n'.join(lines) + '\n')

# closures
n = 150
lines = ['// generated workload: closures', 'total:int <- 0']
for i in range(n):
    lines += [
        f'func make{i}(offset:int) -> object {{',
        f'    return (x:int) -> {{ return x + offset + {i} }}',
        '}',
    ]
for i in range(n):
    lines.append(f'closure{i} <- make{i}({i % 11})')
    lines.append(f'total <- total + closure{i}({i % 13})')
lines.append('PrintLine(total)')
(out / 'closures_150.old8').write_text('\n'.join(lines) + '\n')

# inheritance: base/derived pairs
n = 80
lines = ['// generated workload: inheritance', 'total:int <- 0']
for i in range(n):
    lines += [
        f'class Base{i} {{',
        f'    func value() -> int {{ return {i} }}',
        '}',
        f'class Derived{i} extends Base{i} {{',
        f'    func extra() -> int {{ return {i + 1} }}',
        '}',
    ]
for i in range(n):
    lines.append(f'd{i} <- Derived{i}()')
    lines.append(f'total <- total + d{i}.value() + d{i}.extra()')
lines.append('PrintLine(total)')
(out / 'inheritance_160.old8').write_text('\n'.join(lines) + '\n')

# cross-file import module + main
mod = ['// generated workload: import module']
for i in range(100):
    mod += [
        f'func modFunc{i}(a:int, b:int) -> int {{',
        f'    return a + b + {i}',
        '}',
    ]
mod += ['modVar0 <- 42']
(out / 'import_module.old8').write_text('\n'.join(mod) + '\n')
main = ['// generated workload: cross-file import', 'total:int <- 0',
        'import { ' + ', '.join(f'modFunc{i}' for i in range(30)) + ', modVar0 } from "./import_module.old8"']
for i in range(30):
    main.append(f'total <- total + modFunc{i}({i % 7 + 1}, {i % 5 + 1})')
main.append('PrintLine(total + modVar0)')
(out / 'import_main.old8').write_text('\n'.join(main) + '\n')
