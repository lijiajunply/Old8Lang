using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;

namespace Old8Lang.ModuleSystem.Core;

public partial class ModuleSystemService
{
    private static void ExecuteModuleWithTypeAliases(BlockStatement block, VariateManager moduleManager)
    {
        var aliasSnapshot = TypeAliasRuntime.SaveSnapshot();
        try
        {
            TypeAliasRuntime.ImportAllModuleAliases(block);
            block.Accept(RuntimeVisitors.CreateInterpreter(moduleManager));
        }
        finally
        {
            TypeAliasRuntime.RestoreSnapshot(aliasSnapshot);
        }
    }
}
