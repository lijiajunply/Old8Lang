using Old8Lang.InstanceMethods.Core;
using System.Reflection;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.ToBase64() - 将字符串转换为Base64编码
/// </summary>
public class StringToBase64Method : StringMethodBase
{
    public override string[] Names => ["ToBase64", "toBase64"];

    protected override Type ReturnType => typeof(string);

    protected override MethodInfo IlHelper =>
        typeof(StringToBase64Method).GetMethod(nameof(ToBase64Helper), BindingFlags.Static | BindingFlags.Public)!;

    public static string ToBase64Helper(LangValueType strValue)
    {
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(IlHelperGuards.String(strValue).Value);
            return Convert.ToBase64String(bytes);
        }
        catch (Exception ex)
        {
            throw new Exception($"Base64编码失败: {ex.Message}", ex);
        }
    }

    protected override LangValueType ExecuteOnString(string value, SourcePosition position)
    {
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            return new StringLangValue(Convert.ToBase64String(bytes));
        }
        catch (Exception ex)
        {
            throw new Exception($"Base64编码失败: {ex.Message}", ex);
        }
    }

    protected override object ExecuteOnStringInVm(string value)
    {
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            return Convert.ToBase64String(bytes);
        }
        catch (Exception ex)
        {
            throw new Exception($"Base64编码失败: {ex.Message}", ex);
        }
    }
}
