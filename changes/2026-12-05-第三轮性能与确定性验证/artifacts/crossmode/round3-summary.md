文件: ['cross_mode_round3-baseline-r1_20261205_221337.json', 'cross_mode_round3-baseline-r2_20261205_221416.json', 'cross_mode_round3-baseline-r3_20261205_221436.json']
标签: ['round3-baseline-r1', 'round3-baseline-r2', 'round3-baseline-r3']
- round3-baseline-r1: commit=b16e21ae2dd5 status='M Old8Lang.Runtime/InstanceMethods/Implementations/List/ListAddMethod.cs\n M Old8Lang.Tests/VirtualMachine/Concurrency/VMConcurrencyCyclicBarrierTests.cs\n M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs\n M "changes/2026-12-05-\\347\\254\\254\\344\\270\\211\\350\\275\\256\\346\\200\\247\\350\\203\\275\\344\\270\\216\\347\\241\\256\\345\\256\\232\\346\\200\\247\\351\\252\\214\\350\\257\\201/task.md"\n M "changes/2026-12-05-\\347\\254\\254\\344\\270\\211\\350\\275\\256\\346\\200\\247\\350\\203\\275\\344\\270\\216\\347\\241\\256\\345\\256\\232\\346\\200\\247\\351\\252\\214\\350\\257\\201/test.md"\n M changes/Todo.md\n?? "changes/2026-12-05-\\347\\254\\254\\344\\270\\211\\350\\275\\256\\346\\200\\247\\350\\203\\275\\344\\270\\216\\347\\241\\256\\345\\256\\232\\346\\200\\247\\351\\252\\214\\350\\257\\201/artifacts/"' config=Release warmup=10 measure=21 failedMetrics=0
- round3-baseline-r2: commit=b16e21ae2dd5 status='M Old8Lang.Runtime/InstanceMethods/Implementations/List/ListAddMethod.cs\n M Old8Lang.Tests/VirtualMachine/Concurrency/VMConcurrencyCyclicBarrierTests.cs\n M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs\n M "changes/2026-12-05-\\347\\254\\254\\344\\270\\211\\350\\275\\256\\346\\200\\247\\350\\203\\275\\344\\270\\216\\347\\241\\256\\345\\256\\232\\346\\200\\247\\351\\252\\214\\350\\257\\201/task.md"\n M "changes/2026-12-05-\\347\\254\\254\\344\\270\\211\\350\\275\\256\\346\\200\\247\\350\\203\\275\\344\\270\\216\\347\\241\\256\\345\\256\\232\\346\\200\\247\\351\\252\\214\\350\\257\\201/test.md"\n M changes/Todo.md\n?? "changes/2026-12-05-\\347\\254\\254\\344\\270\\211\\350\\275\\256\\346\\200\\247\\350\\203\\275\\344\\270\\216\\347\\241\\256\\345\\256\\232\\346\\200\\247\\351\\252\\214\\350\\257\\201/artifacts/"' config=Release warmup=10 measure=21 failedMetrics=0
- round3-baseline-r3: commit=b16e21ae2dd5 status='M Old8Lang.Runtime/InstanceMethods/Implementations/List/ListAddMethod.cs\n M Old8Lang.Tests/VirtualMachine/Concurrency/VMConcurrencyCyclicBarrierTests.cs\n M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs\n M "changes/2026-12-05-\\347\\254\\254\\344\\270\\211\\350\\275\\256\\346\\200\\247\\350\\203\\275\\344\\270\\216\\347\\241\\256\\345\\256\\232\\346\\200\\247\\351\\252\\214\\350\\257\\201/task.md"\n M "changes/2026-12-05-\\347\\254\\254\\344\\270\\211\\350\\275\\256\\346\\200\\247\\350\\203\\275\\344\\270\\216\\347\\241\\256\\345\\256\\232\\346\\200\\247\\351\\252\\214\\350\\257\\201/test.md"\n M changes/Todo.md\n?? "changes/2026-12-05-\\347\\254\\254\\344\\270\\211\\350\\275\\256\\346\\200\\247\\350\\203\\275\\344\\270\\216\\347\\241\\256\\345\\256\\232\\346\\200\\247\\351\\252\\214\\350\\257\\201/artifacts/"' config=Release warmup=10 measure=21 failedMetrics=0

