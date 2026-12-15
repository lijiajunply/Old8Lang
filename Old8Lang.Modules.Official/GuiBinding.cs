using System.Collections;
using System.Runtime.ExceptionServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.GuiLib;
using Old8Lang.Interpreter;

namespace Old8Lang.Modules.Official;

/// <summary>
/// Gui 模块的语言绑定入口（Gui.Text / Gui.Button / Gui.VStack / Gui.State / Gui.Run 等）。
/// 只做参数校验、回调包装与当前作用域捕获，不创建新的解释器。
/// </summary>
public static class Gui
{
    public static object Text(object? text)
    {
        if (text is not string value)
        {
            throw GuiErrors.Argument("Gui.Text", 1, "必须是字符串");
        }

        return new TextGuiView(value);
    }

    public static object Button(object? label, object? action)
    {
        if (label is not string text)
        {
            throw GuiErrors.Argument("Gui.Button", 1, "必须是字符串");
        }

        if (action is AsyncFuncLangValue)
        {
            throw GuiErrors.Argument("Gui.Button", 2, "首版不支持异步动作");
        }

        if (action is not FuncLangValue function)
        {
            throw GuiErrors.Argument("Gui.Button", 2, "必须是零参数同步函数");
        }

        EnsureZeroParameters("Gui.Button", 2, function);
        var manager = RequireManager("Gui.Button");
        return new ButtonGuiView(text, () => InvokeCallback(function, manager));
    }

    public static object VStack(object? children)
    {
        return new StackGuiView(GuiStackOrientation.Vertical, RequireChildren("Gui.VStack", children));
    }

    public static object HStack(object? children)
    {
        return new StackGuiView(GuiStackOrientation.Horizontal, RequireChildren("Gui.HStack", children));
    }

    public static object State(object? value)
    {
        return new GuiState(value);
    }

    public static object TextField(object? hint, object? binding)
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

        if (body is AsyncFuncLangValue)
        {
            throw GuiErrors.Argument("Gui.Run", 2, "首版不支持异步 Body");
        }

        if (body is not FuncLangValue function)
        {
            throw GuiErrors.Argument("Gui.Run", 2, "必须是零参数函数");
        }

        EnsureZeroParameters("Gui.Run", 2, function);
        var manager = RequireManager("Gui.Run");
        var desktop = GuiDesktopRegistry.GetRequired(manager.StandardLibraries);
        var session = new GuiSession(() => InvokeBody(function, manager));
        desktop.Run(windowTitle, session);
        if (session.Error is not null)
        {
            ExceptionDispatchInfo.Capture(session.Error).Throw();
        }
    }


    private static void EnsureZeroParameters(string functionName, int argumentPosition, FuncLangValue function)
    {
        if (function.Ids is { Count: > 0 })
        {
            throw GuiErrors.Argument(functionName, argumentPosition, "必须是零参数函数");
        }
    }

    private static GuiView InvokeBody(FuncLangValue function, VariateManager manager)
    {
        var result = InvokeFunction(function, manager, []);
        var native = result is NativeAnyLangValue nativeValue
            ? nativeValue.GetNativeObject()
            : result is NullLangValue or VoidLangValue
                ? null
                : LangValueType.ValueToObj(result);
        if (native is not GuiView view)
        {
            throw new GuiException("Gui.Run: Body 必须返回一个 Gui 视图");
        }

        return view;
    }

    private static void InvokeCallback(FuncLangValue function, VariateManager manager)
    {
        InvokeFunction(function, manager, []);
    }

    private static LangValueType InvokeFunction(FuncLangValue function, VariateManager manager,
        List<LangExpression> arguments)
    {
        var prevIsReturn = manager.IsReturn;
        var prevResult = manager.Result;
        try
        {
            manager.IsReturn = false;
            manager.Result = VoidLangValue.Instance;
            return function.Run(manager, arguments);
        }
        finally
        {
            manager.IsReturn = prevIsReturn;
            manager.Result = prevResult;
        }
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

    private static VariateManager RequireManager(string functionName)
    {
        var manager = VariateManager.CurrentNativeCallManager;
        if (manager is null)
        {
            throw new GuiException($"{functionName}: 只能在 Old8Lang 脚本中调用");
        }

        return manager;
    }
}
