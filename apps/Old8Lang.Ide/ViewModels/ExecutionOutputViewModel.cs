using System.Text;
using Old8Lang.Ide.Core.Runner;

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

    private string _outputText = "";
    public string OutputText
    {
        get => _outputText;
        set
        {
            if (string.Equals(_outputText, value, StringComparison.Ordinal)) return;
            _outputText = value;
            OnPropertyChanged();
        }
    }

    private string _buildLogText = "";
    public string BuildLogText
    {
        get => _buildLogText;
        set
        {
            if (string.Equals(_buildLogText, value, StringComparison.Ordinal)) return;
            _buildLogText = value;
            OnPropertyChanged();
        }
    }

    private string _stdinText = "";
    public string StdinText
    {
        get => _stdinText;
        set
        {
            if (string.Equals(_stdinText, value, StringComparison.Ordinal)) return;
            _stdinText = value;
            OnPropertyChanged();
        }
    }

    private string _sessionOutputText = "";
    public string SessionOutputText
    {
        get => _sessionOutputText;
        set
        {
            if (string.Equals(_sessionOutputText, value, StringComparison.Ordinal)) return;
            _sessionOutputText = value;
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
        BuildLogBuffer.AppendLine($"[{DateTime.Now:HH:mm:ss}] {line}");
        if (BuildLogBuffer.Length > MaxBuildLogLength)
        {
            BuildLogBuffer.Remove(0, BuildLogBuffer.Length - TrimBuildLogToLength);
        }

        BuildLogText = BuildLogBuffer.ToString();
    }

    public void ClearOutput()
    {
        OutputBuffer.Clear();
        OutputText = "";
    }
}
