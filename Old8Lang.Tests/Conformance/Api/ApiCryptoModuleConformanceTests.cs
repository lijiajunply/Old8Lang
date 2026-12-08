using System.Security.Cryptography;
using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Crypto 模块方法（API-MOD-117..128）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiCryptoModuleConformanceTests
{
    private static readonly string RsaKeyXml = CreateRsaKeyXml();

    private static string CreateRsaKeyXml()
    {
        using var rsa = RSA.Create(2048);
        return rsa.ToXmlString(true);
    }

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-CRYPTO001-N1",
            ApiIds = ["API-MOD-117", "API-MOD-118", "API-MOD-119", "API-MOD-120", "API-MOD-121",
                "API-MOD-122", "API-MOD-125", "API-MOD-126", "API-MOD-127", "API-MOD-128"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Crypto
                PrintLine("b64=" + Crypto.Base64Encode("hello"))
                PrintLine("b64d=" + Crypto.Base64Decode("aGVsbG8="))
                PrintLine("sha256=" + Crypto.Sha256Hash("hello"))
                PrintLine("sha512=" + Crypto.Sha512Hash("hello"))
                PrintLine("hmac256=" + Crypto.HmacSha256Hash("hello", "key"))
                PrintLine("hmac512=" + Crypto.HmacSha512Hash("hello", "key"))
                enc <- Crypto.XorEncrypt("secret", "k")
                PrintLine("xor=" + Crypto.XorDecrypt(enc, "k"))
                aes <- Crypto.AesEncrypt("hello", "1234567890123456", "1234567890123456")
                PrintLine("aes=" + Crypto.AesDecrypt(aes, "1234567890123456", "1234567890123456"))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "b64=aGVsbG8=\nb64d=hello\n" +
                        "sha256=2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824\n" +
                        "sha512=9b71d224bd62f3785d96d46ad3ea3d73319bfbc2890caadae2dff72519673ca72323c3d99ba5c11d7c7acc6e14b8c5da0c4663475c2e5c3adef46f73bcdec043\n" +
                        "hmac256=9307b3b915efb5171ff14d8cb55fbcc798c6c0ef1456d66ded1a6aa723a58b7b\n" +
                        "hmac512=ff06ab36757777815c008d32c8e14a705b4e7bf310351a06a23b612dc4c7433e7757d20525a5593b71020ea2ee162d2311b247e9855862b270122419652c0c92\n" +
                        "xor=secret\naes=hello\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-CRYPTO002-N1",
            ApiIds = ["API-MOD-123", "API-MOD-124"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = $$"""
                import Crypto
                key <- "{{RsaKeyXml}}"
                enc <- Crypto.RsaEncrypt("hello", key)
                PrintLine("rsa=" + Crypto.RsaDecrypt(enc, key))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "rsa=hello\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void CryptoModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void CryptoSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
