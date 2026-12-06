## 执行阶段（三轮各自中位数 → 三轮中位数；样本 21/轮，预热 10）

| Scenario | Ops | C# (ms) | IL hot (ms) | VM hot (ms) | VM construct (ms) | Interpreter (ms) | VM/IL hot | IL (B/op) | VM (B/op) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | 50,000 iters | 0.0408 | 0.1363 | 2.7894 | 2.8326 | 15.2780 | 20.47x | 0.05 | 0.01 |
| FunctionCall_8Args_30k | 30,000 calls | 0.0472 | 0.1596 | 6.7249 | 6.8207 | 44.8036 | 42.14x | 0.09 | 0.03 |
| ClosureCall_8Captures_50k | 50,000 calls | 0.0707 | 3.1590 | 9.4467 | 9.9203 | 63.6508 | 2.99x | 0.17 | 0.01 |
| ClosureCapturedDelegate_50k | 50,000 calls | 0.0938 | 0.3197 | 14.0455 | 12.9442 | 65.5045 | 43.93x | 0.06 | 0.01 |
| ClosureCreateAndCall_10k | 10,000 creates+calls | 0.1167 | 0.2752 | 2.9608 | 3.0655 | 45.8087 | 10.76x | 168.26 | 144.07 |
| ObjectFieldAndMethod_20k | 20,000 calls | 0.0359 | 0.0873 | 3.7841 | 3.8153 | 37.2290 | 43.35x | 0.13 | 0.19 |
| ObjectCreateAndField_10k | 10,000 allocs | 0.0539 | 0.0899 | 3.5449 | 3.5377 | 36.9641 | 39.43x | 24.26 | 144.45 |
| PolymorphicDispatch_10k | 10,000 calls | 0.0523 | 0.0946 | 2.9953 | 3.1795 | 31.3691 | 31.66x | 0.26 | 0.43 |
| CollectionList_10k | 10,000 elements | 0.0443 | 0.3703 | 1.2383 | 1.2492 | 9.7562 | 3.34x | 74.50 | 40.46 |
| StringConcat_2k | 2,000 concats | 0.4364 | 0.4083 | 0.6128 | 0.6305 | 2.8086 | 1.50x | 4029.27 | 4028.19 |
| ExceptionTryCatch_10k | 10,000 iters(2500 throws) | 5.7835 | 5.9849 | 0.8127 | 0.8496 | 191.2065 | 0.14x | 120.27 | 0.04 |

## 编译/构造阶段（ms，三轮中位数）

| Scenario | ParseAST | CompileIL | CompileBytecode | VM ConstructAndExecute |
|---|---:|---:|---:|---:|
| ArithmeticLoop_50k | 0.0269 | 0.1786 | 0.0240 | 2.8326 |
| FunctionCall_8Args_30k | 0.0422 | 0.2257 | 0.0415 | 6.8207 |
| ClosureCall_8Captures_50k | 0.0465 | 0.9386 | 0.0424 | 9.9203 |
| ClosureCapturedDelegate_50k | 0.0078 | 0.2006 | 0.0129 | 12.9442 |
| ClosureCreateAndCall_10k | 0.0077 | 0.2023 | 0.0138 | 3.0655 |
| ObjectFieldAndMethod_20k | 0.0125 | 0.1836 | 0.0095 | 3.8153 |
| ObjectCreateAndField_10k | 0.0117 | 0.1806 | 0.0102 | 3.5377 |
| PolymorphicDispatch_10k | 0.0140 | 0.2449 | 0.0166 | 3.1795 |
| CollectionList_10k | 0.0077 | 0.1351 | 0.0087 | 1.2492 |
| StringConcat_2k | 0.0065 | 0.1226 | 0.0060 | 0.6305 |
| ExceptionTryCatch_10k | 0.0074 | 0.2270 | 0.0112 | 0.8496 |
