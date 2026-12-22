AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f.MoveNext
0000: ldarg.0
0001: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
0006: ldc.i4.s -2
0008: ceq
000A: ldc.i4.0
000B: ceq
000D: stloc.1
000E: ldarg.0
000F: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
0014: ldc.i4.m1
0015: bne.un 002B
001A: ldstr "choose"
001F: ldc.i4.3
0020: ldc.i4.0
0021: ldstr "program.old8"
0026: call Old8Lang.Error.Enhanced.LangErrorRuntime.PushAsyncFrame
002B: ldarg.0
002C: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
0031: ldc.i4.0
0032: beq 00C8
0037: ldarg.0
0038: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
003D: ldc.i4.1
003E: beq 0156
0043: ldstr "program.old8"
0048: ldc.i4.5
0049: ldc.i4.4
004A: call Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark
004F: ldstr ""
0054: stloc.2
0055: ldarg.0
0056: ldloc.2
0057: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::result
005C: ldstr ""
0061: ldc.i4.6
0062: ldc.i4.4
0063: call Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark
0068: ldarg.0
0069: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::useFast
006E: brfalse 0101
0073: ldstr "program.old8"
0078: ldc.i4.6
0079: ldc.i4.s 17
007B: call Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark
0080: ldarg.0
0081: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::fast
0086: call Old8Program.fastTask
008B: stloc.s 4
008D: ldloc.s 4
008F: callvirt System.Threading.Tasks.Task`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].GetAwaiter
0094: stloc.s 5
0096: ldloca.s 5
0098: call System.Runtime.CompilerServices.TaskAwaiter`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].get_IsCompleted
009D: brtrue 00D7
00A2: ldarg.0
00A3: ldc.i4.0
00A4: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
00A9: ldarg.0
00AA: ldloc.s 5
00AC: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>u__0
00B1: ldarg.0
00B2: ldflda AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>t__builder
00B7: ldarg.0
00B8: ldflda AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>u__0
00BD: ldarg.0
00BE: call System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].AwaitUnsafeOnCompleted
00C3: leave 0209
00C8: ldarg.0
00C9: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>u__0
00CE: stloc.s 5
00D0: ldarg.0
00D1: ldc.i4.m1
00D2: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
00D7: ldloca.s 5
00D9: call System.Runtime.CompilerServices.TaskAwaiter`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].GetResult
00DE: ldtoken System.String
00E3: call System.Type.GetTypeFromHandle
00E8: call Old8Lang.InstanceMethods.Core.IlValueBridge.CoerceDynamic
00ED: castclass System.String
00F2: stloc.s 6
00F4: ldarg.0
00F5: ldloc.s 6
00F7: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::result
00FC: br 018A
0101: ldstr "program.old8"
0106: ldc.i4.7
0107: ldc.i4.s 11
0109: call Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark
010E: ldarg.0
010F: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::slow
0114: call Old8Program.slowTask
0119: stloc.s 7
011B: ldloc.s 7
011D: callvirt System.Threading.Tasks.Task`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].GetAwaiter
0122: stloc.s 8
0124: ldloca.s 8
0126: call System.Runtime.CompilerServices.TaskAwaiter`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].get_IsCompleted
012B: brtrue 0165
0130: ldarg.0
0131: ldc.i4.1
0132: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
0137: ldarg.0
0138: ldloc.s 8
013A: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>u__1
013F: ldarg.0
0140: ldflda AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>t__builder
0145: ldarg.0
0146: ldflda AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>u__1
014B: ldarg.0
014C: call System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].AwaitUnsafeOnCompleted
0151: leave 0209
0156: ldarg.0
0157: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>u__1
015C: stloc.s 8
015E: ldarg.0
015F: ldc.i4.m1
0160: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
0165: ldloca.s 8
0167: call System.Runtime.CompilerServices.TaskAwaiter`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].GetResult
016C: ldtoken System.String
0171: call System.Type.GetTypeFromHandle
0176: call Old8Lang.InstanceMethods.Core.IlValueBridge.CoerceDynamic
017B: castclass System.String
0180: stloc.s 9
0182: ldarg.0
0183: ldloc.s 9
0185: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::result
018A: ldstr ""
018F: ldc.i4.8
0190: ldc.i4.4
0191: call Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark
0196: ldarg.0
0197: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::result
019C: stloc.s 10
019E: ldarg.0
019F: ldloc.s 10
01A1: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>r__returnValue
01A6: leave 01F0
01AB: ldarg.0
01AC: ldsfld VoidLangValue::Instance
01B1: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>r__returnValue
01B6: leave 01F0
01BB: leave 01CC
01C0: ldloc.1
01C1: brfalse 01CB
01C6: call Old8Lang.Error.Enhanced.LangErrorRuntime.PopAsyncFrame
01CB: endfinally
01CC: leave 01F0
01D1: stloc.0
01D2: ldarg.0
01D3: ldc.i4.s -2
01D5: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
01DA: ldarg.0
01DB: ldflda AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>t__builder
01E0: ldloc.0
01E1: call System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].SetException
01E6: leave 0209
01EB: leave 01F0
01F0: ldarg.0
01F1: ldflda AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>t__builder
01F6: ldarg.0
01F7: ldfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>r__returnValue
01FC: call System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].SetResult
0201: ldarg.0
0202: ldc.i4.s -2
0204: stfld AsyncStateMachine_choose_025540eb8ce04c488769a28def42a46f::<>1__state
0209: ret
