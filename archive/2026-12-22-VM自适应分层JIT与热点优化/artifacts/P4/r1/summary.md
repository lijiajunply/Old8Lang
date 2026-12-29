环境：macOS 27.2.1 Arm64，.NET 10.0.0；1 进程 × 5 轮，预热 1 轮。单位 ms，括号内为进程间离散度。

### M1 新字节码首次

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 89.4415 (0 %) | 54.5925 (0 %) |
| PolymorphicDispatch_10k | 11.0493 (0 %) | 14.5836 (0 %) |
| Polymorphic_4Types | 8.2077 (0 %) | 11.8622 (0 %) |
| Polymorphic_8Types | 22.544 (0 %) | 72.7029 (0 %) |
| ClosureWriteBack_10k（保留） | 20.8862 (0 %) | 3.1492 (0 %) |

### M2 同 VM 稳定段

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 25.4355 (0 %) | 0.7602 (0 %) |
| PolymorphicDispatch_10k | 10.1335 (0 %) | 1.512 (0 %) |
| Polymorphic_4Types | 7.5729 (0 %) | 0.6078 (0 %) |
| Polymorphic_8Types | 19.3872 (0 %) | 19.2382 (0 %) |
| ClosureWriteBack_10k（保留） | 14.7362 (0 %) | 1.2292 (0 %) |

### M3 跨 VM Execute

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 25.2236 (0 %) | 37.7949 (0 %) |
| PolymorphicDispatch_10k | 10.0606 (0 %) | 13.1728 (0 %) |
| Polymorphic_4Types | 8.0239 (0 %) | 10.886 (0 %) |
| Polymorphic_8Types | 26.576 (0 %) | 43.0187 (0 %) |
| ClosureWriteBack_10k（保留） | 8.3871 (0 %) | 13.575 (0 %) |

### M3 构造加执行

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 25.3729 (0 %) | 43.1588 (0 %) |
| PolymorphicDispatch_10k | 10.227 (0 %) | 12.9121 (0 %) |
| Polymorphic_4Types | 7.8242 (0 %) | 11.2262 (0 %) |
| Polymorphic_8Types | 23.0151 (0 %) | 42.4692 (0 %) |
| ClosureWriteBack_10k（保留） | 8.6363 (0 %) | 9.7666 (0 %) |

### M2 每次调用分配（字节）

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 15362528 (0 %) | 536 (0 %) |
| PolymorphicDispatch_10k | 5363776 (0 %) | 240680 (0 %) |
| Polymorphic_4Types | 4916824 (0 %) | 912 (0 %) |
| Polymorphic_8Types | 18042320 (0 %) | 13433240 (0 %) |
| ClosureWriteBack_10k（保留） | 5153864 (0 %) | 1680 (0 %) |