| Scenario | Backend.Phase | r1 Median ms | r2 Median ms | r3 Median ms | median-of-medians ms | r1 Alloc B | Supported r1/r2/r3 |
|---|---|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.024 | 0.024 | 0.024 | 0.024 | 31,192 | yes/yes/yes |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.022 | 0.023 | 0.024 | 0.023 | 21,904 | yes/yes/yes |
| ArithmeticLoop_50k | IL.CompileIL | 0.176 | 0.171 | 0.170 | 0.171 | 79,616 | yes/yes/yes |
| ArithmeticLoop_50k | CSharp.HotExecute | 0.028 | 0.029 | 0.020 | 0.028 | 40 | yes/yes/yes |
| ArithmeticLoop_50k | IL.HotExecute | 0.112 | 0.112 | 0.093 | 0.112 | 2,616 | yes/yes/yes |
| ArithmeticLoop_50k | VM.HotExecute | 2.701 | 2.657 | 2.607 | 2.657 | 480 | yes/yes/yes |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.708 | 2.659 | 2.613 | 2.659 | 4,408 | yes/yes/yes |
| ArithmeticLoop_50k | Interpreter.HotExecute | 12.095 | 12.344 | 11.840 | 12.095 | 19,222,832 | yes/yes/yes |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.047 | 0.048 | 0.050 | 0.048 | 40,720 | yes/yes/yes |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.041 | 0.042 | 0.041 | 37,000 | yes/yes/yes |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.845 | 0.902 | 0.875 | 0.875 | 208,872 | yes/yes/yes |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.065 | 0.068 | 0.050 | 0.065 | 112 | yes/yes/yes |
| ClosureCall_8Captures_50k | IL.HotExecute | 2.867 | 3.063 | 2.744 | 2.867 | 8,680 | yes/yes/yes |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.991 | 9.144 | 8.992 | 8.992 | 296 | yes/yes/yes |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.934 | 9.022 | 9.081 | 9.022 | 5,368 | yes/yes/yes |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 55.039 | 56.892 | 54.052 | 55.039 | 111,624,392 | yes/yes/yes |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.008 | 0.008 | 0.008 | 0.008 | 39,000 | yes/yes/yes |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.012 | 0.013 | 0.012 | 0.012 | 43,720 | yes/yes/yes |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.130 | 0.134 | 0.132 | 0.132 | 123,528 | yes/yes/yes |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.090 | 0.089 | 0.077 | 0.089 | 88 | yes/yes/yes |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.450 | 0.451 | 0.432 | 0.450 | 2,824 | yes/yes/yes |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.307 | 12.694 | 11.831 | 12.307 | 736 | yes/yes/yes |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.784 | 12.833 | 12.347 | 12.784 | 4,912 | yes/yes/yes |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 58.902 | 60.203 | 58.873 | 58.902 | 158,027,336 | yes/yes/yes |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.007 | 0.007 | 38,944 | yes/yes/yes |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.009 | 0.011 | 0.010 | 0.010 | 39,992 | yes/yes/yes |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.129 | 0.125 | 0.127 | 0.127 | 113,240 | yes/yes/yes |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.133 | 0.110 | 0.089 | 0.110 | 880,000 | yes/yes/yes |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.662 | 1.602 | 1.586 | 1.602 | 1,442,576 | yes/yes/yes |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.686 | 2.667 | 2.645 | 2.667 | 1,440,736 | yes/yes/yes |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.875 | 2.894 | 2.774 | 2.875 | 1,444,912 | yes/yes/yes |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 38.573 | 40.113 | 39.635 | 39.635 | 62,662,752 | yes/yes/yes |
| CollectionList_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.007 | 0.007 | 38,880 | yes/yes/yes |
| CollectionList_10k | VM.CompileBytecode | 0.008 | 0.009 | 0.008 | 0.008 | 32,240 | yes/yes/yes |
| CollectionList_10k | IL.CompileIL | 0.125 | 0.123 | 0.124 | 0.124 | 117,776 | yes/yes/yes |
| CollectionList_10k | CSharp.HotExecute | 0.022 | 0.021 | 0.021 | 0.021 | 131,400 | yes/yes/yes |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.064 | 0.062 | 0.060 | 0.062 | 502,456 | yes/yes/yes |
| CollectionList_10k | IL.HotExecute | 0.284 | 0.281 | 0.283 | 0.283 | 745,032 | yes/yes/yes |
| CollectionList_10k | VM.HotExecute | 1.178 | 1.167 | 1.158 | 1.167 | 404,616 | yes/yes/yes |
| CollectionList_10k | VM.ConstructAndExecute | 1.189 | 1.206 | 1.181 | 1.189 | 408,544 | yes/yes/yes |
| CollectionList_10k | Interpreter.HotExecute | 8.769 | 7.963 | 7.792 | 7.963 | 11,005,392 | yes/yes/yes |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.007 | 0.007 | 39,120 | yes/yes/yes |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.011 | 0.010 | 0.010 | 34,880 | yes/yes/yes |
| ExceptionTryCatch_10k | IL.CompileIL | 0.123 | 0.121 | 0.123 | 0.123 | 96,840 | yes/yes/yes |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.532 | 5.608 | 5.608 | 5.608 | 480,000 | yes/yes/yes |
| ExceptionTryCatch_10k | IL.HotExecute | 5.617 | 5.632 | 5.660 | 5.632 | 1,202,720 | yes/yes/yes |
| ExceptionTryCatch_10k | VM.HotExecute | 0.755 | 0.757 | 0.758 | 0.757 | 440 | yes/yes/yes |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.764 | 0.762 | 0.765 | 0.764 | 4,368 | yes/yes/yes |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 174.069 | 174.280 | 174.033 | 174.069 | 20,962,808 | yes/yes/yes |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.042 | 0.041 | 0.042 | 0.042 | 40,232 | yes/yes/yes |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.040 | 0.039 | 0.040 | 0.040 | 38,800 | yes/yes/yes |
| FunctionCall_8Args_30k | IL.CompileIL | 0.209 | 0.250 | 0.203 | 0.209 | 120,384 | yes/yes/yes |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.044 | 0.037 | 0.027 | 0.037 | 0 | yes/yes/yes |
| FunctionCall_8Args_30k | IL.HotExecute | 0.159 | 0.154 | 0.141 | 0.154 | 2,576 | yes/yes/yes |
| FunctionCall_8Args_30k | VM.HotExecute | 6.345 | 6.236 | 6.217 | 6.236 | 992 | yes/yes/yes |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.384 | 6.359 | 6.380 | 6.380 | 4,920 | yes/yes/yes |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 47.372 | 47.423 | 46.416 | 47.372 | 84,022,768 | yes/yes/yes |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.011 | 0.011 | 0.011 | 0.011 | 45,392 | yes/yes/yes |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.010 | 0.010 | 36,464 | yes/yes/yes |
| ObjectCreateAndField_10k | IL.CompileIL | 0.178 | 0.179 | 0.177 | 0.178 | 162,472 | yes/yes/yes |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.035 | 0.039 | 0.036 | 0.036 | 240,000 | yes/yes/yes |
| ObjectCreateAndField_10k | IL.HotExecute | 0.072 | 0.076 | 0.072 | 0.072 | 242,576 | yes/yes/yes |
| ObjectCreateAndField_10k | VM.HotExecute | 3.138 | 3.259 | 3.187 | 3.187 | 1,444,544 | yes/yes/yes |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.492 | 3.546 | 3.593 | 3.546 | 1,448,960 | yes/yes/yes |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 33.843 | 34.059 | 33.738 | 33.843 | 116,263,560 | yes/yes/yes |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.009 | 0.009 | 41,632 | yes/yes/yes |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.008 | 0.007 | 0.007 | 0.007 | 28,528 | yes/yes/yes |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.176 | 0.170 | 0.183 | 0.176 | 129,984 | yes/yes/yes |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.031 | 0.021 | 0.019 | 0.021 | 24 | yes/yes/yes |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.082 | 0.073 | 0.070 | 0.073 | 2,576 | yes/yes/yes |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.627 | 3.494 | 3.431 | 3.494 | 3,880 | yes/yes/yes |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.604 | 3.377 | 3.348 | 3.377 | 8,048 | yes/yes/yes |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 34.492 | 35.088 | 33.884 | 34.492 | 111,066,240 | yes/yes/yes |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.014 | 0.013 | 0.013 | 0.013 | 59,376 | yes/yes/yes |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.016 | 0.015 | 0.015 | 0.015 | 57,840 | yes/yes/yes |
| PolymorphicDispatch_10k | IL.CompileIL | 0.220 | 0.216 | 0.216 | 0.216 | 239,120 | yes/yes/yes |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.028 | 0.030 | 0.028 | 0.028 | 48 | yes/yes/yes |
| PolymorphicDispatch_10k | IL.HotExecute | 0.074 | 0.073 | 0.073 | 0.073 | 2,624 | yes/yes/yes |
| PolymorphicDispatch_10k | VM.HotExecute | 2.608 | 2.650 | 2.632 | 2.632 | 4,256 | yes/yes/yes |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.693 | 2.746 | 2.733 | 2.733 | 8,880 | yes/yes/yes |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 25.781 | 27.569 | 26.591 | 26.591 | 73,591,200 | yes/yes/yes |
| StringConcat_2k | Frontend.ParseAST | 0.005 | 0.005 | 0.006 | 0.005 | 32,616 | yes/yes/yes |
| StringConcat_2k | VM.CompileBytecode | 0.005 | 0.005 | 0.005 | 0.005 | 22,544 | yes/yes/yes |
| StringConcat_2k | IL.CompileIL | 0.117 | 0.121 | 0.117 | 0.117 | 86,512 | yes/yes/yes |
| StringConcat_2k | CSharp.HotExecute | 0.337 | 0.333 | 0.328 | 0.333 | 8,055,968 | yes/yes/yes |
| StringConcat_2k | IL.HotExecute | 0.332 | 0.330 | 0.321 | 0.330 | 8,058,544 | yes/yes/yes |
| StringConcat_2k | VM.HotExecute | 0.535 | 0.529 | 0.518 | 0.529 | 8,056,384 | yes/yes/yes |
| StringConcat_2k | VM.ConstructAndExecute | 0.560 | 0.555 | 0.545 | 0.555 | 8,060,312 | yes/yes/yes |
| StringConcat_2k | Interpreter.HotExecute | 2.421 | 2.429 | 2.433 | 2.429 | 8,846,624 | yes/yes/yes |

全部记录 Supported、SampleCount 与 MeasureIterations 一致。
