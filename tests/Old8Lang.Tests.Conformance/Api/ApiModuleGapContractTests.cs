namespace Old8Lang.Tests.Conformance.Api;

/// <summary>官方模块的非法实参、边界与导入形式。负例要求错误可被语言捕获并带错误码。</summary>
[Trait("Category", "Conformance")]
public class ApiModuleGapContractTests
{
    private const string CodeOf = """
        func CodeOf(action) {
            try {
                action()
                return "accepted"
            } catch e {
                return e.ErrorCode
            }
        }
        func Rejects(action) {
            code <- CodeOf(action)
            return code is string and code != "accepted" and code != "NAME_ERROR"
        }

        """;

    private const string Csv = "Feature1,Feature2,Feature3,Feature4,Label\\n0,0,0,0,1\\n1,1,2,3,0\\n2,2,4,1,1\\n3,0,6,4,0\\n4,1,1,2,1\\n0,2,3,0,0\\n1,0,5,3,1\\n2,1,0,1,0\\n";

    private static ConformanceCase Case(int id, string dimension, string module, string body, string output, string suffix = "") =>
        Contract.Ok($"API-MOD-{id}-{dimension}{suffix}", $"API-MOD-{id}:{dimension}", $"import {module}\n{CodeOf}{body}", output);

    private static ConformanceCase Negative(int id, string module, params string[] calls) =>
        Case(id, "invalid_args_negative", module,
            string.Join('\n', calls.Select(call => $"PrintLine(Rejects(() -> {{ {call} }}))")),
            string.Join('\n', calls.Select(_ => "true")));

    /// <summary>先初始化上下文，避免被“未初始化”错误提前拒绝。</summary>
    private static ConformanceCase NegativeMl(int id, params string[] calls) =>
        Case(id, "invalid_args_negative", "MachineLearning",
            "MachineLearning.InitMlContext(0)\n" + string.Join('\n', calls.Select(call => $"PrintLine(Rejects(() -> {{ {call} }}))")),
            string.Join('\n', calls.Select(_ => "true")));

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Case(101, "boundary", "Math", "PrintLine(Math.Tanh(0.0))\nPrintLine(Math.Tanh(1000.0))\nPrintLine(Math.Tanh(-1000.0))", "0\n1\n-1"),
        Case(102, "boundary", "Math", "PrintLine(Math.Trunc(-1.9))\nPrintLine(Math.Trunc(1.9))\nPrintLine(Math.Trunc(0.0))", "-1\n1\n0"),
        .. from item in new[]
            {
                (103, "VectorAbs"), (106, "VectorCos"), (108, "VectorExp"), (109, "VectorLog"), (112, "VectorNormalize"),
                (113, "VectorSin"), (114, "VectorSqrt"), (116, "VectorTan")
            }
            select Negative(item.Item1, "Math", $"Math.{item.Item2}()", $"Math.{item.Item2}([\"x\"])"),
        Negative(110, "Math", "Math.VectorMagnitude()", "Math.VectorMagnitude([\"x\"])"),
        Negative(105, "Math", "Math.VectorAngle([1.0])", "Math.VectorAngle([1.0], [1.0, 2.0])"),
        Negative(107, "Math", "Math.VectorDotProduct([1.0])", "Math.VectorDotProduct([1.0], [1.0, 2.0])"),
        Negative(111, "Math", "Math.VectorMultiply([1.0])", "Math.VectorMultiply([1.0], \"x\")"),
        Negative(115, "Math", "Math.VectorSubtract([1.0])", "Math.VectorSubtract([1.0], [1.0, 2.0])"),
        Case(104, "normal", "Math", "PrintLine(Math.VectorAdd([[1.0, 2.0], [3.0, 4.0]]))", "[4, 6]"),
        Case(104, "boundary", "Math", "PrintLine(Math.VectorAdd([[1.5, 2.0]]))", "[1.5, 2]"),
        Case(104, "import_alias_and_selective", "Math as M\nimport { VectorAdd } from Math",
            "PrintLine(M.VectorAdd([[1.0], [2.0]]))\nPrintLine(VectorAdd([[1.0], [4.0]]))", "[3]\n[5]"),
        Negative(104, "Math", "Math.VectorAdd([[1.0], [1.0, 2.0]])", "Math.VectorAdd([[\"x\"]])"),

