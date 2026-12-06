```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-LGHQEI : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=8  WarmupCount=3  

```
| Method                                   | Mean       | Error       | StdDev     | Gen0       | Gen1      | Gen2      | Allocated |
|----------------------------------------- |-----------:|------------:|-----------:|-----------:|----------:|----------:|----------:|
| VMXC_Latency_SpawnJoin_ColdStart         |  32.858 ms |   1.9858 ms |  0.8817 ms |  1615.3846 |  307.6923 |  153.8462 |    5.3 MB |
| VMXC_Throughput_SpawnJoin_HotLoop        | 403.419 ms | 188.1977 ms | 83.5610 ms | 16000.0000 | 3000.0000 | 1000.0000 |  53.52 MB |
| VMXC_Latency_Task_NewTask_Await          |   1.055 ms |   0.2004 ms |  0.1048 ms |   298.8281 |    5.8594 |         - |   2.38 MB |
| VMXC_Throughput_Async_FanOutFanIn        |   1.398 ms |   0.0774 ms |  0.0405 ms |   609.3750 |  279.2969 |   33.2031 |    4.8 MB |
| VMXC_Allocation_Channel_SPSC_NoTimeout   |  36.879 ms |   5.8347 ms |  2.5906 ms |  2500.0000 |  312.5000 |         - |  19.96 MB |
| VMXC_Throughput_Channel_MPMC_WithTimeout |  61.342 ms |   5.0605 ms |  2.6467 ms |  2333.3333 |  666.6667 |         - |  18.82 MB |
