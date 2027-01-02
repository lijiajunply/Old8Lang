using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Tests.Backends.Compiler;

/// <summary>
/// IL 运行上下文与全局存储不是同一对象时，顶层回写与虚拟机适配器仍必须读写到显式全局存储。
/// </summary>
public class RuntimeGlobalWriterContextTests
{
    private sealed class MemoryGlobalStore : IModuleGlobalStore
    {
        public Dictionary<string, LangValueType> Values { get; } = new(StringComparer.Ordinal);

        public bool TryGetGlobal(string name, out LangValueType? value) =>
            Values.TryGetValue(name, out value);

        public void SetGlobal(string name, LangValueType value) => Values[name] = value;

        public IEnumerable<KeyValuePair<string, LangValueType>> GetAllGlobals() => Values;
    }

    [Fact]
    public void SeparateContextAndGlobals_WriteAndAdapterReadsUseExplicitGlobalsStore()
    {
        var context = RuntimeContexts.CreateDetached(StandardLibraryCatalog.Empty);
        var store = new MemoryGlobalStore();
        using (RuntimeGlobalWriter.PushContext(context, store))
        {
            RuntimeGlobalWriter.Write("answer", 42);
            Assert.True(store.TryGetGlobal("answer", out var stored));
            Assert.Equal("42", stored!.ToDisplayString());

            var adapter = new IlVirtualMachineAdapter(context);
            Assert.Equal(42, adapter.GetGlobalVariable("answer"));
            var all = adapter.GetAllGlobalVariables().ToDictionary(pair => pair.Key, pair => pair.Value);
            Assert.Equal(42, all["answer"]);
        }

        Assert.Equal("42", store.Values["answer"].ToDisplayString());
        Assert.Null(RuntimeGlobalWriter.CurrentGlobals);
    }
}
