using System.Collections;
using System.Runtime.ExceptionServices;
using Old8Lang.GuiLib;
using Old8Lang.Runtime;

namespace Old8Lang.Modules.Official;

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

        var bound = BindZeroParameterSyncCallback(
            "Gui.Button",
            2,
            action,
            asyncMessage: "首版不支持异步动作",
            invalidTypeMessage: "必须是零参数同步函数",
            out _);

        return new ButtonGuiView(text, () => bound.Invoke());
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

        if (binding is not GuiBinding guiBinding)
        {
            throw GuiErrors.Argument("Gui.TextField", 2, "必须是 Gui.State(...).Bind() 返回的字符串绑定");
        }

        return new TextFieldGuiView(text, guiBinding);
    }

    public static void Run(object? title, object? body)
    {
        if (title is not string windowTitle)
        {
            throw GuiErrors.Argument("Gui.Run", 1, "必须是字符串");
        }

        var bound = BindZeroParameterSyncCallback(
            "Gui.Run",
            2,
            body,
            asyncMessage: "首版不支持异步 Body",
            invalidTypeMessage: "必须是零参数函数",
            out var context);

        var desktop = GuiDesktopRegistry.GetRequired(context.StandardLibraries);
        var session = new GuiSession(() => InvokeBody(bound));
        desktop.Run(windowTitle, session);
        if (session.Error is not null)
        {
            ExceptionDispatchInfo.Capture(session.Error).Throw();
        }
    }

    private static IBoundNativeCallback BindZeroParameterSyncCallback(
        string functionName,
        int argumentPosition,
        object? rawCallback,
        string asyncMessage,
        string invalidTypeMessage,
        out NativeCallContext context)
    {
        context = RequireContext(functionName);
        if (!context.TryBindCallback(rawCallback, out var bound) || bound is null)
        {
            throw GuiErrors.Argument(functionName, argumentPosition, invalidTypeMessage);
        }

        if (bound.IsAsync)
        {
            throw GuiErrors.Argument(functionName, argumentPosition, asyncMessage);
        }

        if (bound.DeclaredParameterCount != 0)
        {
            throw GuiErrors.Argument(functionName, argumentPosition, "必须是零参数函数");
        }

        return bound;
    }

    private static GuiView InvokeBody(IBoundNativeCallback body)
    {
        var result = body.Invoke();
        if (result is not GuiView view)
        {
            throw new GuiException("Gui.Run: Body 必须返回一个 Gui 视图");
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