        .. from item in new[] { (2, 156), (3, 172), (4, 188) }
            let v = $"Vector.Vector{item.Item1}({string.Join(", ", Enumerable.Repeat("1.0", item.Item1))})"
            from member in new[] { (0, "GetHashCode"), (3, "Normalize"), (7, "ToString") }
            select Negative(item.Item2 + member.Item1, "Vector", $"{v}.{member.Item2}(1, 2, 3)"),
        .. from item in new[] { (204, "GetHashCode"), (210, "ToArray"), (211, "ToString") }
            select Negative(item.Item1, "Vector", $"Vector.VectorN(1.0, 2.0).{item.Item2}(1, 2, 3)"),
        .. from item in new[] { (165, 2, "(0, 0)"), (181, 3, "(0, 0, 0)"), (197, 4, "(0, 0, 0, 0)") }
            select Case(item.Item1, "import_alias_and_selective", $"Vector as V\nimport {{ Vector{item.Item2} }} from Vector",
                $"PrintLine(V.Vector{item.Item2}.Zero.ToString())\nPrintLine(Vector{item.Item2}.Zero.ToString())", $"{item.Item3}\n{item.Item3}"),
        Case(213, "import_alias_and_selective", "Vector as V\nimport { VectorN } from Vector",
            "PrintLine(V.VectorN.Zero(2).ToString())\nPrintLine(VectorN.Zero(1).ToString())", "(0, 0)\n(0)"),
        Case(212, "import_alias_and_selective", "Vector as V\nimport { VectorN } from Vector",
            "PrintLine(V.VectorN.Unit(2, 1).ToString())\nPrintLine(VectorN.Unit(2, 0).ToString())", "(0, 1)\n(1, 0)"),
        Case(212, "boundary", "Vector", "PrintLine(Vector.VectorN.Unit(1, 0).ToString())\nPrintLine(Vector.VectorN.Unit(3, 2).ToString())", "(1)\n(0, 0, 1)"),
        Negative(212, "Vector", "Vector.VectorN.Unit(2, 2)", "Vector.VectorN.Unit(2, -1)", "Vector.VectorN.Unit(2)"),

        Case(134, "boundary", "Csv", "PrintLine(Csv.ParseCsvContent(\"\").Length)\nPrintLine(Csv.ParseCsvContent(\"a,b\").Length)\nPrintLine(Csv.ParseCsvContent(\"a,b\", false)[0][1])", "0\n0\nb"),
        Case(136, "boundary", "Csv\nimport File", "p <- \"{{TEMP_DIR}}/a.csv\"\nFile.FileWrite(p, \"\")\nPrintLine(Csv.ReadCsv(p).Length)\nFile.FileWrite(p, \"a,b\\n\")\nPrintLine(Csv.ReadCsv(p).Length)\nPrintLine(Csv.ReadCsv(p, false)[0][1])", "0\n0\nb"),
        Case(138, "normal", "Csv\nimport File", "p <- \"{{TEMP_DIR}}/a.csv\"\nCsv.WriteCsv(p, [[\"a\", \"1\"], [\"b\", \"2\"]], [\"name\", \"n\"])\nrows <- Csv.ReadCsv(p, false)\nPrintLine(rows.Length)\nPrintLine(rows[0][0] + rows[2][1])", "3\nname2"),
        Case(138, "boundary", "Csv\nimport File", "p <- \"{{TEMP_DIR}}/a.csv\"\nCsv.WriteCsv(p, [])\nPrintLine(Csv.ReadCsv(p, false).Length)\nCsv.WriteCsv(p, [[\"x,y\", \"\"]])\nrow <- Csv.ReadCsv(p, false)[0]\nPrintLine(row[0])\nPrintLine(row.Length)", "0\nx,y\n2"),
        Case(138, "import_alias_and_selective", "Csv as C\nimport { WriteCsv } from Csv", "p <- \"{{TEMP_DIR}}/a.csv\"\nC.WriteCsv(p, [[\"a\"]])\nPrintLine(C.ReadCsv(p, false)[0][0])\nWriteCsv(p, [[\"b\"]])\nPrintLine(C.ReadCsv(p, false)[0][0])", "a\nb"),
        Negative(138, "Csv", "Csv.WriteCsv()", "Csv.WriteCsv(\"{{TEMP_DIR}}/a.csv\", 5)", "Csv.WriteCsv(\"{{TEMP_DIR}}/none/a.csv\", [[\"a\"]])"),
        Case(139, "normal", "Csv", "p <- \"{{TEMP_DIR}}/a.csv\"\nCsv.WriteCsvFromDictionary(p, [{\"name\": \"bob\", \"n\": \"1\"}, {\"name\": \"eve\", \"n\": \"2\"}])\nrows <- Csv.ReadCsvAsDictionary(p)\nPrintLine(rows.Length)\nPrintLine(rows[1][\"name\"] + rows[0][\"n\"])", "2\neve1"),
        Case(139, "boundary", "Csv", "p <- \"{{TEMP_DIR}}/a.csv\"\nCsv.WriteCsvFromDictionary(p, [{\"a,b\": \"\"}])\nrows <- Csv.ReadCsv(p, false)\nPrintLine(rows[0][0])\nPrintLine(rows[0].Length)", "a,b\n1"),
        Case(139, "import_alias_and_selective", "Csv as C\nimport { WriteCsvFromDictionary } from Csv", "p <- \"{{TEMP_DIR}}/a.csv\"\nC.WriteCsvFromDictionary(p, [{\"k\": \"a\"}])\nPrintLine(C.ReadCsv(p)[0][0])\nWriteCsvFromDictionary(p, [{\"k\": \"b\"}])\nPrintLine(C.ReadCsv(p)[0][0])", "a\nb"),
        Negative(139, "Csv", "Csv.WriteCsvFromDictionary()", "Csv.WriteCsvFromDictionary(\"{{TEMP_DIR}}/a.csv\", 5)", "Csv.WriteCsvFromDictionary(\"{{TEMP_DIR}}/a.csv\", [1])"),

