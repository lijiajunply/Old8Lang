using System.Diagnostics;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Xunit;
using Xunit.Abstractions;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.AdvancedSemantics;

/// <summary>
/// 第四阶段 E5：不可变集合快照、更新返回新容器、桥接隔离与三端行为一致性。
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public class ImmutableCollectionsCrossModeTests
{
    private readonly ITestOutputHelper _output;

    public ImmutableCollectionsCrossModeTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        }
        finally
        {
            TestOutput.SetOut(original);
        }
    }

    private static string NormalizeIl(string output)
    {
        var lines = output.Split('\n');
        return string.Join('\n', lines
            .Where(line => !line.StartsWith("[编译信息]") && !line.StartsWith("[DEBUG]"))
            .TakeWhile(line => !line.StartsWith("------------------")))
            .Trim();
    }

    private static string NormalizeVm(string output) =>
        string.Join('\n', output.Split('\n').TakeWhile(line => !line.StartsWith("------------------"))).Trim();

    private static void AssertAllModes(string expected, string code)
    {
        var interpreter = Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(code).Run(interp.Manager);
        });
        Assert.Equal(expected, interpreter);

        var il = Capture(() =>
        {
            var interp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interp.Build(code), "stage4_immutable", interp)();
        });
        Assert.Equal(expected, NormalizeIl(il));

        var vm = Capture(() =>
        {
            var interp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(interp.Build(code));
            new VM(bytecode).Execute();
        });
        Assert.Equal(expected, NormalizeVm(vm));
    }

    private const string SnapshotMatrixCode = """
        base <- {1, 2, 3}
        frozen <- base.ToImmutableList()
        base.Add(4)
        base[0] <- 9
        PrintLine("base:" + base.ToStr() + "|frozen:" + frozen.ToStr() + "|count:" + frozen.Count.ToString() + "|idx:" + frozen[1].ToStr())
        added <- frozen.Add(9)
        updated <- frozen.SetItem(1, 20)
        removed <- frozen.Remove(2)
        PrintLine("frozen:" + frozen.ToStr() + "|added:" + added.ToStr() + "|updated:" + updated.ToStr() + "|removed:" + removed.ToStr())
        sum <- 0
        for v in frozen { sum <- sum + v }
        PrintLine("sum:" + sum.ToString())
        copy <- frozen.ToList()
        copy.Add(7)
        copy[0] <- 8
        PrintLine("copy:" + copy.ToStr() + "|frozen:" + frozen.ToStr())
        try { frozen[0] <- 99; PrintLine("write:ok") } catch (e) { PrintLine("write:" + typeof(e).Name) }
        try { frozen.Clear(); PrintLine("clear:ok") } catch (e) { PrintLine("clear:" + typeof(e).Name) }
        try { frozen.Insert(0, 9); PrintLine("insert:ok") } catch (e) { PrintLine("insert:" + typeof(e).Name) }
        try { frozen.Pop(); PrintLine("pop:ok") } catch (e) { PrintLine("pop:" + typeof(e).Name) }
        try { frozen.RemoveAt(0); PrintLine("removeat:ok") } catch (e) { PrintLine("removeat:" + typeof(e).Name) }
        PrintLine("after-mutators:" + frozen.ToStr())
        d0 <- {"a": 1, "b": 2}
        fd <- d0.ToImmutableDictionary()
        d0["a"] <- 10
        d0.Add("c", 3)
        PrintLine("dictbase:" + d0.ToStr() + "|frozen:" + fd.ToStr() + "|count:" + fd.Count.ToString() + "|get:" + fd["a"].ToStr())
        dadd <- fd.Add("c", 3)
        dset <- fd.SetItem("b", 5)
        dsetNew <- fd.SetItem("z", 9)
        drem <- fd.Remove("a")
        PrintLine("fd:" + fd.ToStr() + "|add:" + dadd.ToStr() + "|set:" + dset.ToStr() + "|setnew:" + dsetNew.ToStr() + "|rem:" + drem.ToStr())
        dcopy <- fd.ToDict()
        dcopy["z"] <- 8
        dclone <- fd.Clone()
        dclone.Add("q", 4)
        PrintLine("dcopy:" + dcopy.ToStr() + "|dclone:" + dclone.ToStr() + "|fd:" + fd.ToStr())
        try { fd["a"] <- 99; PrintLine("dwrite:ok") } catch (e) { PrintLine("dwrite:" + typeof(e).Name) }
        try { fd.Add("a", 9); PrintLine("dup:ok") } catch (e) { PrintLine("dup:" + typeof(e).Name) }
        try { fd.Clear(); PrintLine("dclear:ok") } catch (e) { PrintLine("dclear:" + typeof(e).Name) }
        try { fd.Update("a", 0); PrintLine("dupdate:ok") } catch (e) { PrintLine("dupdate:" + typeof(e).Name) }
        try { frozen.SetItem(99, 1); PrintLine("oob:ok") } catch (e) { PrintLine("oob:" + typeof(e).Name) }
        PrintLine("after-dmutators:" + fd.ToStr())
        class Item {
            v <- 0
            func init(v) { this.v <- v }
        }
        i <- Item(1)
        orig <- {i}
        fi <- orig.ToImmutableList()
        i.v <- 9
        orig[0] <- Item(5)
        PrintLine("shallow:" + fi[0].v.ToStr() + "|orig:" + orig[0].v.ToStr())
        func addDyn(x) {
            return x.Add(99)
        }
        func setDyn(x) {
            x[0] <- 42
        }
        func dictAddDyn(d) {
            return d.Add("z", 9)
        }
        func dictSetDyn(d) {
            d["a"] <- 42
        }
        func iterateSum(x) {
            s <- 0
            for v in x {
                s <- s + v
            }
            return s
        }
        f <- {1, 2}.ToImmutableList()
        r <- addDyn(f)
        PrintLine("dyn-add:" + f.ToStr() + "|" + r.ToStr())
        try { setDyn(f); PrintLine("set-ok") } catch (e) { PrintLine("set-err:" + e.Type) }
        PrintLine("dyn-after-set:" + f.ToStr())
        PrintLine("dyn-sum:" + iterateSum(f).ToStr())
        dd <- {"a": 1, "b": 2}.ToImmutableDictionary()
        dr <- dictAddDyn(dd)
        PrintLine("dyn-dadd:" + dd.ToStr() + "|" + dr.ToStr())
        try { dictSetDyn(dd); PrintLine("dset-ok") } catch (e) { PrintLine("dset-err:" + e.Type) }
        PrintLine("dyn-after-dset:" + dd.ToStr())
        """;

    [Fact]
    public void FrozenSnapshotUpdateAndMutatorMatrix_AllModes()
    {
        const string expected = """
            base:[9, 2, 3, 4]|frozen:[1, 2, 3]|count:3|idx:2
            frozen:[1, 2, 3]|added:[1, 2, 3, 9]|updated:[1, 20, 3]|removed:[1, 3]
            sum:6
            copy:[8, 2, 3, 7]|frozen:[1, 2, 3]
            write:InvalidOperationError
            clear:InvalidOperationError
            insert:InvalidOperationError
            pop:InvalidOperationError
            removeat:InvalidOperationError
            after-mutators:[1, 2, 3]
            dictbase:{"a": 10, "b": 2, "c": 3}|frozen:{"a": 1, "b": 2}|count:2|get:1
            fd:{"a": 1, "b": 2}|add:{"a": 1, "b": 2, "c": 3}|set:{"a": 1, "b": 5}|setnew:{"a": 1, "b": 2, "z": 9}|rem:{"b": 2}
            dcopy:{"a": 1, "b": 2, "z": 8}|dclone:{"a": 1, "b": 2, "q": 4}|fd:{"a": 1, "b": 2}
            dwrite:InvalidOperationError
            dup:InvalidOperationError
            dclear:InvalidOperationError
            dupdate:InvalidOperationError
            oob:IndexError
            after-dmutators:{"a": 1, "b": 2}
            shallow:9|orig:5
            dyn-add:[1, 2]|[1, 2, 99]
            set-err:InvalidOperationError
            dyn-after-set:[1, 2]
            dyn-sum:3
            dyn-dadd:{"a": 1, "b": 2}|{"a": 1, "b": 2, "z": 9}
            dset-err:InvalidOperationError
            dyn-after-dset:{"a": 1, "b": 2}
            """;
        AssertAllModes(expected, SnapshotMatrixCode);
    }

    [Fact]
    public void HostBridgeUnwrapAndInvokeIsolateFrozenSnapshots()
    {
        var frozenList = new ListLangValue(new List<LangValueType>
        {
            new IntLangValue(1),
            new IntLangValue(2)
        }).ToImmutable();
        Assert.True(frozenList.IsImmutable);

        var nativeList = Assert.IsType<List<object?>>(IlValueBridge.Unwrap(frozenList));
        Assert.Equal([1, 2], nativeList);
        nativeList.Add(99);
        nativeList[0] = 42;
        Assert.Equal(2, frozenList.Count);
        Assert.Equal(1, Assert.IsType<IntLangValue>(frozenList.Values[0]).Value);
        Assert.Equal(2, Assert.IsType<IntLangValue>(frozenList.Values[1]).Value);

        var mutableList = frozenList.ToMutableCopy();
        Assert.False(mutableList.IsImmutable);
        mutableList.Values.Add(new IntLangValue(3));
        Assert.Equal(3, mutableList.Count);
        Assert.Equal(2, frozenList.Count);

        var bridgedAdd = IlNativeCollectionBridge.Invoke(
            frozenList, "Add", [new IntLangValue(3)], methodType: null);
        var nextList = Assert.IsType<ListLangValue>(bridgedAdd);
        Assert.True(nextList.IsImmutable);
        Assert.Equal(3, nextList.Count);
        Assert.Equal(2, frozenList.Count);

        var dict = new DictionaryLangValue();
        dict.Set(new StringLangValue("a"), new IntLangValue(1));
        var frozenDict = dict.ToImmutable();
        Assert.True(frozenDict.IsImmutable);

        var nativeDict = Assert.IsType<Dictionary<object, object?>>(IlValueBridge.Unwrap(frozenDict));
        Assert.Equal(1, nativeDict["a"]);
        nativeDict["a"] = 42;
        nativeDict["z"] = 9;
        Assert.Single(frozenDict.Value);
        Assert.Equal(1, Assert.IsType<IntLangValue>(frozenDict.Get(new StringLangValue("a"))).Value);

        var mutableDict = frozenDict.ToMutableCopy();
        Assert.False(mutableDict.IsImmutable);
        mutableDict.Set(new StringLangValue("a"), new IntLangValue(5));
        Assert.Equal(1, Assert.IsType<IntLangValue>(frozenDict.Get(new StringLangValue("a"))).Value);

        var bridgedDictAdd = IlNativeCollectionBridge.Invoke(
            frozenDict, "Add", [new StringLangValue("z"), new IntLangValue(9)], methodType: null);
        var nextDict = Assert.IsType<DictionaryLangValue>(bridgedDictAdd);
        Assert.True(nextDict.IsImmutable);
        Assert.Equal(2, nextDict.Value.Count);
        Assert.Single(frozenDict.Value);
    }

    [Fact]
    public void FrozenAddObjectNullAndDestructiveMethods_ErrorsAndValues_AllModes()
    {
        const string code = """
            class Item {
                v <- 0
                func init(v) { this.v <- v }
            }
            f <- {1, 2}.ToImmutableList()
            obj <- Item(7)
            addedObj <- f.Add(obj)
            addedNull <- f.Add(null)
            PrintLine("add-obj:" + addedObj[2].v.ToStr() + "|add-null:" + (addedNull[2] == null).ToStr() + "|orig:" + f.Count.ToStr())
            try { f.AddList({3}) } catch (e) { PrintLine("addlist:" + e.Type) }
            d <- {"a": 1}.ToImmutableDictionary()
            try { d.TryAdd("b", 2) } catch (e) { PrintLine("tryadd:" + e.Type) }
            try { d.TryRemove("a") } catch (e) { PrintLine("tryremove:" + e.Type) }
            m <- {"a": 1}
            PrintLine("mutable:" + m.TryAdd("b", 2).ToStr() + "/" + m.TryRemove("a").ToStr() + "/" + m.ToStr())
            """;
        const string expected = """
            add-obj:7|add-null:true|orig:2
            addlist:InvalidOperationError
            tryadd:InvalidOperationError
            tryremove:InvalidOperationError
            mutable:true/(true, 1)/{"b": 2}
            """;
        AssertAllModes(expected, code);
    }

    [Fact]
    public void RandomUpdates_OldSnapshotsAllocationAndQueryCost_Reported()
    {
        const int listSize = 48;
        const int updates = 150;
        const int queries = 4000;
        var rng = new Random(20261218);

        var mutableValues = Enumerable.Range(0, listSize).ToArray();
        var frozen = new ListLangValue(mutableValues.Select(v => (LangValueType)new IntLangValue(v)).ToList())
            .ToImmutable();
        var initialExpected = mutableValues.ToArray();
        var listOps = Enumerable.Range(0, updates)
            .Select(step => (Index: rng.Next(listSize), Value: step * 7 + 1))
            .ToArray();

        // 对照模型、期望历史与预创建的 LangValueType 参数全部在统计区间外准备，
        // 统计区间内只执行不可变更新与快照引用保存，剥离测试验证用的分配开销。
        var listExpectedHistory = new int[updates + 1][];
        listExpectedHistory[0] = initialExpected;
        var oracleModel = initialExpected.ToArray();
        for (var step = 0; step < updates; step++)
        {
            var next = (int[])oracleModel.Clone();
            next[listOps[step].Index] = listOps[step].Value;
            oracleModel = next;
            listExpectedHistory[step + 1] = oracleModel;
        }

        var listUpdateValues = listOps.Select(op => new IntLangValue(op.Value)).ToArray();
        var listSnapshotHistory = new ListLangValue[updates + 1];
        listSnapshotHistory[0] = frozen;

        long listImmutableBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var step = 0; step < updates; step++)
        {
            frozen = frozen.SetItemImmutable(listOps[step].Index, listUpdateValues[step]);
            listSnapshotHistory[step + 1] = frozen;
        }
        long listImmutableBytes = GC.GetAllocatedBytesForCurrentThread() - listImmutableBefore;

        long listCopyBefore = GC.GetAllocatedBytesForCurrentThread();
        var copyModel = initialExpected.ToArray();
        foreach (var (index, value) in listOps)
        {
            var next = new int[listSize];
            Array.Copy(copyModel, next, listSize);
            next[index] = value;
            copyModel = next;
        }
        long listCopyBytes = GC.GetAllocatedBytesForCurrentThread() - listCopyBefore;

        for (var step = 0; step <= updates; step++)
        {
            var snapshot = listSnapshotHistory[step];
            var expected = listExpectedHistory[step];
            Assert.True(snapshot.IsImmutable);
            Assert.Equal(listSize, snapshot.Count);
            for (var i = 0; i < listSize; i++)
            {
                Assert.Equal(expected[i], Assert.IsType<IntLangValue>(snapshot.Values[i]).Value);
            }
        }
        Assert.Equal(copyModel, oracleModel);
        Assert.Equal(copyModel, frozen.Values.Select(v => Assert.IsType<IntLangValue>(v).Value).ToArray());

        var queryIndices = Enumerable.Range(0, queries).Select(_ => rng.Next(listSize)).ToArray();
        var querySnapshot = listSnapshotHistory[0];
        var queryExpected = listExpectedHistory[0];
        var queryValueCache = Enumerable.Range(0, listSize).Select(i => new IntLangValue(i)).ToArray();
        for (var i = 0; i < 200; i++)
        {
            _ = querySnapshot.Get(queryValueCache[queryIndices[i]]);
            _ = queryExpected[queryIndices[i]];
        }
        var listQueryWatch = Stopwatch.StartNew();
        long immutableSum = 0;
        foreach (var index in queryIndices)
        {
            immutableSum += Assert.IsType<IntLangValue>(querySnapshot.Get(queryValueCache[index])).Value;
        }
        listQueryWatch.Stop();

        var arrayQueryWatch = Stopwatch.StartNew();
        long arraySum = 0;
        foreach (var index in queryIndices)
        {
            arraySum += queryExpected[index];
        }
        arrayQueryWatch.Stop();
        Assert.Equal(arraySum, immutableSum);

        var dict = new DictionaryLangValue();
        for (var i = 0; i < listSize; i++)
        {
            dict.Set(new StringLangValue($"k{i:D2}"), new IntLangValue(i));
        }
        var frozenDict = dict.ToImmutable();
        var dictKeys = Enumerable.Range(0, listSize).Select(i => new StringLangValue($"k{i:D2}")).ToArray();
        var dictInitialExpected = Enumerable.Range(0, listSize).ToDictionary(i => $"k{i:D2}", i => i);
        var dictOps = Enumerable.Range(0, updates)
            .Select(step => (Key: $"k{rng.Next(listSize):D2}", Value: step * 13 + 5))
            .ToArray();

        var dictExpectedHistory = new Dictionary<string, int>[updates + 1];
        dictExpectedHistory[0] = new Dictionary<string, int>(dictInitialExpected);
        var dictOracle = dictInitialExpected;
        for (var step = 0; step < updates; step++)
        {
            dictOracle = new Dictionary<string, int>(dictOracle) { [dictOps[step].Key] = dictOps[step].Value };
            dictExpectedHistory[step + 1] = dictOracle;
        }

        var dictUpdateKeys = dictOps.Select(op => new StringLangValue(op.Key)).ToArray();
        var dictUpdateValues = dictOps.Select(op => new IntLangValue(op.Value)).ToArray();
        var dictSnapshotHistory = new DictionaryLangValue[updates + 1];
        dictSnapshotHistory[0] = frozenDict;

        long dictImmutableBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var step = 0; step < updates; step++)
        {
            frozenDict = frozenDict.SetItemImmutable(dictUpdateKeys[step], dictUpdateValues[step]);
            dictSnapshotHistory[step + 1] = frozenDict;
        }
        long dictImmutableBytes = GC.GetAllocatedBytesForCurrentThread() - dictImmutableBefore;

        long dictCopyBefore = GC.GetAllocatedBytesForCurrentThread();
        var dictCopyModel = dictInitialExpected;
        foreach (var (key, value) in dictOps)
        {
            dictCopyModel = new Dictionary<string, int>(dictCopyModel) { [key] = value };
        }
        long dictCopyBytes = GC.GetAllocatedBytesForCurrentThread() - dictCopyBefore;

        for (var step = 0; step <= updates; step++)
        {
            var snapshot = dictSnapshotHistory[step];
            var expected = dictExpectedHistory[step];
            Assert.True(snapshot.IsImmutable);
            Assert.Equal(listSize, snapshot.Count);
            foreach (var key in dictKeys)
            {
                Assert.Equal(expected[key.Value], Assert.IsType<IntLangValue>(snapshot.Get(key)).Value);
            }
        }
        Assert.Equal(dictCopyModel, dictOracle);
        Assert.Equal(dictCopyModel,
            frozenDict.Value.ToDictionary(pair => pair.Key.ToDisplayString(), pair => Assert.IsType<IntLangValue>(pair.Value).Value));

        var queryKeys = Enumerable.Range(0, queries).Select(_ => dictKeys[rng.Next(listSize)]).ToArray();
        var queryDictSnapshot = dictSnapshotHistory[0];
        var queryDictExpected = dictExpectedHistory[0];
        for (var i = 0; i < 200; i++)
        {
            _ = queryDictSnapshot.Get(queryKeys[i]);
            _ = queryDictExpected[queryKeys[i].Value];
        }
        var dictQueryWatch = Stopwatch.StartNew();
        long immutableDictSum = 0;
        foreach (var key in queryKeys)
        {
            immutableDictSum += Assert.IsType<IntLangValue>(queryDictSnapshot.Get(key)).Value;
        }
        dictQueryWatch.Stop();

        var dictLookupWatch = Stopwatch.StartNew();
        long lookupSum = 0;
        foreach (var key in queryKeys)
        {
            lookupSum += queryDictExpected[key.Value];
        }
        dictLookupWatch.Stop();
        Assert.Equal(lookupSum, immutableDictSum);

        _output.WriteLine(
            $"E5_LIST updates={updates} immutableAllocPerUpdate={listImmutableBytes / updates} " +
            $"copyBaselineAllocPerUpdate={listCopyBytes / updates} immutableQueryTicks={listQueryWatch.ElapsedTicks} " +
            $"arrayQueryTicks={arrayQueryWatch.ElapsedTicks}");
        _output.WriteLine(
            $"E5_DICT updates={updates} immutableAllocPerUpdate={dictImmutableBytes / updates} " +
            $"copyBaselineAllocPerUpdate={dictCopyBytes / updates} immutableQueryTicks={dictQueryWatch.ElapsedTicks} " +
            $"nativeLookupTicks={dictLookupWatch.ElapsedTicks}");
        Assert.True(listImmutableBytes > 0 && listCopyBytes > 0);
        Assert.True(dictImmutableBytes > 0 && dictCopyBytes > 0);
    }
}
