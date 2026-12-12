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
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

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
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-CRYPTO003-N1",
            ApiIds = [.. Enumerable.Range(117, 12).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(117, 12)], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = $$"""
                import Crypto as C
                import { Sha256Hash } from Crypto
                PrintLine("b64=" + C.Base64Encode("hello"))
                PrintLine("b64d=" + C.Base64Decode("aGVsbG8="))
                PrintLine("sha256=" + C.Sha256Hash("hello"))
                PrintLine("sha512=" + C.Sha512Hash("hello"))
                PrintLine("hmac256=" + C.HmacSha256Hash("hello", "key"))
                PrintLine("hmac512=" + C.HmacSha512Hash("hello", "key"))
                enc <- C.XorEncrypt("secret", "k")
                PrintLine("xor=" + C.XorDecrypt(enc, "k"))
                aes <- C.AesEncrypt("hello", "1234567890123456", "1234567890123456")
                PrintLine("aes=" + C.AesDecrypt(aes, "1234567890123456", "1234567890123456"))
                key <- "{{RsaKeyXml}}"
                rsa <- C.RsaEncrypt("hello", key)
                PrintLine("rsa=" + C.RsaDecrypt(rsa, key))
                PrintLine("sel=" + Sha256Hash("hello"))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "b64=aGVsbG8=\nb64d=hello\n" +
                        "sha256=2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824\n" +
                        "sha512=9b71d224bd62f3785d96d46ad3ea3d73319bfbc2890caadae2dff72519673ca72323c3d99ba5c11d7c7acc6e14b8c5da0c4663475c2e5c3adef46f73bcdec043\n" +
                        "hmac256=9307b3b915efb5171ff14d8cb55fbcc798c6c0ef1456d66ded1a6aa723a58b7b\n" +
                        "hmac512=ff06ab36757777815c008d32c8e14a705b4e7bf310351a06a23b612dc4c7433e7757d20525a5593b71020ea2ee162d2311b247e9855862b270122419652c0c92\n" +
                        "xor=secret\naes=hello\nrsa=hello\n" +
                        "sel=2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-CRYPTO004-N1",
            ApiIds = [.. Enumerable.Range(117, 12).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(117, 12)], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = $$"""
                import Crypto
                PrintLine("b64e=[" + Crypto.Base64Encode("") + "]")
                PrintLine("b64d=[" + Crypto.Base64Decode("") + "]")
                PrintLine("sha256=" + Crypto.Sha256Hash(""))
                PrintLine("sha512=" + Crypto.Sha512Hash(""))
                PrintLine("hmac256=" + Crypto.HmacSha256Hash("", ""))
                PrintLine("hmac512=" + Crypto.HmacSha512Hash("", ""))
                x <- Crypto.XorEncrypt("", "k")
                PrintLine("xor=" + Crypto.XorDecrypt(x, "k").Length.ToStr())
                aes <- Crypto.AesEncrypt("", "1234567890123456", "1234567890123456")
                PrintLine("aes=" + Crypto.AesDecrypt(aes, "1234567890123456", "1234567890123456").Length.ToStr())
                key <- "{{RsaKeyXml}}"
                rsa <- Crypto.RsaEncrypt("", key)
                PrintLine("rsa=" + Crypto.RsaDecrypt(rsa, key).Length.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "b64e=[]\nb64d=[]\n" +
                        "sha256=e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855\n" +
                        "sha512=cf83e1357eefb8bdf1542850d66d8007d620e4050b5715dc83f4a921d36ce9ce47d0d13c5d85f2b0ff8318d2877eec2f63b931bd47417a81a538327af927da3e\n" +
                        "hmac256=b613679a0814d9ec772f95d778c35fc5ff1697c493715653c6c712144292c5ad\n" +
                        "hmac512=b936cee86c9f87aa5d3c6f2e84cb5a4239a5fe50480a6ec66b70ab5b1f4ac6730c6c515421b327ec1d69402e53dfb49ad7381eb067b338fd7b0cb22247225d47\n" +
                        "xor=0\naes=0\nrsa=0\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-CRYPTO005-N1",
            ApiIds = [.. Enumerable.Range(117, 12).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(117, 12)], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import Crypto
                n <- 0
                try { Crypto.Base64Encode() } catch (x) { n <- n + 1 }
                try { Crypto.Base64Decode() } catch (x) { n <- n + 1 }
                try { Crypto.Sha256Hash() } catch (x) { n <- n + 1 }
                try { Crypto.Sha512Hash() } catch (x) { n <- n + 1 }
                try { Crypto.HmacSha256Hash() } catch (x) { n <- n + 1 }
                try { Crypto.HmacSha512Hash() } catch (x) { n <- n + 1 }
                try { Crypto.RsaEncrypt() } catch (x) { n <- n + 1 }
                try { Crypto.RsaDecrypt() } catch (x) { n <- n + 1 }
                try { Crypto.XorEncrypt() } catch (x) { n <- n + 1 }
                try { Crypto.XorDecrypt() } catch (x) { n <- n + 1 }
                try { Crypto.AesEncrypt() } catch (x) { n <- n + 1 }
                try { Crypto.AesDecrypt() } catch (x) { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=12\n")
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
