using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// Todo 确定性缺口中依赖后端机制的保留用例：无托管 NRE 的负向断言与持久化 DLL 加载。
/// </summary>
public class TodoGapRetainedMechanismTests
{
    private static Exception Unwrap(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
        {
            exception = wrapper.InnerException!;
        }

        return exception;
    }

    [Fact]
    public void R08_NullReceiverMemberWrite_ThrowsWithoutManagedNre_AllModes()
    {
        const string code = """
            class P {
                name <- ""
            }

            person <- P()
            func readPerson() -> object {
                return person
            }
            person <- null
            readPerson().name <- "Bob"
            """;

        var interpreterError = Assert.Throws<NullReferenceError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code, "r08_null_receiver.old8"));
        Assert.Equal("NULL_REFERENCE_ERROR", ((Old8Exception)interpreterError).ErrorCode);

        var ilError = MigratedConformanceBridge.AssertThrowsUnwrapped<NullReferenceError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "r08_null_receiver.old8"));
        Assert.Equal("NULL_REFERENCE_ERROR", ((Old8Exception)ilError).ErrorCode);

        var vmError = Assert.Throws<NullReferenceError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code, "r08_null_receiver.old8"));
        Assert.Equal("NULL_REFERENCE_ERROR", ((Old8Exception)vmError).ErrorCode);
    }

    private static (System.Runtime.Loader.AssemblyLoadContext Context, Type EntryType) CompilePersistedDll(
        string code)
    {
        var path = Path.Combine(Path.GetTempPath(), $"o8r3_{Guid.NewGuid():N}.dll");
        var result = MigratedHostInspection.CompilePersistedDll(code,
            new Old8Lang.Compiler.Persistence.DllCompilationOptions
            {
                OutputPath = path,
                OutputKind = Old8Lang.Compiler.Persistence.DllOutputKind.ClassLibrary,
                CopyRuntimeDependencies = false
            });
        Assert.True(result.Success, result.ErrorMessage);

        var context = new System.Runtime.Loader.AssemblyLoadContext(
            $"o8r3-{Guid.NewGuid():N}", isCollectible: true);
        var entryType = context.LoadFromAssemblyPath(path).GetType(result.EntryTypeFullName)!;
        return (context, entryType);
    }

    [Fact]
    public void R18_PersistedDll_DelThenRebindNullGlobal_Executes()
    {
        // 持久化 DLL 模式的全局 del 注解清除不能依赖内存态槽位（第三轮复审 #1）。
        const string code = """
            func getNull() -> object {
                return null
            }

            g:int <- 5

            func readG() -> object {
                return g
            }

            del g
            g <- getNull()
            """;

        var (context, entryType) = CompilePersistedDll(code);
        try
        {
            entryType.GetMethod("Execute")!.Invoke(null, []);
            Assert.Null(entryType.GetMethod("readG")!.Invoke(null, []));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void R20_PersistedDll_RetypedRedeclarationAfterDel_UsesNewAnnotation()
    {
        const string code = """
            func getNull() -> object {
                return null
            }

            g:int <- 5

            func readG() -> object {
                return g
            }

            del g
            g:string <- "hi"
            g <- getNull()
            """;

        var (context, entryType) = CompilePersistedDll(code);
        try
        {
            entryType.GetMethod("Execute")!.Invoke(null, []);
            Assert.Null(entryType.GetMethod("readG")!.Invoke(null, []));
        }
        finally
        {
            context.Unload();
        }
    }
}
