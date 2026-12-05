AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a.MoveNext
0000: ldarg.0
0001: ldfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>1__state
0006: ldc.i4.0
0007: beq 007E
000C: ldarg.0
000D: ldfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>1__state
0012: ldc.i4.1
0013: beq 00F1
0018: ldstr ""
001D: ldc.i4.4
001E: ldc.i4.4
001F: call Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark
0024: ldarg.0
0025: ldfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::useFast
002A: brfalse 00A0
002F: ldstr ""
0034: ldc.i4.4
0035: ldc.i4.s 17
0037: call Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark
003C: ldarg.0
003D: ldfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::fast
0042: call Old8Program.fastTask
0047: callvirt System.Threading.Tasks.Task`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].GetAwaiter
004C: stloc.2
004D: ldloca.s 2
004F: call System.Runtime.CompilerServices.TaskAwaiter`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].get_IsCompleted
0054: brtrue 008C
0059: ldarg.0
005A: ldc.i4.0
005B: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>1__state
0060: ldarg.0
0061: ldloc.2
0062: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>u__0
0067: ldarg.0
0068: ldflda AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>t__builder
006D: ldarg.0
006E: ldflda AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>u__0
0073: ldarg.0
0074: call System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].AwaitUnsafeOnCompleted
0079: leave 017B
007E: ldarg.0
007F: ldfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>u__0
0084: stloc.2
0085: ldarg.0
0086: ldc.i4.m1
0087: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>1__state
008C: ldloca.s 2
008E: call System.Runtime.CompilerServices.TaskAwaiter`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].GetResult
0093: stloc.3
0094: ldarg.0
0095: ldloc.3
0096: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::result
009B: br 0111
00A0: ldstr ""
00A5: ldc.i4.5
00A6: ldc.i4.s 11
00A8: call Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark
00AD: ldarg.0
00AE: ldfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::slow
00B3: call Old8Program.slowTask
00B8: callvirt System.Threading.Tasks.Task`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].GetAwaiter
00BD: stloc.s 4
00BF: ldloca.s 4
00C1: call System.Runtime.CompilerServices.TaskAwaiter`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].get_IsCompleted
00C6: brtrue 0100
00CB: ldarg.0
00CC: ldc.i4.1
00CD: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>1__state
00D2: ldarg.0
00D3: ldloc.s 4
00D5: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>u__1
00DA: ldarg.0
00DB: ldflda AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>t__builder
00E0: ldarg.0
00E1: ldflda AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>u__1
00E6: ldarg.0
00E7: call System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].AwaitUnsafeOnCompleted
00EC: leave 017B
00F1: ldarg.0
00F2: ldfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>u__1
00F7: stloc.s 4
00F9: ldarg.0
00FA: ldc.i4.m1
00FB: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>1__state
0100: ldloca.s 4
0102: call System.Runtime.CompilerServices.TaskAwaiter`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].GetResult
0107: stloc.s 5
0109: ldarg.0
010A: ldloc.s 5
010C: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::result
0111: ldstr ""
0116: ldc.i4.6
0117: ldc.i4.4
0118: call Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark
011D: ldarg.0
011E: ldfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::result
0123: stloc.s 6
0125: ldarg.0
0126: ldloc.s 6
0128: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>r__returnValue
012D: leave 0162
0132: ldarg.0
0133: ldnull
0134: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>r__returnValue
0139: leave 0162
013E: leave 0162
0143: stloc.0
0144: ldarg.0
0145: ldc.i4.s -2
0147: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>1__state
014C: ldarg.0
014D: ldflda AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>t__builder
0152: ldloc.0
0153: call System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].SetException
0158: leave 017B
015D: leave 0162
0162: ldarg.0
0163: ldflda AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>t__builder
0168: ldarg.0
0169: ldfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>r__returnValue
016E: call System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1[[System.Object, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]].SetResult
0173: ldarg.0
0174: ldc.i4.s -2
0176: stfld AsyncStateMachine_choose_ce3f3ac1c36e4adba128657fc9ab191a::<>1__state
017B: ret
