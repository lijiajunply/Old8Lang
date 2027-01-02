using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.Error.Enhanced;
using Old8Lang.GuiLib;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Modules.Gui;

/// <summary>
/// Gui 模块的语言绑定入口（Gui.Text / Gui.Button / Gui.VStack / Gui.State / Gui.Run 等）。
/// 只做参数校验、通过当前后端的 <see cref="NativeCallContext"/> 绑定同步回调并查找当前宿主的桌面适配器。
/// </summary>
public static class Gui
{
    public static TextGuiView Text(object? text)
    {
        if (text is not string value)
        {
            throw GuiErrors.Argument("Gui.Text", 1, "必须是字符串");
        }

        return new TextGuiView(value);
    }

    public static ButtonGuiView Button(object? label, object? action)
    {
        if (label is not string text)
        {
            throw GuiErrors.Argument("Gui.Button", 1, "必须是字符串");
        }

        var bound = BindZeroParameterCallback("Gui.Button", 2, action, out _);
        return new ButtonGuiView(text, () => InvokeButtonAsync(bound));
    }

    public static StackGuiView VStack(object? children)
    {
        return new StackGuiView(GuiStackOrientation.Vertical, RequireChildren("Gui.VStack", children));
    }

    public static StackGuiView HStack(object? children)
    {
        return new StackGuiView(GuiStackOrientation.Horizontal, RequireChildren("Gui.HStack", children));
    }

    public static GuiState State(object? value)
    {
        return new GuiState(value);
    }

    public static TextFieldGuiView TextField(object? hint, object? binding)
    {
        if (hint is not string text)
        {
            throw GuiErrors.Argument("Gui.TextField", 1, "必须是字符串");
        }

        return new TextFieldGuiView(text, RequireBinding("Gui.TextField", 2, binding));
    }

    public static CheckboxGuiView Checkbox(object? label, object? binding) =>
        new(label as string ?? throw GuiErrors.Argument("Gui.Checkbox", 1, "必须是字符串"),
            RequireBinding("Gui.Checkbox", 2, binding));

    public static SelectGuiView Select(object? options, object? binding) =>
        new(RequireStrings("Gui.Select", 1, options), RequireBinding("Gui.Select", 2, binding));

    public static SliderGuiView Slider(object? min, object? max, object? binding) =>
        new(GuiErrors.RequireFiniteNumber("Gui.Slider", 1, min), GuiErrors.RequireFiniteNumber("Gui.Slider", 2, max),
            RequireBinding("Gui.Slider", 3, binding));

    public static ScrollGuiView Scroll(object? child) =>
        new(child as GuiView ?? throw GuiErrors.Argument("Gui.Scroll", 1, "必须是一个 Gui 视图"));

    public static TableGuiView Table(object? columns, object? rows)
    {
        var names = RequireStrings("Gui.Table", 1, columns);
        if (LanguageValueProjection.ToPlain(rows, VariateManager.CurrentNativeCallManager) is not IList items)
        {
            throw GuiErrors.Argument("Gui.Table", 2, "必须是字典列表");
        }

        var cells = new List<IReadOnlyList<string>>(items.Count);
        foreach (var item in items)
        {
            if (item is not IDictionary row)
            {
                throw GuiErrors.Argument("Gui.Table", 2, $"第 {cells.Count + 1} 行必须是字典或类实例");
            }

            cells.Add([.. names.Select(name => row.Contains(name) ? CellText(row[name]) : string.Empty)]);
        }

        return new TableGuiView(names, cells);
    }

    /// <summary>按钮异步回调的语言错误在宿主边界归一为旧语言错误，保留抛出位置与消息。</summary>
    private static async Task InvokeButtonAsync(IBoundNativeCallback bound)
    {
        try
        {
            await bound.InvokeAsync().ConfigureAwait(false);
        }
        catch (LangThrownException thrown)
        {
            var diagnostic = thrown.GetOrCreateDiagnostic(default);
            var record = diagnostic.Record;
            var position = record?.Position ?? default;
            throw new LangErrorException(diagnostic.Body, position) { ThrowRecord = record };
        }
    }

    private static string CellText(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        _ => LangValueType.ObjToValue(value).ToDisplayString()
    };