        .. from item in new[] { (148, "RenderConfig"), (149, "RenderHtml") }
            select Case(item.Item1, "boundary", "TemplateEngine",
                $"PrintLine(TemplateEngine.{item.Item2}(\"plain\"))\nPrintLine(TemplateEngine.{item.Item2}(\"plain\", null))", "plain\nplain"),
        Case(2, "boundary", "OS", "PrintLine(\"[\" + OS.Process(\"exit 0\") + \"]\")\nPrintLine(OS.Process(\"echo a b\"))", "[]\na b") with
        {
            CaseId = "API-MOD-002-boundary", ApiIds = ["API-MOD-002"], ScenarioIds = ["API-MOD-002:boundary"], EnvironmentDependencies = ["os_shell"]
        },
        Negative(45, "Time", "Time.FromUnixTimeMilliseconds()", "Time.FromUnixTimeMilliseconds(\"x\")") with
        {
            ApiIds = ["API-MOD-045"], ScenarioIds = ["API-MOD-045:invalid_args_negative"]
        },
        Negative(46, "Time", "Time.FromUnixTimeSeconds()", "Time.FromUnixTimeSeconds(\"x\")") with
        {
            ApiIds = ["API-MOD-046"], ScenarioIds = ["API-MOD-046:invalid_args_negative"]
        },
        Negative(35, "Terminal", "Terminal.BeepWindow()", "Terminal.BeepWindow(\"none\", \"none\")") with
        {
            ApiIds = ["API-MOD-035"], ScenarioIds = ["API-MOD-035:invalid_args_negative"]
        },
        Negative(37, "Terminal", "Terminal.ReadKey(1, 2)") with
        {
            ApiIds = ["API-MOD-037"], ScenarioIds = ["API-MOD-037:invalid_args_negative"]
        },

