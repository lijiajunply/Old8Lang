using Old8Lang.AST.Visitor;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.Bytecode.ModuleSystem;

/// <summary>
/// 模块加载器 - 负责加载和编译模块
/// </summary>
/// <param name="baseDirectory">模块解析的基础目录（找不到源文件路径时使用）</param>
/// <param name="standardLibraries">标准库目录</param>
/// <param name="sourceFilePath">发起导入的源文件路径；相对路径优先相对它所在的目录解析</param>
public class ModuleLoader(
    string? baseDirectory = null,
    StandardLibraryCatalog? standardLibraries = null,
    string? sourceFilePath = null,
    IReadOnlySet<string>? preprocessorSymbols = null)
{
    private readonly StandardLibraryCatalog _standardLibraries = standardLibraries ?? StandardLibraryCatalog.Empty;
    private readonly ModuleResolver _moduleResolver = new(standardLibraries ?? StandardLibraryCatalog.Empty);

    /// <summary>
    /// 相对导入的解析基准：优先源文件所在目录，与解释器/IL 的行为一致。
    /// 容器式宿主只给了工作目录时，退回基础目录（与旧行为相同）。
    /// </summary>
    private string? ResolutionBaseDirectory => string.IsNullOrWhiteSpace(sourceFilePath)
        ? baseDirectory
        : sourceFilePath;

    /// <summary>
    /// 加载模块并编译为字节码
    /// </summary>
    public BytecodeFile LoadModule(string moduleName)
    {
        // 解析模块路径
        var resolveResult = _moduleResolver.ResolveModule(moduleName, ResolutionBaseDirectory);

        if (!resolveResult.IsSuccess)
        {
            var attemptedPaths = string.Join(", ", resolveResult.AttemptedPaths);
            throw new Exception($"无法解析模块 '{moduleName}': 尝试过的路径: {attemptedPaths}");
        }

        // 读取模块文件
        string moduleCode;
        try
        {
            moduleCode = File.ReadAllText(resolveResult.ResolvedPath!);
        }
        catch (Exception ex)
        {
            throw new Exception($"无法读取模块文件 '{resolveResult.ResolvedPath}': {ex.Message}");
        }

        // 解析模块代码
        var symbols = new Old8Lang.LangParser.PreprocessorSymbols(preprocessorSymbols ?? new HashSet<string>());
        var ast = RuntimeVisitors.HasInterpreterHost
            ? RuntimeVisitors.CreateInterpreterHost(_standardLibraries).BuildModule(moduleCode, resolveResult.ResolvedPath, symbols)
            : Old8Lang.Frontend.SourceParser.ParseModule(moduleCode, resolveResult.ResolvedPath, symbols);

        // 编译为字节码
        var compiler = new BytecodeCompiler(_standardLibraries) { ModulePreprocessorSymbols = preprocessorSymbols };
        var bytecodeFile = compiler.Compile(ast, resolveResult.ResolvedPath);

        // 设置模块名称
        bytecodeFile.ModuleName = moduleName;

        // 自动导出所有顶层函数和类（如果没有显式导出）
        if (bytecodeFile.Exports == null || bytecodeFile.Exports.Count == 0)
        {
            bytecodeFile.Exports = new Dictionary<string, ExportedSymbol>();

            // 导出所有函数
            for (int i = 0; i < bytecodeFile.Functions.Count; i++)
            {
                var func = bytecodeFile.Functions[i];
                bytecodeFile.Exports[func.Name] = new ExportedSymbol(
                    func.Name,
                    ExportedSymbolType.Function,
                    func,
                    i
                );
            }

            // 导出所有类
            for (int i = 0; i < bytecodeFile.Classes.Count; i++)
            {
                var cls = bytecodeFile.Classes[i];
                bytecodeFile.Exports[cls.Name] = new ExportedSymbol(
                    cls.Name,
                    ExportedSymbolType.Class,
                    cls,
                    i
                );
            }

            // 导出所有接口
            for (int i = 0; i < bytecodeFile.Interfaces.Count; i++)
            {
                var iface = bytecodeFile.Interfaces[i];
                bytecodeFile.Exports[iface.Name] = new ExportedSymbol(
                    iface.Name,
                    ExportedSymbolType.Interface,
                    iface,
                    i
                );
            }

            // 导出所有Mixin
            for (int i = 0; i < bytecodeFile.Mixins.Count; i++)
            {
                var mixin = bytecodeFile.Mixins[i];
                bytecodeFile.Exports[mixin.Name] = new ExportedSymbol(
                    mixin.Name,
                    ExportedSymbolType.Mixin,
                    mixin,
                    i
                );
            }

            // 导出所有顶层变量：`import { value } from "./mod.old8"` 在解释器/IL 下能取到
            // 模块顶层变量，VM 的导出表此前只登记函数/类/接口/Mixin，导致选择性导入变量时报
            // 「模块中未找到符号」。变量的值在执行模块初始化后从模块全局空间读取。
            foreach (var globalName in bytecodeFile.GlobalVariables)
            {
                if (bytecodeFile.Exports.ContainsKey(globalName))
                {
                    continue;
                }

                bytecodeFile.Exports[globalName] = new ExportedSymbol(
                    globalName,
                    ExportedSymbolType.Variable
                );
            }
        }

        return bytecodeFile;
    }

    /// <summary>
    /// 获取模块的绝对路径
    /// </summary>
    public string? ResolveModulePath(string moduleName)
    {
        var result = _moduleResolver.ResolveModule(moduleName, ResolutionBaseDirectory);
        return result.IsSuccess ? result.ResolvedPath : null;
    }
}
