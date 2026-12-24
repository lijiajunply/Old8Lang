环境：macOS 27.2.1 Arm64，.NET 10.0.0；1 进程 × 5 轮，预热 1 轮。单位 ms，括号内为进程间离散度。

### M1 新字节码首次

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 64.564 (0 %) | 55.4916 (0 %) |
| PolymorphicDispatch_10k | 10.5805 (0 %) | 15.3069 (0 %) |
| Polymorphic_4Types | 7.7606 (0 %) | 10.5624 (0 %) |
| Polymorphic_8Types | 18.8339 (0 %) | 30.5915 (0 %) |
| ClosureWriteBack_10k（保留） | 8.1383 (0 %) | 2.653 (0 %) |

### M2 同 VM 稳定段

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 25.2178 (0 %) | 0.6648 (0 %) |
| PolymorphicDispatch_10k | 9.8717 (0 %) | 1.5042 (0 %) |
| Polymorphic_4Types | 7.6803 (0 %) | 0.5755 (0 %) |
| Polymorphic_8Types | 18.5562 (0 %) | 10.7962 (0 %) |
| ClosureWriteBack_10k（保留） | 8.1355 (0 %) | 1.1333 (0 %) |

### M3 跨 VM Execute

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 25.9165 (0 %) | 37.6604 (0 %) |
| PolymorphicDispatch_10k | 10.108 (0 %) | 11.5392 (0 %) |
| Polymorphic_4Types | 7.6838 (0 %) | 10.6291 (0 %) |
| Polymorphic_8Types | 18.4242 (0 %) | 24.4102 (0 %) |
| ClosureWriteBack_10k（保留） | 7.5483 (0 %) | 2.465 (0 %) |

### M3 构造加执行

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 25.9895 (0 %) | 37.9249 (0 %) |
| PolymorphicDispatch_10k | 10.0856 (0 %) | 11.5157 (0 %) |
| Polymorphic_4Types | 7.7996 (0 %) | 10.476 (0 %) |
| Polymorphic_8Types | 18.3201 (0 %) | 23.2708 (0 %) |
| ClosureWriteBack_10k（保留） | 7.7752 (0 %) | 2.4944 (0 %) |

### M2 每次调用分配（字节）

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 15362528 (0 %) | 536 (0 %) |
| PolymorphicDispatch_10k | 5362856 (0 %) | 240680 (0 %) |
| Polymorphic_4Types | 4916824 (0 %) | 912 (0 %) |
| Polymorphic_8Types | 16083920 (0 %) | 11166944 (0 %) |
| ClosureWriteBack_10k（保留） | 5153864 (0 %) | 1680 (0 %) |
