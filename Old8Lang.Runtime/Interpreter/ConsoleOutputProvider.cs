using Old8Lang.Runtime;

namespace Old8Lang.Interpreter;

public class ConsoleOutputProvider : AbsOutputProvider
{
    public override void WriteLine(string? text)
    {
        ExecutionOutput.WriteLine(text);
    }

    public override void Write(string text)
    {
        ExecutionOutput.Write(text);
    }

    public override void Error(string text)
    {
        ExecutionOutput.ErrorWriteLine(text);
    }

    public override string ReadLine()
    {
        return Console.ReadLine() ?? string.Empty;
    }

    public override void Clear()
    {
        Old8Lang.GlobalFunctions.Implementations.ClearFunction.ClearConsoleIfSupported();
    }
}