        Negative(263, "MachineLearning", "MachineLearning.InitMlContext(\"x\")", "MachineLearning.InitMlContext(1, 2)"),
        NegativeMl(264, "MachineLearning.LoadDataFromCsv()", "MachineLearning.LoadDataFromCsv(\"{{TEMP_DIR}}/none.csv\")"),
        NegativeMl(265, "MachineLearning.LoadModel()", "MachineLearning.LoadModel(\"{{TEMP_DIR}}/none.zip\")"),
        NegativeMl(267, "MachineLearning.SplitData()", "MachineLearning.SplitData([1])"),
        .. from item in new[]
            {
                (268, "TrainFastTreeClassification"), (269, "TrainFastTreeRegression"), (270, "TrainKMeans"),
                (271, "TrainLogisticRegression"), (272, "TrainSdcaRegression")
            }
            select NegativeMl(item.Item1, $"MachineLearning.{item.Item2}()", $"MachineLearning.{item.Item2}([1])"),
        // 文档写明：把其他值当作模型句柄传入时报 ARGUMENT_ERROR。
        .. from item in new[]
            {
                (260, "EvaluateBinaryClassification([1], data)"), (261, "EvaluateClustering([1], data)"),
                (262, "EvaluateRegression([1], data)"), (266, "SaveModel([1], data, \"{{TEMP_DIR}}/m.zip\")")
            }
            select Case(item.Item1, "invalid_args_negative", "MachineLearning\nimport File",
                $"File.FileWrite(\"{{{{TEMP_DIR}}}}/a.csv\", \"{Csv}\")\nMachineLearning.InitMlContext(0)\ndata <- MachineLearning.LoadDataFromCsv(\"{{{{TEMP_DIR}}}}/a.csv\")\nPrintLine(CodeOf(() -> {{ MachineLearning.{item.Item2} }}))",
                "ARGUMENT_ERROR"),
        .. from item in new[]
            {
                (268, "TrainFastTreeClassification(data, \"Label\", 1, 2)", "EvaluateBinaryClassification(model, data, \"Label\")"),
                (269, "TrainFastTreeRegression(data, \"Label\", 1, 2)", "EvaluateRegression(model, data, \"Label\")"),
                (270, "TrainKMeans(data, 1)", "EvaluateClustering(model, data)"),
                (271, "TrainLogisticRegression(data)", "EvaluateBinaryClassification(model, data)"),
                (272, "TrainSdcaRegression(data)", "EvaluateRegression(model, data)")
            }
            select Case(item.Item1, "boundary", "MachineLearning\nimport File",
                $"File.FileWrite(\"{{{{TEMP_DIR}}}}/a.csv\", \"{Csv}\")\nMachineLearning.InitMlContext(0)\ndata <- MachineLearning.LoadDataFromCsv(\"{{{{TEMP_DIR}}}}/a.csv\")\nmodel <- MachineLearning.{item.Item2}\nPrintLine(model)\nPrintLine(MachineLearning.{item.Item3}.Count() > 0)",
                "MlModelHandle\ntrue") with { Timeout = TimeSpan.FromSeconds(300) },

        // 边界：两行数据的二分类评估、单行数据的聚类与回归评估、覆盖已有模型文件后重新加载。
        Model(260, "TrainFastTreeClassification(data, \"Label\", 1, 2)", "0,0,0,0,1\\n1,1,2,3,0\\n",
            "PrintLine(MachineLearning.EvaluateBinaryClassification(model, small, \"Label\").Count() > 0)", "true"),
        Model(261, "TrainKMeans(data, 1)", "0,0,0,0,1\\n", "PrintLine(MachineLearning.EvaluateClustering(model, small).Count() > 0)", "true"),
        Model(262, "TrainFastTreeRegression(data, \"Label\", 1, 2)", "0,0,0,0,1\\n",
            "PrintLine(MachineLearning.EvaluateRegression(model, small, \"Label\").Count() > 0)", "true"),
        .. from id in new[] { 265, 266 }
            select Model(id, "TrainKMeans(data, 1)", "0,0,0,0,1\\n",
                "m <- \"{{TEMP_DIR}}/m.zip\"\nFile.FileWrite(m, \"old\")\nMachineLearning.SaveModel(model, data, m)\nrestored <- MachineLearning.LoadModel(m)\nPrintLine(restored)\nPrintLine(MachineLearning.EvaluateClustering(restored, small).Count() > 0)",
                "MlModelHandle\ntrue"),

