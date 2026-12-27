using Old8Lang.Tests.Conformance.Combinatorial.Matrix;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 官方模块入口的非法实参，由清单的参数元数据生成。错误须可捕获且错误码为 ARGUMENT_ERROR，
/// 界面控件的类型错误改为核对消息点名的函数与参数位置。
/// 行号只由 <see cref="LineCases"/> 对每个接收者抽取一个函数核对，其余用例不提供行号证据。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiParameterMetadataBatchTests
{
    public static IReadOnlyList<ConformanceCase> ModuleCases { get; } = ApiModuleArgumentMatrix.All;

    /// <summary>每个接收者取第一个有必需参数的函数，核对未捕获错误的行号。</summary>
    public static IReadOnlyList<ConformanceCase> LineCases { get; } =
    [
        .. from signature in ApiModuleArgumentMatrix.Signatures.Where(s => s.Min > 0).DistinctBy(s => s.Receiver)
        let valid = ApiModuleArgumentDomain.ValidArguments(signature)
        from item in new[]
        {
            (Kind: ArgumentKind.Missing, Arguments: valid.Take(signature.Min - 1)),
            (Kind: ArgumentKind.Extra, Arguments: valid.Append("1"))
        }
        let setup = ApiModuleArgumentDomain.Setup(signature)
        select Contract.Error($"ARGM-{signature.Id}-{signature.Name}-{item.Kind}-LINE", $"{signature.Id}:invalid_args_negative",
            string.Join('\n', [$"import {signature.Module}", .. setup, "PrintLine(\"before\")", ApiModuleArgumentMatrix.Call(signature, item.Arguments)]),
            "ARGUMENT_ERROR", setup.Count + 3)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows([.. ModuleCases, .. LineCases]);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void InvalidArguments_AreRejectedByTheNamedApi(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
