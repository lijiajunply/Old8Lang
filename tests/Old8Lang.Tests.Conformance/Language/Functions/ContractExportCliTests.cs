namespace Old8Lang.Tests.Conformance.Language.Functions;

/// <summary>规约的静态检查与 JSON 导出，只能经 <c>check</c> 命令观察。格式取自 Docs/CLI_GUIDE.md §3.1。</summary>
[Trait("Category", "Conformance")]
public class ContractExportCliTests
{
    public static IReadOnlyList<CliContract> Cases { get; } =
    [
        new("SYN-FN-007-X1",
            new CliStep(0, "check", "floor.old8", "--emit-contracts", "contracts.json")
            {
                Stdout = ["level=dynamic"], NotInStdout = ["SHOULD_NOT_PRINT"],
                Produces = new Dictionary<string, string?>
                {
                    ["contracts.json"] = """
                        {
                          "schemaVersion": 1,
                          "functions": [{
                            "id": "floor.old8::floorAt(int,int)",
                            "parameters": [{"name": "x", "type": "int"}, {"name": "lower", "type": "int"}],
                            "returns": "int",
                            "clauses": [
                              {"kind": "requires", "line": 3, "text": "lower >= 0", "expr": {"op": "ge", "args": [{"param": 1}, {"int": 0}]}},
                              {"kind": "ensures", "line": 4, "text": "result >= lower", "expr": {"op": "ge", "args": [{"result": true}, {"param": 1}]}}
                            ]
                          }],
                          "types": []
                        }
                        """
                }
            },
            // 三个目标后端的诊断一致：checked 为警告，strict 为错误。
            new CliStep(0, "check", "violation.old8", "--type-check", "checked", "--target", "f") { Stdout = ["violation.old8(6:10): warning O8-CONTRACT-001"] },
            new CliStep(0, "check", "violation.old8", "--type-check", "checked", "--target", "il") { Stdout = ["violation.old8(6:10): warning O8-CONTRACT-001"] },
            new CliStep(0, "check", "violation.old8", "--type-check", "checked", "--target", "vm") { Stdout = ["violation.old8(6:10): warning O8-CONTRACT-001"] },
            // 存在错误时不写文件，保留旧内容。
            new CliStep(1, "check", "violation.old8", "--type-check", "strict", "--emit-contracts", "keep.txt")
            {
                Stdout = ["violation.old8(6:10): error O8-CONTRACT-001"],
                Produces = new Dictionary<string, string?> { ["keep.txt"] = "old" }
            },
            new CliStep(1, "check", "floor.old8", "--emit-contracts") { Stdout = ["--emit-contracts 缺少输出文件路径"] },
            new CliStep(1, "check", "floor.old8", "--emit-contracts", "missing/contracts.json")
            {
                Stdout = ["无法写入契约导出文件"], Absent = ["missing/contracts.json"]
            })
        {
            ScenarioIds = ["SYN-FN-007:static_check_export"],
            Files = new Dictionary<string, string>
            {
                ["floor.old8"] = """
                    PrintLine("SHOULD_NOT_PRINT")
                    func floorAt(x:int, lower:int):int
                        requires { lower >= 0 }
                        ensures { result >= lower }
                    {
                        if x < lower { return lower }
                        return x
                    }
                    """,
                ["violation.old8"] = """
                    func floorAt(x:int, lower:int):int
                        requires { lower >= 0 }
                    {
                        return x
                    }
                    PrintLine(floorAt(4, -1))
                    """,
                ["keep.txt"] = "old"
            }
        },

        new("SYN-FN-010-X1",
            new CliStep(0, "check", "account.old8", "--emit-contracts", "contracts.json")
            {
                Stdout = ["level=dynamic"],
                Produces = new Dictionary<string, string?>
                {
                    ["contracts.json"] = """
                        {
                          "schemaVersion": 1,
                          "functions": [{
                            "id": "account.old8::Account.deposit(int)",
                            "parameters": [{"name": "n", "type": "int"}],
                            "returns": "int",
                            "clauses": [
                              {"kind": "requires", "line": 4, "text": "n * 2 > n",
                               "expr": {"op": "gt", "args": [{"op": "mul", "args": [{"param": 0}, {"int": 2}]}, {"param": 0}]}},
                              {"kind": "ensures", "line": 5, "text": "this.balance == old(this.balance) + n",
                               "expr": {"op": "eq", "args": [{"field": "balance"}, {"op": "add", "args": [{"oldField": "balance"}, {"param": 0}]}]}}
                            ]
                          }],
                          "types": []
                        }
                        """
                }
            },
            // old 只能读取本类私有字段；绑定失败在任何级别都是错误，且不覆盖已有文件。
            new CliStep(1, "check", "invalid.old8", "--emit-contracts", "keep.txt")
            {
                Stdout = ["invalid.old8(4:", "error O8-CONTRACT-003", "old("],
                Produces = new Dictionary<string, string?> { ["keep.txt"] = "old" }
            })
        {
            ScenarioIds = ["SYN-FN-010:static_check_export"],
            Files = new Dictionary<string, string>
            {
                ["account.old8"] = """
                    class Account {
                        private balance:int <- 0
                        public func deposit(n:int):int
                            requires { n * 2 > n }
                            ensures { this.balance == old(this.balance) + n }
                        {
                            this.balance <- this.balance + n
                            return this.balance
                        }
                    }
                    """,
                ["invalid.old8"] = """
                    class Account {
                        private balance:int <- 0
                        public func deposit(n:int):int
                            ensures { this.balance == old(n) + n }
                        {
                            return this.balance
                        }
                    }
                    """,
                ["keep.txt"] = "old"
            }
        }
    ];

    public static IEnumerable<object[]> CaseData() => CliContract.Rows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public async Task StaticExport_MatchesGuide(string caseId, CliContract contract)
    {
        Assert.Equal(caseId, contract.CaseId);
        await contract.VerifyAsync();
    }
}