        .. from item in new[]
            {
                (279, "ProtobufDeserialize([1], \"System.String\")"), (280, "ProtobufDeserializeFromFile(\"{{TEMP_DIR}}/none.pb\", \"System.String\")"),
                (281, "ProtobufSerialize({\"a\": 1})"), (282, "ProtobufSerializeToFile({\"a\": 1}, \"{{TEMP_DIR}}/none.pb\")"), (283, "ProtobufToJson({\"a\": 1})")
            }
            select HostOnly(item.Item1, "Serialization", item.Item2, item.Item1 < 281 ? "ARGUMENT_ERROR" : "RUNTIME_ERROR"),
        Negative(288, "Database", "Database.CreateInMemoryConnection(\"a\", \"b\")", "Database.CreateInMemoryConnection([1])"),
        Contract.Ok("API-MOD-307-invalid_args_negative-port", "API-MOD-307:invalid_args_negative", $"import Net\n{CodeOf}" +
            "app <- Net.WebApiServer()\nPrintLine(Rejects(() -> { app.Run(\"127.0.0.1\", 0) }))\nPrintLine(Rejects(() -> { app.Run(\"127.0.0.1\", 65536) }))", "true\ntrue"),
        .. from item in new[]
            {
                (293, "Delete"), (298, "Insert"), (300, "QueryAll"), (301, "QueryById"), (304, "Update")
            }
            select Case(item.Item1, "import_alias_and_selective", $"Database as D\nimport {{ {item.Item2} }} from Database",
                $"o <- D.CreateInMemoryConnection(\"orm\")\nfunc Same(a, b) {{\n    return a is string and a == b and a != \"accepted\" and a != \"NAME_ERROR\"\n}}\n" +
                $"PrintLine(Same(CodeOf(() -> {{ D.{item.Item2}(o, [1, 2]) }}), CodeOf(() -> {{ {item.Item2}(o, [1, 2]) }})))", "true"),
        .. from item in new[] { (289, "CreateMySqlConnection", "Server=127.0.0.1;Port=1"), (291, "CreatePostgresConnection", "Host=127.0.0.1;Port=1") }
            from part in new[]
            {
                ("normal", "Database", $"c <- Database.{item.Item2}(\"{item.Item3}\")\nPrintLine(c != null)\nPrintLine(Rejects(() -> {{ Database.OpenConnection(c) }}))", "true\ntrue"),
                ("import_alias_and_selective", $"Database as D\nimport {{ {item.Item2} }} from Database", $"PrintLine(D.{item.Item2}(\"{item.Item3}\") != null)\nPrintLine({item.Item2}(\"{item.Item3}\") != null)", "true\ntrue"),
            }
            select Case(item.Item1, part.Item1, part.Item2, part.Item3, part.Item4),
        Negative(289, "Database", "Database.CreateMySqlConnection()", "Database.CreateMySqlConnection(\"none=1\")"),
        Negative(291, "Database", "Database.CreatePostgresConnection()", "Database.CreatePostgresConnection(\"none=1\")"),
        Contract.Ok("API-MOD-289-boundary", "API-MOD-289:boundary",
            "import Database\nc <- Database.CreateMySqlConnection(\"\")\nPrintLine(c != null)", "true"),
        Contract.Ok("API-MOD-291-boundary", "API-MOD-291:boundary",
            "import Database\nc <- Database.CreatePostgresConnection(\"\")\nPrintLine(c != null)", "true")
    ];

    private static ConformanceCase Model(int id, string train, string smallRows, string body, string output) =>
        Case(id, "boundary", "MachineLearning\nimport File",
            $"File.FileWrite(\"{{{{TEMP_DIR}}}}/a.csv\", \"{Csv}\")\nFile.FileWrite(\"{{{{TEMP_DIR}}}}/s.csv\", \"Feature1,Feature2,Feature3,Feature4,Label\\n{smallRows}\")\n" +
            "MachineLearning.InitMlContext(0)\ndata <- MachineLearning.LoadDataFromCsv(\"{{TEMP_DIR}}/a.csv\")\nsmall <- MachineLearning.LoadDataFromCsv(\"{{TEMP_DIR}}/s.csv\")\n" +
            $"model <- MachineLearning.{train}\n{body}", output) with { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>宿主专用入口：别名和选择性导入都须给出相同的诊断。</summary>
    private static ConformanceCase HostOnly(int id, string module, string call, string code) =>
        Case(id, "import_alias_and_selective", $"{module} as X\nimport {{ {call.Split('(')[0]} }} from {module}",
            $"PrintLine(CodeOf(() -> {{ X.{call} }}))\nPrintLine(CodeOf(() -> {{ {call} }}))", $"{code}\n{code}");

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ModuleApi_BehavesAsDocumented(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
