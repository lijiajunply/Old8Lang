环境：macOS 27.2.1 Arm64，.NET 10.0.0；1 进程 × 5 轮，预热 1 轮。单位 ms，括号内为进程间离散度。

### M1 新字节码首次

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 102.1816 (0 %) | 53.3968 (0 %) |
| PolymorphicDispatch_10k | 19.9665 (0 %) | 11.6323 (0 %) |
| Polymorphic_4Types | 9.972 (0 %) | 54.7846 (0 %) |
| Polymorphic_8Types | 18.6839 (0 %) | 66.7875 (0 %) |
| ClosureWriteBack_10k（保留） | 8.0869 (0 %) | 2.5744 (0 %) |

### M2 同 VM 稳定段

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 48.4484 (0 %) | 0.4629 (0 %) |
| PolymorphicDispatch_10k | 16.6175 (0 %) | 5.748 (0 %) |
| Polymorphic_4Types | 7.3405 (0 %) | 1.0872 (0 %) |
| Polymorphic_8Types | 18.0995 (0 %) | 12.7262 (0 %) |
| ClosureWriteBack_10k（保留） | 7.7955 (0 %) | 1.1123 (0 %) |

### M3 跨 VM Execute

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 26.2049 (0 %) | 27.1507 (0 %) |
| PolymorphicDispatch_10k | 10.3808 (0 %) | 51.1628 (0 %) |
| Polymorphic_4Types | 7.7134 (0 %) | 25.9187 (0 %) |
| Polymorphic_8Types | 18.5467 (0 %) | 24.2399 (0 %) |
| ClosureWriteBack_10k（保留） | 7.3701 (0 %) | 2.5506 (0 %) |

### M3 构造加执行

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 25.7688 (0 %) | 27.4557 (0 %) |
| PolymorphicDispatch_10k | 10.6254 (0 %) | 89.3445 (0 %) |
| Polymorphic_4Types | 7.745 (0 %) | 43.7198 (0 %) |
| Polymorphic_8Types | 18.9292 (0 %) | 24.4153 (0 %) |
| ClosureWriteBack_10k（保留） | 7.4178 (0 %) | 2.5343 (0 %) |

### M2 每次调用分配（字节）

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 15362528 (0 %) | 536 (0 %) |
| PolymorphicDispatch_10k | 5362856 (0 %) | 3920680 (0 %) |
| Polymorphic_4Types | 4916824 (0 %) | 912 (0 %) |
| Polymorphic_8Types | 18052664 (0 %) | 13125344 (0 %) |
| ClosureWriteBack_10k（保留） | 5153864 (0 %) | 1680 (0 %) |
