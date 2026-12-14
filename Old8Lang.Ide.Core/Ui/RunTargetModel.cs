using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Ide.Core.Ui;

public enum RunTargetKind
{
    CurrentFile,
    ProjectEntry,
    ProjectScript
}

/// <summary>
/// 工具栏运行目标候选：统一展示当前文件、项目入口与项目脚本，不支持时给出明确原因。
/// </summary>
public sealed record RunTargetOption(
    string Id,
    RunTargetKind Kind,
    string DisplayName,
    string Detail,
    bool IsSupported = true,
    string? UnsupportedReason = null,
    ProjectScriptEntry? ScriptEntry = null)
{
    public string FullDescription => IsSupported
        ? Detail
        : $"{Detail}（不可运行：{UnsupportedReason}）";

    public override string ToString() => DisplayName;
}
