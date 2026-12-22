using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.TypeSystem;
using Old8Lang.Semantic;

namespace Old8Lang.App.Commands;

/// <summary>
/// 编译为字节码文件命令
/// </summary>
public class CompileBytecodeCommand : ICommand
{
    public string Name => "-compile";
    public string Description => "将 .old8 文件编译为 .o8c 字节码文件";
    public string Help => "使用: Old8Lang.App -compile <输入文件.old8> <输出文件.o8c> [-D SYMBOL1] ... [--no-type-check] [--no-type-inference] [--type-inference-debug]";

    public int Execute(string[] args)
    {
        if (args.Length < 2)
        {
            ExecutionOutput.WriteLine("错误: 缺少参数");
            ExecutionOutput.WriteLine(Help);
            return 1;
        }

        var typeCheckOption = TypeCheckCli.Parse(args);
        if (typeCheckOption.MissingValue)
        {
            ExecutionOutput.WriteLine("错误: --type-check 缺少取值");
            return 1;
        }
        args = typeCheckOption.RemainingArgs;
        if (args.Length < 2)
        {
            ExecutionOutput.WriteLine("错误: 缺少参数");
            ExecutionOutput.WriteLine(Help);
            return 1;
        }
        var inputFile = args[0];
        var outputFile = args[1];
        var symbols = new List<string>();
        var enableTypeChecking = true;
        var enableTypeInference = true;
        var typeInferenceDebug = false;

        // 解析参数
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "-D" && i + 1 < args.Length)
            {
                symbols.Add(args[i + 1]);
                i++;
            }
            else if (args[i] == "--no-type-check")
            {
                enableTypeChecking = false;
            }
            else if (args[i] == "--no-type-inference")
            {
                enableTypeInference = false;
            }
            else if (args[i] == "--type-inference-debug")
            {
                typeInferenceDebug = true;
            }
        }

        // 设置类型推断调试输出
        TypeInferenceConfig.Instance.DebugOutput = typeInferenceDebug;

        // 验证输入文件扩展名
        var inputExt = Path.GetExtension(inputFile).ToLowerInvariant();
        if (inputExt is not ".old8" and not ".ol")
        {
            ExecutionOutput.WriteLine($"不支持的输入文件扩展名: {inputExt}，仅支持 .old8 和 .ol 文件");
            return 1;
        }

        // 验证输出文件扩展名
        var outputExt = Path.GetExtension(outputFile).ToLowerInvariant();
        if (outputExt != ".o8c")
        {
            ExecutionOutput.WriteLine($"警告: 输出文件扩展名应为 .o8c，当前为: {outputExt}");
        }

        // 检查输入文件是否存在
        if (!File.Exists(inputFile))
        {
            ExecutionOutput.WriteLine($"错误: 输入文件不存在: {inputFile}");
            return 1;
        }

        try
        {
            ExecutionOutput.WriteLine($"正在编译: {inputFile}");

            // 创建预编译符号管理器
            PreprocessorSymbols preprocessorSymbols = new PreprocessorSymbols(symbols);

            // 解析AST
            var sourceText = Apis.FromFile(inputFile);
            var semantic = TypeCheckCli.AnalyzeFile(inputFile, sourceText, SemanticTargetMode.Vm,
                typeCheckOption.OverrideValue, typeInferenceEnabled: enableTypeInference, legacyNoTypeCheck: typeCheckOption.HasLegacyNoTypeCheck,
                preprocessorSymbols: preprocessorSymbols);
            if (TypeCheckCli.ShouldReportDiagnostics(semantic, typeCheckOption.HasExplicitOverride))
            {
                TypeCheckCli.WriteDiagnostics(semantic, ExecutionOutput.Out, inputFile);
            }
            if (TypeCheckCli.ShouldBlockBeforeExecution(semantic))
            {
                return 1;
            }
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(sourceText, inputFile, preprocessorSymbols);

            // 编译为字节码
            var compiler = new BytecodeCompiler
            {
                Interpreter = interpreter,
                EnableTypeChecking = enableTypeChecking,
                EnableTypeInference = enableTypeInference
            };
            var bytecodeFile = compiler.Compile(ast);

            // 保存到文件
            bytecodeFile.SaveToFile(outputFile);

            ExecutionOutput.WriteLine($"编译成功: {outputFile}");
            ExecutionOutput.WriteLine($"  函数数量: {bytecodeFile.Functions.Count}");
            ExecutionOutput.WriteLine($"  常量池大小: {bytecodeFile.ConstantPool.Count}");
            ExecutionOutput.WriteLine($"  全局变量数量: {bytecodeFile.GlobalVariables.Count}");

            // 显示函数列表
            if (bytecodeFile.Functions.Count > 0)
            {
                ExecutionOutput.WriteLine("\n函数列表:");
                foreach (var func in bytecodeFile.Functions)
                {
                    ExecutionOutput.WriteLine($"  - {func.Name}({string.Join(", ", func.Parameters)}) " +
                                    $"[{func.Instructions.Count} 指令, 栈深度: {func.MaxStackSize}]");
                }
            }

            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            Console.ForegroundColor = ConsoleColor.Red;
            ExecutionOutput.WriteLine($"编译错误: {e.Message}");
#if DEBUG
            ExecutionOutput.WriteLine($"错误类型: {e.GetType().Name}");
            ExecutionOutput.WriteLine($"堆栈跟踪: {e.StackTrace}");
#endif
            Console.ResetColor();
            return 1;
        }
    }
}
