using Old8Lang.App.Commands;
using Old8Lang.AST.Visitor;
using Old8Lang.Interpreter;

namespace Old8Lang.App;

public abstract partial class Program
{
    /// <summary>
    /// 运行交互式命令行模式
    /// </summary>
    /// <returns>退出码</returns>
    private static int RunInteractiveMode()
    {
        Console.WriteLine("\n========================================");
        Console.WriteLine("    Old8Lang 交互式命令行模式");
        Console.WriteLine("========================================");
        Console.WriteLine("输入 'exit' 退出");
        Console.WriteLine("输入 '-h' 获取帮助");
        Console.WriteLine("========================================\n");

        var interpreter = new LangInterpreter();

        while (true)
        {
            Console.Write("> ");
            var code = Console.ReadLine();
            if (string.IsNullOrEmpty(code)) continue;

            if (code == "exit")
            {
                Console.WriteLine("\n感谢使用 Old8Lang！");
                return 0;
            }

            if (code == "-h")
            {
                var helpCommand = CommandRegistry.GetCommand("-h");
                if (helpCommand != null)
                {
                    helpCommand.Execute([]);
                }

                continue;
            }

            // 检查是否为命令
            var parts = code.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0)
            {
                var command = CommandRegistry.GetCommand(parts[0]);
                if (command != null)
                {
                    var commandArgs = parts.Skip(1).ToArray();
                    try
                    {
                        command.Execute(commandArgs);
                        continue;
                    }
                    catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                    {
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine($"命令执行错误: {e.Message}");
                        Console.ResetColor();
                        continue;
                    }
                }
            }

            // 否则作为代码执行
            try
            {
                Console.ForegroundColor = ConsoleColor.Gray;
                var ast = interpreter.Build(code: code);
                ast.Accept(new InterpreterVisitor(interpreter.Manager));
            }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"执行错误: {e.Message}");
                Console.WriteLine($"错误类型: {e.GetType().Name}");
#if DEBUG
                Console.WriteLine($"堆栈跟踪: {e.StackTrace}");
#endif
            }
            finally
            {
                Console.ResetColor();
            }
        }
    }
}
