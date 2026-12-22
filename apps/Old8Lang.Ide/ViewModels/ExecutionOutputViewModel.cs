using System.Text;
using Old8Lang.Ide.Core.Runner;
using System.Globalization;

namespace Old8Lang.Ide.ViewModels;

/// <summary>执行输出状态：运行/构建/会话缓冲与对外文本，隔离输出追加与裁剪逻辑。</summary>
public sealed class ExecutionOutputViewModel : ViewModelBase
{
    private const int MaxOutputLength = 200_000;
    private const int TrimOutputToLength = 150_000;
    private const int MaxBuildLogLength = 100_000;
    private const int TrimBuildLogToLength = 80_000;

    public StringBuilder OutputBuffer { get; } = new();
    public StringBuilder BuildLogBuffer { get; } = new();
    public StringBuilder SessionBuffer { get; } = new();
    public RunDiagnostic? RunDiagnostic { get; set; }

    public string OutputText
    {
        get => field ?? "";
        set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            OnPropertyChanged();
        }
    }

    public string BuildLogText
    {
        get => field ?? "";
        set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            OnPropertyChanged();
        }
    }

    public string StdinText
    {
        get => field ?? "";
        set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            OnPropertyChanged();
        }
    }

    public string SessionOutputText
    {
        get => field ?? "";
        set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            OnPropertyChanged();
        }
    }

    public void AppendOutput(string text)
    {
        OutputBuffer.Append(text);
        if (OutputBuffer.Length > MaxOutputLength)
        {
            OutputBuffer.Remove(0, OutputBuffer.Length - TrimOutputToLength);
        }

        OutputText = OutputBuffer.ToString();
    }

    public void AppendBuildLog(string line)
    {
        BuildLogBuffer.AppendLine(CultureInfo.InvariantCulture, $"[{DateTime.Now:HH:mm:ss}] {line}");
        if (BuildLogBuffer.Length > MaxBuildLogLength)
        {
            BuildLogBuffer.Remove(0, BuildLogBuffer.Length - TrimBuildLogToLength);
        }

        BuildLogText = BuildLogBuffer.ToString();
    }

    public void AppendSessionOutput(string text)
    {
        SessionBuffer.Append(text);
        if (SessionBuffer.Length > 120_000)
        {
            SessionBuffer.Remove(0, SessionBuffer.Length - 90_000);
        }

        SessionOutputText = SessionBuffer.ToString();
    }

    public void ClearBuildLog()
    {
        BuildLogBuffer.Clear();
        BuildLogText = "";
    }

    public void ClearSessionOutput()
    {
        SessionBuffer.Clear();
        SessionOutputText = "";
    }

    public void ClearOutput()
    {
        OutputBuffer.Clear();
        OutputText = "";
    }
}
