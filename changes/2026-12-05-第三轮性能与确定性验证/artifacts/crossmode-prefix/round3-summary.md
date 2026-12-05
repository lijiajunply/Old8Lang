文件: ['cross_mode_round3-prefix-r1_20261205_223624.json', 'cross_mode_round3-prefix-r2_20261205_223646.json', 'cross_mode_round3-prefix-r3_20261205_223709.json']
标签: ['round3-prefix-r1', 'round3-prefix-r2', 'round3-prefix-r3']
- round3-prefix-r1: commit=b16e21ae2dd5 status='(clean)' config=Release warmup=10 measure=21 failedMetrics=0
- round3-prefix-r2: commit=b16e21ae2dd5 status='(clean)' config=Release warmup=10 measure=21 failedMetrics=0
- round3-prefix-r3: commit=b16e21ae2dd5 status='(clean)' config=Release warmup=10 measure=21 failedMetrics=0

| Scenario | Backend.Phase | r1 Median ms | r2 Median ms | r3 Median ms | median-of-medians ms | r1 Alloc B | Supported r1/r2/r3 |
|---|---|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.025 | 0.025 | 0.027 | 0.025 | 31,192 | yes/yes/yes |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.023 | 0.022 | 0.024 | 0.023 | 21,904 | yes/yes/yes |
| ArithmeticLoop_50k | IL.CompileIL | 0.174 | 0.169 | 0.190 | 0.174 | 79,616 | yes/yes/yes |
| ArithmeticLoop_50k | CSharp.HotExecute | 0.021 | 0.020 | 0.039 | 0.021 | 40 | yes/yes/yes |
| ArithmeticLoop_50k | IL.HotExecute | 0.093 | 0.094 | 0.134 | 0.094 | 2,616 | yes/yes/yes |
| ArithmeticLoop_50k | VM.HotExecute | 5.135 | 2.545 | 2.807 | 2.807 | 480 | yes/yes/yes |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 5.155 | 2.555 | 2.794 | 2.794 | 4,360 | yes/yes/yes |
| ArithmeticLoop_50k | Interpreter.HotExecute | 12.248 | 11.548 | 13.087 | 12.248 | 19,222,832 | yes/yes/yes |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.045 | 0.051 | 0.050 | 0.050 | 40,720 | yes/yes/yes |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.040 | 0.041 | 0.046 | 0.041 | 37,000 | yes/yes/yes |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.820 | 0.914 | 1.010 | 0.914 | 208,872 | yes/yes/yes |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.052 | 0.053 | 0.069 | 0.053 | 112 | yes/yes/yes |
| ClosureCall_8Captures_50k | IL.HotExecute | 2.798 | 2.976 | 3.049 | 2.976 | 8,680 | yes/yes/yes |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.644 | 9.161 | 9.485 | 9.161 | 296 | yes/yes/yes |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.991 | 9.091 | 9.508 | 9.091 | 5,320 | yes/yes/yes |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 53.209 | 53.200 | 60.400 | 53.209 | 111,624,392 | yes/yes/yes |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.008 | 0.008 | 0.008 | 0.008 | 39,000 | yes/yes/yes |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.012 | 0.012 | 0.013 | 0.012 | 43,720 | yes/yes/yes |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.132 | 0.131 | 0.137 | 0.132 | 123,528 | yes/yes/yes |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.078 | 0.077 | 0.096 | 0.078 | 88 | yes/yes/yes |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.431 | 0.438 | 0.477 | 0.438 | 2,824 | yes/yes/yes |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.307 | 12.138 | 13.639 | 12.307 | 736 | yes/yes/yes |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.408 | 12.828 | 14.284 | 12.828 | 4,864 | yes/yes/yes |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 58.562 | 57.885 | 65.963 | 58.562 | 158,027,336 | yes/yes/yes |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.008 | 0.007 | 38,944 | yes/yes/yes |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.010 | 0.010 | 39,992 | yes/yes/yes |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.125 | 0.127 | 0.129 | 0.127 | 113,240 | yes/yes/yes |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.088 | 0.107 | 0.113 | 0.107 | 880,000 | yes/yes/yes |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.611 | 1.716 | 1.732 | 1.716 | 1,442,576 | yes/yes/yes |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.134 | 2.734 | 3.130 | 3.130 | 1,440,736 | yes/yes/yes |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.802 | 3.256 | 2.915 | 2.915 | 1,444,864 | yes/yes/yes |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 39.620 | 42.556 | 47.946 | 42.556 | 62,662,752 | yes/yes/yes |
| CollectionList_10k | Frontend.ParseAST | 0.018 | 0.008 | 0.008 | 0.008 | 38,880 | yes/yes/yes |
| CollectionList_10k | VM.CompileBytecode | 0.022 | 0.009 | 0.009 | 0.009 | 32,240 | yes/yes/yes |
| CollectionList_10k | IL.CompileIL | 0.139 | 0.126 | 0.133 | 0.133 | 117,776 | yes/yes/yes |
| CollectionList_10k | CSharp.HotExecute | 0.040 | 0.044 | 0.043 | 0.043 | 131,400 | yes/yes/yes |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.071 | 0.073 | 0.072 | 0.072 | 502,456 | yes/yes/yes |
| CollectionList_10k | IL.HotExecute | 0.305 | 0.317 | 0.348 | 0.317 | 745,032 | yes/yes/yes |
| CollectionList_10k | VM.HotExecute | 1.204 | 1.233 | 1.380 | 1.233 | 404,616 | yes/yes/yes |
| CollectionList_10k | VM.ConstructAndExecute | 1.226 | 1.252 | 1.370 | 1.252 | 408,496 | yes/yes/yes |
| CollectionList_10k | Interpreter.HotExecute | 9.466 | 8.989 | 9.808 | 9.466 | 11,005,392 | yes/yes/yes |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.008 | 0.007 | 0.007 | 39,120 | yes/yes/yes |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.011 | 0.011 | 0.011 | 34,880 | yes/yes/yes |
| ExceptionTryCatch_10k | IL.CompileIL | 0.125 | 0.130 | 0.141 | 0.130 | 96,840 | yes/yes/yes |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.550 | 5.833 | 5.937 | 5.833 | 480,000 | yes/yes/yes |
| ExceptionTryCatch_10k | IL.HotExecute | 5.650 | 5.896 | 6.022 | 5.896 | 1,202,720 | yes/yes/yes |
| ExceptionTryCatch_10k | VM.HotExecute | 0.780 | 0.783 | 0.820 | 0.783 | 440 | yes/yes/yes |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.790 | 0.807 | 0.844 | 0.807 | 4,320 | yes/yes/yes |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 175.202 | 192.031 | 189.115 | 189.115 | 20,962,808 | yes/yes/yes |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.042 | 0.043 | 0.048 | 0.043 | 40,192 | yes/yes/yes |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.040 | 0.040 | 0.040 | 0.040 | 38,760 | yes/yes/yes |
| FunctionCall_8Args_30k | IL.CompileIL | 0.203 | 0.220 | 0.219 | 0.219 | 120,344 | yes/yes/yes |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.027 | 0.025 | 0.045 | 0.027 | 0 | yes/yes/yes |
| FunctionCall_8Args_30k | IL.HotExecute | 0.138 | 0.138 | 0.163 | 0.138 | 2,576 | yes/yes/yes |
| FunctionCall_8Args_30k | VM.HotExecute | 6.583 | 6.235 | 7.249 | 6.583 | 992 | yes/yes/yes |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.522 | 6.282 | 7.214 | 6.522 | 4,872 | yes/yes/yes |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 45.958 | 46.219 | 50.916 | 46.219 | 84,022,768 | yes/yes/yes |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.011 | 0.012 | 0.012 | 0.012 | 45,392 | yes/yes/yes |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.011 | 0.010 | 36,464 | yes/yes/yes |
| ObjectCreateAndField_10k | IL.CompileIL | 0.225 | 0.186 | 0.237 | 0.225 | 162,472 | yes/yes/yes |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.053 | 0.054 | 0.056 | 0.054 | 240,000 | yes/yes/yes |
| ObjectCreateAndField_10k | IL.HotExecute | 0.087 | 0.089 | 0.089 | 0.089 | 242,576 | yes/yes/yes |
| ObjectCreateAndField_10k | VM.HotExecute | 3.582 | 3.394 | 3.886 | 3.582 | 1,444,544 | yes/yes/yes |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.465 | 3.794 | 3.845 | 3.794 | 1,448,912 | yes/yes/yes |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 36.063 | 38.069 | 42.185 | 38.069 | 116,263,560 | yes/yes/yes |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.009 | 0.009 | 41,632 | yes/yes/yes |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.007 | 0.019 | 0.008 | 0.008 | 28,528 | yes/yes/yes |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.177 | 0.499 | 0.186 | 0.186 | 129,984 | yes/yes/yes |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.035 | 0.034 | 0.036 | 0.035 | 24 | yes/yes/yes |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.087 | 0.087 | 0.088 | 0.087 | 2,576 | yes/yes/yes |
| ObjectFieldAndMethod_20k | VM.HotExecute | 4.317 | 3.590 | 3.860 | 3.860 | 3,880 | yes/yes/yes |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 4.179 | 3.753 | 3.705 | 3.753 | 8,000 | yes/yes/yes |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 50.929 | 39.465 | 39.928 | 39.928 | 111,066,240 | yes/yes/yes |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.013 | 0.014 | 0.015 | 0.014 | 59,376 | yes/yes/yes |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.015 | 0.016 | 0.017 | 0.016 | 57,840 | yes/yes/yes |
| PolymorphicDispatch_10k | IL.CompileIL | 0.267 | 0.262 | 0.319 | 0.267 | 239,120 | yes/yes/yes |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.048 | 0.046 | 0.052 | 0.048 | 48 | yes/yes/yes |
| PolymorphicDispatch_10k | IL.HotExecute | 0.090 | 0.090 | 0.094 | 0.090 | 2,624 | yes/yes/yes |
| PolymorphicDispatch_10k | VM.HotExecute | 2.950 | 2.834 | 3.226 | 2.950 | 4,256 | yes/yes/yes |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.760 | 2.916 | 3.081 | 2.916 | 8,832 | yes/yes/yes |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.626 | 31.109 | 32.837 | 31.109 | 73,591,200 | yes/yes/yes |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.007 | 0.007 | 0.007 | 32,616 | yes/yes/yes |
| StringConcat_2k | VM.CompileBytecode | 0.005 | 0.006 | 0.006 | 0.006 | 22,544 | yes/yes/yes |
| StringConcat_2k | IL.CompileIL | 0.117 | 0.130 | 0.140 | 0.130 | 86,512 | yes/yes/yes |
| StringConcat_2k | CSharp.HotExecute | 0.337 | 0.383 | 0.446 | 0.383 | 8,055,968 | yes/yes/yes |
| StringConcat_2k | IL.HotExecute | 0.330 | 0.366 | 0.414 | 0.366 | 8,058,544 | yes/yes/yes |
| StringConcat_2k | VM.HotExecute | 0.532 | 0.570 | 0.616 | 0.570 | 8,056,384 | yes/yes/yes |
| StringConcat_2k | VM.ConstructAndExecute | 0.562 | 0.613 | 0.649 | 0.613 | 8,060,264 | yes/yes/yes |
| StringConcat_2k | Interpreter.HotExecute | 2.456 | 2.645 | 2.848 | 2.645 | 8,846,624 | yes/yes/yes |

全部记录 Supported、SampleCount 与 MeasureIterations 一致。