    private static GuiBinding RequireBinding(string functionName, int argumentPosition, object? binding) =>
        binding as GuiBinding ?? throw GuiErrors.Argument(functionName, argumentPosition,
            "必须是 Gui.State(...).Bind() 返回的绑定");

    private static IReadOnlyList<string> RequireStrings(string functionName, int argumentPosition, object? value)
    {
        if (value is not IList list || list.Cast<object?>().Any(item => item is not string))
        {
            throw GuiErrors.Argument(functionName, argumentPosition, "必须是字符串列表");
        }

        return [.. list.Cast<string>()];
    }

    public static void Run(object? title, object? body)
    {
        if (title is not string windowTitle)
        {
            throw GuiErrors.Argument("Gui.Run", 1, "必须是字符串");
        }

        var bound = BindBody("Gui.Run", body, out var context);
        var desktop = GuiDesktopRegistry.GetRequired(context.StandardLibraries);
        if (desktop is IHostedGuiDesktop hosted)
        {
            if (!context.SupportsAsyncHostSuspension)
            {
                throw new GuiException("Gui.Run: 当前宿主不支持异步 GUI 挂起，无法在同步执行路径中运行托管桌面");
            }

            context.RegisterPendingHostTask(GuiApplication.RunHostedAsync(hosted, windowTitle,
                () => InvokeBody("Gui.Run", bound), context.HostCancellationToken));
            return;
        }

        GuiApplication.Run(desktop, windowTitle, () => InvokeBody("Gui.Run", bound));
    }

    public static GuiWindow OpenWindow(object? title, object? body)
    {
        if (title is not string windowTitle)
        {
            throw GuiErrors.Argument("Gui.OpenWindow", 1, "必须是字符串");
        }

        var bound = BindBody("Gui.OpenWindow", body, out var context);
        return GuiApplication.OpenWindow(GuiDesktopRegistry.GetRequired(context.StandardLibraries), windowTitle,
            () => InvokeBody("Gui.OpenWindow", bound));
    }

    /// <summary>界面描述必须立即返回，因此 Body 只接受同步函数</summary>
    private static IBoundNativeCallback BindBody(string functionName, object? body, out NativeCallContext context)
    {
        var bound = BindZeroParameterCallback(functionName, 2, body, out context);
        return bound.IsAsync ? throw GuiErrors.Argument(functionName, 2, "不支持异步 Body") : bound;
    }

    private static IBoundNativeCallback BindZeroParameterCallback(
        string functionName,
        int argumentPosition,
        object? rawCallback,
        out NativeCallContext context)
    {
        context = RequireContext(functionName);
        if (!context.TryBindCallback(rawCallback, out var bound) || bound is null || bound.IsGenericOrGenerator)
        {
            throw GuiErrors.Argument(functionName, argumentPosition, "必须是零参数函数");
        }

        if (bound.DeclaredParameterCount != 0)
        {
            throw GuiErrors.Argument(functionName, argumentPosition, "必须是零参数函数");
        }

        return bound;
    }

    private static GuiView InvokeBody(string functionName, IBoundNativeCallback body)
    {
        var result = body.Invoke();
        if (result is not GuiView view)
        {
            throw new GuiException($"{functionName}: Body 必须返回一个 Gui 视图");
        }

        return view;
    }

    private static IReadOnlyList<GuiView> RequireChildren(string functionName, object? value)
    {
        if (value is string || value is not IEnumerable enumerable)
        {
            throw GuiErrors.Argument(functionName, 1, "必须是 Gui 视图数组");
        }

        var views = new List<GuiView>();
        var index = 0;
        foreach (var item in enumerable)
        {
            if (item is not GuiView view)
            {
                throw GuiErrors.Argument(functionName, 1,
                    $"第 {index + 1} 个子项必须是 Gui 视图");
            }

            views.Add(view);
            index++;
        }

        return views;
    }

    private static NativeCallContext RequireContext(string functionName)
    {
        var context = NativeCallContext.Current;
        if (context is null)
        {
            throw new GuiException($"{functionName}: 只能在 Old8Lang 脚本中调用");
        }

        return context;
    }
}
