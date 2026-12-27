using System.Security.Cryptography;

namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>官方模块函数的合法实参与前置语句；非法实参只在此基础上改动一处。</summary>
internal static class ApiModuleArgumentDomain
{
    /// <summary>
    /// 只做计算或只构造对象的接收者：视图不挂到窗口，路由只登记不监听。
    /// <c>Net.WebApiRequest</c> 只能在真实请求中取得，由 ApiWebApiRoundTripConformanceTests 验证。
    /// </summary>
    public static readonly IReadOnlyList<string> Receivers =
    [
        "Math", "Time", "Crypto", "Csv", "Regex", "TemplateEngine", "Serialization", "Gui", "Net.WebApiServer", "Net.WebApiResponse"
    ];

    /// <summary>不生成的入口及原因。</summary>
    public static readonly IReadOnlyDictionary<string, string> Excluded = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Gui.Run"] = "合法调用会占用整个进程唯一的界面循环，不能先做对照调用",
        ["Gui.OpenWindow"] = "合法调用只能出现在运行中的界面里"
    };

    private const string Route = "\"/a\"";
    private const string Handler = "(r) -> { return \"a\" }";

    /// <summary>按声明类型给出的合法字面量。</summary>
    private static readonly Dictionary<string, string> ByType = new(StringComparer.Ordinal)
    {
        ["double"] = "1.0", ["int"] = "1", ["long"] = "1", ["bool"] = "true", ["string"] = "\"a\"",
        ["double[]"] = "[1.0]", ["string[]"] = "[\"a\"]", ["object"] = "null"
    };

    /// <summary>取值另有要求的函数，键为 <c>接收者.名称</c>，值为全部实参。</summary>
    private static readonly Dictionary<string, string[]> ByName = new(StringComparer.Ordinal)
    {
        ["Math.RandomInt"] = ["1", "5"],
        ["Math.LogBase"] = ["8.0", "2.0"],
        ["Math.VectorAdd"] = ["[[1.0], [2.0]]"],
        ["Time.GetTimeInTimeZone"] = ["\"UTC\"", "\"yyyy\""],
        ["Time.FromUnixTimeSeconds"] = ["1", "\"yyyy\""],
        ["Time.FromUnixTimeMilliseconds"] = ["1", "\"yyyy\""],
        ["Time.GetTimeNow"] = ["\"yyyy\""],
        ["Time.GetLocalTime"] = ["\"yyyy\""],
        ["Time.GetUtcTime"] = ["\"yyyy\""],
        ["Crypto.AesEncrypt"] = ["\"a\"", "\"1234567890123456\"", "\"1234567890123456\""],
        ["Crypto.AesDecrypt"] = ["cipher", "\"1234567890123456\"", "\"1234567890123456\""],
        ["Crypto.RsaEncrypt"] = ["\"a\"", "key"],
        ["Crypto.RsaDecrypt"] = ["cipher", "key"],
        ["Crypto.Base64Decode"] = ["\"YQ==\""],
        ["Crypto.XorDecrypt"] = ["\"YQ==\"", "\"k\""],
        // 文档写明 delimiter / quoteChar 用 ASCII 码传入。
        ["Csv.ParseCsvLine"] = ["\"a,b\"", "44", "34"],
        ["Csv.FormatCsvLine"] = ["[\"a\"]", "44", "34"],
        ["Csv.ParseCsvContent"] = ["\"a,b\"", "true", "44", "34"],
        ["Csv.ConvertCsvToJson"] = ["\"a,b\"", "true", "44", "34"],
        ["Csv.ConvertJsonToCsv"] = ["\"[]\"", "44", "34"],
        ["Serialization.MsgPackDeserialize"] = ["bytes", "null"],
        ["Gui.Text"] = ["\"a\""],
        ["Gui.Button"] = ["\"a\"", "() -> { }"],
        ["Gui.VStack"] = ["[]"],
        ["Gui.HStack"] = ["[]"],
        ["Gui.State"] = ["1"],
        ["Gui.TextField"] = ["\"a\"", "Gui.State(\"\").Bind()"],
        ["Gui.Checkbox"] = ["\"a\"", "Gui.State(false).Bind()"],
        ["Gui.Select"] = ["[\"a\"]", "Gui.State(\"\").Bind()"],
        ["Gui.Slider"] = ["0", "1", "Gui.State(0).Bind()"],
        ["Gui.Scroll"] = ["Gui.Text(\"a\")"],
        ["Gui.Table"] = ["[\"a\"]", "[]"],
        ["Net.WebApiServer.Get"] = [Route, Handler],
        ["Net.WebApiServer.Post"] = [Route, Handler],
        ["Net.WebApiServer.Put"] = [Route, Handler],
        ["Net.WebApiServer.Delete"] = [Route, Handler],
        ["Net.WebApiServer.Patch"] = [Route, Handler],
        ["Net.WebApiServer.Before"] = ["(r) -> { return null }"],
        ["Net.WebApiServer.After"] = ["(r, s) -> { return null }"],
        ["Net.WebApiResponse.WebApiResponse"] = ["200", "\"x\"", "{\"X-A\": \"1\"}"],
        ["Net.WebApiResponse.Header"] = ["\"X-A\""],
        ["Net.WebApiResponse.SetHeader"] = ["\"X-A\"", "\"1\""]
    };

    private static readonly Lazy<string> RsaKey = new(() =>
    {
        using var rsa = RSA.Create(2048);
        return rsa.ToXmlString(true);
    });

    public static IReadOnlyList<string> ValidArguments(ApiModuleSignature signature) =>
        ByName.TryGetValue($"{signature.Receiver}.{signature.Name}", out var arguments)
            ? arguments
            : [.. signature.Parameters.Select(parameter => ByType[ApiParameterText.TypeOf(parameter)])];

    /// <summary>调用目标：静态成员写模块名，构造函数写类名，实例成员写 <see cref="Setup"/> 中的变量。</summary>
    public static string Target(ApiModuleSignature signature) => signature.Receiver switch
    {
        "Net.WebApiResponse" when signature.Name == "WebApiResponse" => signature.Receiver,
        "Net.WebApiServer" => $"app.{signature.Name}",
        "Net.WebApiResponse" => $"response.{signature.Name}",
        _ => $"{signature.Receiver}.{signature.Name}"
    };

    /// <summary>
    /// 无关的用户类实例是否必然非法。声明为 <c>object</c> 的形参接受任意值，不生成；例外是界面控件与路由处理函数，
    /// 由绑定层校验类型。<c>Net</c> 对象的字符串形参在三种模式中转换规则不同，尚未裁定，不生成。
    /// </summary>
    public static bool RejectsUnrelated(ApiModuleSignature signature, int index) => signature.Receiver switch
    {
        "Gui" => signature.Name != "State",
        "Net.WebApiServer" => index == signature.Parameters.Count - 1,
        "Net.WebApiResponse" => false,
        _ => ApiParameterText.TypeOf(signature.Parameters[index]) != "object"
    };

    /// <summary>
    /// 类型错误的断言：界面控件的消息点名函数与参数位置（见 GuiErrors），据此核对；其余核对错误码。
    /// </summary>
    public static (string Function, string Expected) TypeCheck(ApiModuleSignature signature, int index) =>
        signature.Module == "Gui"
            ? ($"Names(\"Gui.{signature.Name}: 第 {index + 1} 个参数\", ", "true")
            : ("CodeOf(", "ARGUMENT_ERROR");

    public static IReadOnlyList<string> Setup(ApiModuleSignature signature) => $"{signature.Receiver}.{signature.Name}" switch
    {
        "Crypto.AesDecrypt" => ["cipher <- Crypto.AesEncrypt(\"a\", \"1234567890123456\", \"1234567890123456\")"],
        "Crypto.RsaEncrypt" => [$"key <- \"{RsaKey.Value}\""],
        "Crypto.RsaDecrypt" => [$"key <- \"{RsaKey.Value}\"", "cipher <- Crypto.RsaEncrypt(\"a\", key)"],
        "Net.WebApiResponse.WebApiResponse" => [],
        _ when signature.Receiver == "Net.WebApiServer" => ["app <- Net.WebApiServer()"],
        _ when signature.Receiver == "Net.WebApiResponse" => ["response <- Net.WebApiResponse(200, \"x\")"],
        "Serialization.MsgPackDeserialize" => ["bytes <- Serialization.MsgPackSerialize(\"a\")"],
        _ => []
    };
}
