```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-YFEFPZ : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=10  WarmupCount=3  

```
| Method        | ScenarioName         | Mean     | Error     | StdDev    | Gen0     | Allocated |
|-------------- |--------------------- |---------:|----------:|----------:|---------:|----------:|
| **Vm_HotExecute** | **Closu(...)l_10k [24]** | **2.484 ms** | **0.0637 ms** | **0.0421 ms** | **171.8750** | **1440792 B** |
| **Vm_HotExecute** | **Funct(...)s_30k [22]** | **6.215 ms** | **0.1235 ms** | **0.0646 ms** |        **-** |     **792 B** |
| **Vm_HotExecute** | **Objec(...)d_10k [24]** | **2.945 ms** | **0.0594 ms** | **0.0393 ms** | **171.8750** | **1440792 B** |
