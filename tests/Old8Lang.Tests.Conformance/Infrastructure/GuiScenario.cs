namespace Old8Lang.Tests.Conformance.Infrastructure;

public sealed partial record ConformanceCase
{
    /// <summary>
    /// <c>Gui.Run</c> 打开主窗口后执行的操作与断言；每种模式使用各自的桌面替身。
    /// 须同时用 <see cref="GuiScenario.Verify"/> 核对结果，否则脚本没有打开窗口时断言不会执行。
    /// </summary>
    public Action<HeadlessGuiDesktop>? GuiStep { get; init; }
}

/// <summary>需要操作界面的契约用例：准备桌面替身，并在执行结束后核对。</summary>
public static class GuiScenario
{
    internal static HeadlessGuiDesktop CreateDesktop(ConformanceCase caseDef)
    {
        var desktop = new HeadlessGuiDesktop();
        return caseDef.GuiStep is { } step ? desktop.AddStep(step) : desktop;
    }

    internal static void Validate(ConformanceCase caseDef, List<string> errors)
    {
        if (caseDef.GuiStep is null)
        {
            return;
        }

        if (caseDef.ModeOverrides.Values.Prepend(caseDef.CommonExpectation).Any(e => e.CustomVerifier is null))
        {
            errors.Add($"用例 '{caseDef.CaseId}' 声明了 GuiStep，各模式的预期都须用 GuiScenario.Verify 核对。");
        }

        if (caseDef.IsolationLevel == IsolationLevel.OutOfProcess)
        {
            errors.Add($"用例 '{caseDef.CaseId}' 的 GuiStep 不能在独立进程中执行。");
        }
    }

    /// <summary>核对步骤恰好完整执行一次且断言全部成立，再执行 <paramref name="afterRun"/> 中的断言。</summary>
    public static Func<ModeExecutionResult, string?> Verify(Action<HeadlessGuiDesktop> afterRun) => result =>
    {
        if (result.GuiDesktop is not { } desktop)
        {
            return "没有使用桌面替身。";
        }

        if (desktop.StepError is { } stepError)
        {
            return $"界面步骤失败: {stepError.Message}";
        }

        if (desktop.CompletedSteps != 1)
        {
            return $"界面步骤应完成 1 次，实际 {desktop.CompletedSteps} 次。";
        }

        try
        {
            afterRun(desktop);
            return null;
        }
        catch (Exception error) when (error is Xunit.Sdk.XunitException or InvalidOperationException or ArgumentException)
        {
            return error.Message;
        }
    };
}
