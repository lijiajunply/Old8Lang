using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

/// <summary>
/// 右侧构建产物分析 ViewModel：同时管理 VM 字节码快照与 .NET IL 方法/指令快照，支持过期标记与导出。
/// </summary>
public partial class ArtifactViewModel : ViewModelBase
{
    private BuildResultDto? _lastBuildResult;

    [ObservableProperty]
    public partial bool IsSupported { get; set; }

    [ObservableProperty]
    public partial string UnsupportedMessage { get; set; } = "等待打开 .old8 文档";

    [ObservableProperty]
    public partial string BuildStatusText { get; set; } = "尚未构建（点击“构建”只编译，不执行程序）";

    [ObservableProperty]
    public partial string BuildFingerprint { get; set; } = "";

    [ObservableProperty]
    public partial bool IsStale { get; set; }

    [ObservableProperty]
    public partial string VmNotice { get; set; } = "切换到 VM 模式并点击“构建”以查看字节码。";

    [ObservableProperty]
    public partial string IlNotice { get; set; } = "切换到 IL 模式并点击“构建”以查看 .NET IL 指令。";

    [ObservableProperty]
    public partial VmFunctionDto? SelectedVmFunction { get; set; }

    [ObservableProperty]
    public partial IlMethodDto? SelectedIlMethod { get; set; }

    [ObservableProperty]
    public partial string IlMethodFilter { get; set; } = "";

    public BuildResultDto? LastBuildResult => _lastBuildResult;

    public ObservableCollection<VmFunctionDto> VmFunctions { get; } = [];
    public ObservableCollection<VmInstructionDto> VmInstructions { get; } = [];
    public ObservableCollection<VmConstantDto> VmConstants { get; } = [];
    public ObservableCollection<string> VmGlobals { get; } = [];

    public ObservableCollection<IlMethodDto> IlMethods { get; } = [];
    public ObservableCollection<IlInstructionDto> IlInstructions { get; } = [];

    partial void OnSelectedVmFunctionChanged(VmFunctionDto? value)
    {
        VmInstructions.Clear();
        if (value is null) return;
        foreach (var inst in value.Instructions)
        {
            VmInstructions.Add(inst);
        }
    }

    partial void OnSelectedIlMethodChanged(IlMethodDto? value)
    {
        IlInstructions.Clear();
        if (value is null) return;
        foreach (var inst in value.Instructions)
        {
            IlInstructions.Add(inst);
        }
    }

    partial void OnIlMethodFilterChanged(string value)
    {
        _ = value;
        RefreshFilteredIlMethods();
    }

    public void SetActiveDocument(bool isOld8File, string? fileName = null)
    {
        if (isOld8File)
        {
            IsSupported = true;
            UnsupportedMessage = "";
            return;
        }

        IsSupported = false;
        UnsupportedMessage = string.IsNullOrWhiteSpace(fileName)
            ? "等待打开 .old8 文档"
            : $"仅 .old8 文件显示 VM 字节码与 .NET IL（当前：{fileName}）";
    }

    public void ApplyBuildResult(BuildResultDto result)
    {
        if (!result.Success)
        {
            IsStale = _lastBuildResult is not null;
            BuildStatusText = $"构建失败 ({result.Mode})：{result.Message ?? result.Status}";
            return;
        }

        _lastBuildResult = result;
        BuildFingerprint = result.InputFingerprint;
        IsStale = false;
        BuildStatusText = $"构建成功 ({result.Mode}) · 解析 {result.ParseTimeMs:0.0}ms · 编译 {result.CompileTimeMs:0.0}ms · 指纹 {result.InputFingerprint}";

        if (result.Mode == ExecutionMode.Interpreter)
        {
            VmNotice = "当前为解释模式，不生成 VM 字节码产物。";
            IlNotice = "当前为解释模式，不生成 .NET IL 产物。";
            return;
        }

        if (result.VmArtifact is { } vm)
        {
            VmFunctions.Clear();
            VmConstants.Clear();
            VmGlobals.Clear();
            foreach (var f in vm.Functions) VmFunctions.Add(f);
            foreach (var c in vm.Constants) VmConstants.Add(c);
            foreach (var g in vm.GlobalVariables) VmGlobals.Add(g);
            SelectedVmFunction = VmFunctions.FirstOrDefault();
            VmNotice = $"共 {vm.Functions.Count} 个函数，{vm.TotalInstructionCount} 条指令，{vm.Constants.Count} 个常量" +
                       (string.IsNullOrEmpty(vm.ExportedO8cPath) ? "" : $" · 已导出 {Path.GetFileName(vm.ExportedO8cPath)}");
        }

        if (result.IlArtifact is { } il)
        {
            RefreshFilteredIlMethods();
            IlNotice = $"共 {il.Methods.Count} 个已生成方法" +
                       (il.HasUnreadableMethods ? "（部分动态方法 IL 不可读取）" : "") +
                       (il.Notes.Count > 0 ? $" · {string.Join("；", il.Notes)}" : "");
        }
    }

    public void CheckStale(string currentFingerprint)
    {
        if (_lastBuildResult is null) return;
        if (!string.Equals(_lastBuildResult.InputFingerprint, currentFingerprint, StringComparison.Ordinal))
        {
            IsStale = true;
            BuildStatusText = $"产物已过期（源码/模式/环境已变更，上次构建指纹 {_lastBuildResult.InputFingerprint}）";
        }
    }

    public string ExportIlAsText()
    {
        if (_lastBuildResult?.IlArtifact is not { } il) return "";
        var sb = new StringBuilder();
        sb.AppendLine($"// Old8Lang IL 快照 ({il.EntryFilePath})");
        foreach (var m in il.Methods)
        {
            sb.AppendLine();
            sb.AppendLine($"// Method: {m.Name} [{m.IlReadStatus}] ({m.IlByteLength} bytes)");
            sb.AppendLine($"// Signature: {m.Signature}");
            foreach (var inst in m.Instructions)
            {
                var loc = inst.HasSourceMapping ? $"  ; L{inst.SourceLine}:{inst.SourceColumn + 1}" : "  ; 无源码位置";
                sb.AppendLine($"  {inst.OffsetHex}: {inst.OpCode,-14} {inst.OperandDisplay}{loc}");
            }
        }

        return sb.ToString();
    }

    public string ExportIlAsJson()
    {
        if (_lastBuildResult?.IlArtifact is not { } il) return "{}";
        return JsonSerializer.Serialize(il, new JsonSerializerOptions(ToolingProtocolConstants.JsonOptions) { WriteIndented = true });
    }

    private void RefreshFilteredIlMethods()
    {
        IlMethods.Clear();
        if (_lastBuildResult?.IlArtifact is not { } il) return;

        var filter = IlMethodFilter.Trim();
        foreach (var m in il.Methods)
        {
            if (string.IsNullOrEmpty(filter) ||
                m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                m.Signature.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                IlMethods.Add(m);
            }
        }

        SelectedIlMethod = IlMethods.FirstOrDefault();
    }
}
