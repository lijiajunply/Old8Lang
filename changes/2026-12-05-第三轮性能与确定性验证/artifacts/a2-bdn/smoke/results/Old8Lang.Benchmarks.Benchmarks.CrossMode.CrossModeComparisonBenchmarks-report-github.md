```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-YFEFPZ : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Dry        : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a


```
| Method                 | Job        | IterationCount | LaunchCount | RunStrategy | UnrollFactor | WarmupCount | ScenarioName         | Mean          | Error        | StdDev     | Ratio    | RatioSD | Gen0       | Gen1     | Allocated    | Alloc Ratio |
|----------------------- |----------- |--------------- |------------ |------------ |------------- |------------ |--------------------- |--------------:|-------------:|-----------:|---------:|--------:|-----------:|---------:|-------------:|------------:|
| CSharp_Native          | Job-YFEFPZ | 10             | Default     | Default     | 16           | 3           | Objec(...)d_10k [24] |      23.28 μs |     0.687 μs |   0.409 μs |     1.00 |    0.02 |    28.6865 |        - |    234.38 KB |        1.00 |
| CSharp_Dynamic         | Job-YFEFPZ | 10             | Default     | Default     | 16           | 3           | Objec(...)d_10k [24] |      22.97 μs |     0.648 μs |   0.339 μs |     0.99 |    0.02 |    28.6865 |        - |    234.38 KB |        1.00 |
| Il_HotExecute          | Job-YFEFPZ | 10             | Default     | Default     | 16           | 3           | Objec(...)d_10k [24] |      72.31 μs |     1.131 μs |   0.592 μs |     3.11 |    0.06 |    28.8086 |        - |    235.91 KB |        1.01 |
| Vm_HotExecute          | Job-YFEFPZ | 10             | Default     | Default     | 16           | 3           | Objec(...)d_10k [24] |   3,558.32 μs |    86.215 μs |  45.092 μs |   152.86 |    3.14 |   171.8750 |        - |   1407.02 KB |        6.00 |
| Vm_ConstructAndExecute | Job-YFEFPZ | 10             | Default     | Default     | 16           | 3           | Objec(...)d_10k [24] |   3,513.45 μs |   229.421 μs | 119.992 μs |   150.93 |    5.47 |   171.8750 |        - |   1415.19 KB |        6.04 |
| Interpreter_HotExecute | Job-YFEFPZ | 10             | Default     | Default     | 16           | 3           | Objec(...)d_10k [24] |  32,830.44 μs | 1,259.556 μs | 833.118 μs | 1,410.34 |   41.47 | 13800.0000 | 266.6667 | 112757.38 KB |      481.10 |
|                        |            |                |             |             |              |             |                      |               |              |            |          |         |            |          |              |             |
| CSharp_Native          | Dry        | 1              | 1           | ColdStart   | 1            | 1           | Objec(...)d_10k [24] |     181.12 μs |           NA |   0.000 μs |     1.00 |    0.00 |          - |        - |    234.38 KB |        1.00 |
| CSharp_Dynamic         | Dry        | 1              | 1           | ColdStart   | 1            | 1           | Objec(...)d_10k [24] |     392.46 μs |           NA |   0.000 μs |     2.17 |    0.00 |          - |        - |    234.38 KB |        1.00 |
| Il_HotExecute          | Dry        | 1              | 1           | ColdStart   | 1            | 1           | Objec(...)d_10k [24] |     354.96 μs |           NA |   0.000 μs |     1.96 |    0.00 |          - |        - |    236.89 KB |        1.01 |
| Vm_HotExecute          | Dry        | 1              | 1           | ColdStart   | 1            | 1           | Objec(...)d_10k [24] |  10,534.33 μs |           NA |   0.000 μs |    58.16 |    0.00 |          - |        - |   1406.27 KB |        6.00 |
| Vm_ConstructAndExecute | Dry        | 1              | 1           | ColdStart   | 1            | 1           | Objec(...)d_10k [24] |  17,949.46 μs |           NA |   0.000 μs |    99.10 |    0.00 |          - |        - |   1415.31 KB |        6.04 |
| Interpreter_HotExecute | Dry        | 1              | 1           | ColdStart   | 1            | 1           | Objec(...)d_10k [24] | 179,339.29 μs |           NA |   0.000 μs |   990.14 |    0.00 | 14000.0000 |        - | 116117.26 KB |      495.43 |
