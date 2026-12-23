using Old8Lang.Error;
using Old8Lang.TypeSystem;

namespace Old8Lang.Runtime.Contracts;

public static partial class ComptimeRuntime
{
    private static void EnsureAnnotation(object? value, string? annotation, SourcePosition position, string owner)
    {
        if (string.IsNullOrWhiteSpace(annotation))
        {
            if (value is int or double or float or bool or string or char or null)
                return;
            throw new CompileTimeError(position, $"{owner} 的编译期值必须是内置标量");
        }

        // 展开前保留原声明的精化谓词、字面量和强类型身份检查。
        if (TypeAliasRuntime.MayRequireValidation(annotation))
        {
            try
            {
                TypeAliasRuntime.ValidateValueAt(annotation, InstanceMethods.Core.IlValueBridge.Wrap(value),
                    position, owner);
            }
            catch (TypeError error)
            {
                throw new CompileTimeError(position, error.OriginalMessage);
            }
        }
        var normalized = TypeAliasRuntime.ExpandAnnotation(annotation).Trim().ToLowerInvariant();
        var matched = normalized switch
        {
            "int" => value is int,
            "double" or "float" => value is double or float or int,
            "bool" => value is bool,
            "string" or "str" => value is string,
            "char" => value is char,
            "any" or "object" => value is int or double or float or bool or string or char or null,
            _ => false
        };
        if (!matched)
        {
            throw new CompileTimeError(position,
                $"{owner} 的编译期值类型不匹配：期望 {annotation}，实际 {value?.GetType().Name ?? "null"}");
        }
    }
}
