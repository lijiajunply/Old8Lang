using Old8Lang.InstanceMethods.Core;
using System.Reflection;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.FromBase64() - 将Base64编码的字符串转换为原始字符串
/// </summary>
public class StringFromBase64Method : StringMethodBase
{
    public override string[] Names => ["FromBase64", "fromBase64"];

    protected override Type ReturnType => typeof(string);

    protected override MethodInfo IlHelper =>
        typeof(StringFromBase64Method).GetMethod(nameof(FromBase64Helper), BindingFlags.Static | BindingFlags.Public)!;

    public static string FromBase64Helper(LangValueType strValue)
    {
        try
        {
            byte[] bytes = Convert.FromBase64String(IlHelperGuards.String(strValue).Value);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(new SourcePosition(), $"Base64解码失败: {ex.Message}");
        }
    }

    protected override LangValueType ExecuteOnString(string value, SourcePosition position)
    {
        try
        {
            byte[] bytes = Convert.FromBase64String(value);
            return new StringLangValue(Encoding.UTF8.GetString(bytes));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(position, $"Base64解码失败: {ex.Message}");
        }
    }

    protected override object ExecuteOnStringInVm(string value)
    {
        try
        {
            byte[] bytes = Convert.FromBase64String(value);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(new SourcePosition(), $"Base64解码失败: {ex.Message}");
        }
    }
}
