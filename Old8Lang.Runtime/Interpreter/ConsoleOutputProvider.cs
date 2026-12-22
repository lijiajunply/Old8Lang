
namespace Old8Lang.Interpreter;

public class ConsoleOutputProvider(VariateManager? manager = null) : AbsOutputProvider
{
    public override void WriteLine(string? text)
    {
        if (manager is not null)
        {
            var writer = manager.Output;
            lock (writer) writer.WriteLine(text);
            return;
        }

        ExecutionOutput.WriteLine(text);
    }

    public override void Write(string text)
    {
        if (manager is not null)
        {
            var writer = manager.Output;
            lock (writer) writer.Write(text);
            return;
        }

        ExecutionOutput.Write(text);
    }

    public override void Error(string text)
    {
        ExecutionOutput.ErrorWriteLine(text);
    }

    public override string ReadLine()
    {
        return ExecutionInput.ReadLine() ?? string.Empty;
    }

    public override void Clear()
    {
        GlobalFunctions.Implementations.ClearFunction.ClearConsoleIfSupported();
    }
}