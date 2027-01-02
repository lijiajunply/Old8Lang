using Old8Lang.AST.Expression;
using Old8Lang.ExternProviders;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Contracts;
using Old8Lang.TypeSystem;

namespace Old8Lang.Interpreter;

public partial class VariateManager : IRuntimeContext, IModuleGlobalStore
{
    TypeAnnotationManager? IRuntimeContext.TypeSystem => Interpreter?.TypeAnnotationManager;

    IExternProviderRegistry IRuntimeContext.ExternProviders => StandardLibraries.ExternProviders;

    string IRuntimeContext.SourcePath => Path;

    TextWriter IRuntimeContext.Out => Output;

    TextWriter IRuntimeContext.Error => ExecutionOutput.Error;

    CancellationToken IRuntimeContext.CancellationToken => CancellationToken.None;

    /// <inheritdoc />
    public bool TryGetGlobal(string name, out LangValueType? value)
    {
        value = GetAny(new LangId(name));
        return value is not null;
    }

    /// <inheritdoc />
    public void SetGlobal(string name, LangValueType value) => Set(new LangId(name), value);

    /// <inheritdoc />
    IEnumerable<KeyValuePair<string, LangValueType>> IModuleGlobalStore.GetAllGlobals() =>
        GetVisibleVariables(int.MaxValue);
}
