using Old8Lang.AST.Visitor;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.BytecodeBackend;
using Old8Lang.Compiler;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Options;

namespace Old8Lang.Tests.Integration.Architecture;

/// <summary>
/// 阶段 3 的后端程序集边界门禁：每个执行后端独立成程序集，只依赖共享 Runtime；
/// Runtime 不得反向引用任何后端程序集。
/// </summary>
public class BackendAssemblyBoundaryTests
{
    [Fact]
    public void RuntimeAssembly_DoesNotReferenceInterpreterBackend()
    {
        var referenced = typeof(VariateManager).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name)
            .ToArray();

        Assert.DoesNotContain("Old8Lang.Interpreter", referenced);
        Assert.DoesNotContain("Old8Lang.Compiler", referenced);
        Assert.DoesNotContain("Old8Lang.VirtualMachine", referenced);
    }

    [Fact]
    public void InterpreterAssembly_ReferencesRuntimeAndNoOtherBackend()
    {
        var referenced = typeof(InterpreterBackend).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name)
            .ToArray();

        Assert.Contains("Old8Lang.Runtime", referenced);
        Assert.DoesNotContain("Old8Lang.Compiler", referenced);
        Assert.DoesNotContain("Old8Lang.VirtualMachine", referenced);
        Assert.DoesNotContain("Old8Lang.Modules.Official", referenced);
        Assert.DoesNotContain("Old8Lang.Hosting", referenced);
    }

    [Fact]
    public void InterpreterBackend_IsRegisteredThroughRuntimeContract()
    {
        InterpreterBackend.Register();

        Assert.True(RuntimeVisitors.HasInterpreter);
        var manager = new VariateManager();
        Assert.IsType<InterpreterVisitor>(RuntimeVisitors.CreateInterpreter(manager));
    }

    [Fact]
    public void RuntimeSource_DoesNotConstructInterpreterVisitorDirectly()
    {
        var root = RequireRepositoryRoot();
        var runtimeRoot = Path.Combine(root, "Old8Lang.Runtime");
        var offenders = Directory
            .EnumerateFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                           && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(file => File.ReadAllText(file).Contains("InterpreterVisitor", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void LangInterpreter_LivesInInterpreterAssembly_AndRuntimeOnlySeesContract()
    {
        Assert.Equal("Old8Lang.Interpreter", typeof(LangInterpreter).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Runtime", typeof(ILangInterpreter).Assembly.GetName().Name);
        Assert.NotEqual(typeof(LangInterpreter).Assembly, typeof(ILangInterpreter).Assembly);
    }

    [Fact]
    public void InterpreterDebugger_LivesInInterpreterAssembly()
    {
        Assert.Equal("Old8Lang.Interpreter",
            typeof(Debugger.DebuggableInterpreter).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Interpreter",
            typeof(Old8Lang.Debugger.Debugger).Assembly.GetName().Name);
    }

    [Fact]
    public void VirtualMachineEngine_LivesInVirtualMachineAssembly_AndRuntimeOnlySeesContract()
    {
        Assert.Equal("Old8Lang.VirtualMachine",
            typeof(Bytecode.VM.VirtualMachine).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Runtime", typeof(IVirtualMachine).Assembly.GetName().Name);
        Assert.NotEqual(typeof(Bytecode.VM.VirtualMachine).Assembly,
            typeof(IVirtualMachine).Assembly);
    }

    [Fact]
    public void IlCompilerDriver_LivesInCompilerAssembly_AndOptionsInRuntime()
    {
        Assert.Equal("Old8Lang.Compiler", typeof(Old8Lang.Compiler.Compiler).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Runtime",
            typeof(IlCompilerOptions).Assembly.GetName().Name);
    }

    [Fact]
    public void BytecodeCompiler_LivesInVirtualMachineAssembly_AndRuntimeOnlySeesContract()
    {
        Assert.Equal("Old8Lang.VirtualMachine", typeof(BytecodeCompiler).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Runtime", typeof(IBytecodeCompiler).Assembly.GetName().Name);
    }

    [Fact]
    public void BytecodeFormat_TypesStayInRuntime()
    {
        Assert.Equal("Old8Lang.Runtime", typeof(BytecodeFile).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Runtime", typeof(Instruction).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Runtime", typeof(FunctionMetadata).Assembly.GetName().Name);
    }

    [Fact]
    public void CompilerAssembly_ReferencesRuntimeAndNoOtherBackend()
    {
        var referenced = typeof(CompilerBackend).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name)
            .ToArray();

        Assert.Contains("Old8Lang.Runtime", referenced);
        Assert.DoesNotContain("Old8Lang.Interpreter", referenced);
        Assert.DoesNotContain("Old8Lang.VirtualMachine", referenced);
        Assert.DoesNotContain("Old8Lang.Modules.Official", referenced);
        Assert.DoesNotContain("Old8Lang.Hosting", referenced);
    }

    [Fact]
    public void CompilerBackend_UsesRoslynOnlyEngine()
    {
        CompilerBackend.Register();

        Assert.Equal(Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp,
            Old8Lang.Compiler.Compiler.ResolveIlEngine());
        Assert.Single(Enum.GetValues<Old8Lang.Runtime.Contracts.IlEngineKind>());
    }

    [Fact]
    public void RuntimeCompilerAndVmSources_DoNotUseIlGeneratorOrLocalManager()
    {
        var root = RequireRepositoryRoot();
        var offenders = new List<string>();
        foreach (var project in new[] { "Old8Lang.Runtime", "Old8Lang.Compiler", "Old8Lang.VirtualMachine" })
        {
            var projectRoot = Path.Combine(root, project);
            foreach (var file in Directory.EnumerateFiles(projectRoot, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                    || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                if (text.Contains("ILGenerator", StringComparison.Ordinal))
                    offenders.Add($"{Path.GetRelativePath(root, file)}: ILGenerator");
                if (text.Contains("LocalManager", StringComparison.Ordinal))
                    offenders.Add($"{Path.GetRelativePath(root, file)}: LocalManager");
                if (text.Contains("System.Reflection.Emit", StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetRelativePath(root, file)}: System.Reflection.Emit");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void RuntimeSource_DoesNotConstructCompilerVisitorDirectly()
    {
        var root = RequireRepositoryRoot();
        var runtimeRoot = Path.Combine(root, "Old8Lang.Runtime");
        var offenders = Directory
            .EnumerateFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                           && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(file => File.ReadAllText(file).Contains("new CompilerVisitor(", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void VirtualMachineAssembly_ReferencesRuntimeAndNoOtherBackend()
    {
        var referenced = typeof(VirtualMachineBackend).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name)
            .ToArray();

        Assert.Contains("Old8Lang.Runtime", referenced);
        Assert.DoesNotContain("Old8Lang.Interpreter", referenced);
        Assert.DoesNotContain("Old8Lang.Compiler", referenced);
        Assert.DoesNotContain("Old8Lang.Modules.Official", referenced);
        Assert.DoesNotContain("Old8Lang.Hosting", referenced);
    }

    [Fact]
    public void VirtualMachineBackend_IsRegisteredThroughRuntimeContract()
    {
        VirtualMachineBackend.Register();

        Assert.True(RuntimeVisitors.HasBytecode);
        var compiler = new BytecodeCompiler();
        Assert.IsType<BytecodeVisitor>(RuntimeVisitors.CreateBytecode(compiler));
    }

    [Fact]
    public void RuntimeSource_DoesNotConstructBytecodeVisitorDirectly()
    {
        var root = RequireRepositoryRoot();
        var runtimeRoot = Path.Combine(root, "Old8Lang.Runtime");
        var offenders = Directory
            .EnumerateFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                           && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(file => File.ReadAllText(file).Contains("new BytecodeVisitor(", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(offenders);
    }

    private static string RequireRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Old8Lang.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("找不到 Old8Lang.slnx。");
    }
}
