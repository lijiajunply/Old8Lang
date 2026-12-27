namespace Old8Lang.Tests.Conformance.Api;

/// <summary>一次合法调用：<paramref name="Show"/> 中的 <c>$call</c> 换成调用本身，<paramref name="Output"/> 是它的输出。</summary>
internal sealed record IsolatedCall(string[] Arguments, string Show, string? Output, string StateAfter);

/// <summary>把第 <paramref name="Index"/> 个实参换成 <paramref name="Value"/>，其余实参取自最多或最少参数的合法调用。</summary>
internal sealed record WrongArgument(int Index, string Value = "Unrelated()", bool FromMinimum = false);

/// <summary>需要临时目录或内存数据库的官方模块入口。每次准备都得到全新的资源，<c>State</c> 读取其完整内容。</summary>
internal sealed record IsolatedApi(
    string Id,
    string Name,
    IsolatedResource Resource,
    IsolatedCall Minimum,
    IsolatedCall Maximum,
    IReadOnlyList<WrongArgument> Wrong)
{
    /// <summary>在公共资源之外的准备语句。</summary>
    public string[] ExtraPrepare { get; init; } = [];

    /// <summary>调用前的状态；默认取资源的初始状态。</summary>
    public string StateBefore { get; init; } = Resource.InitialState;

    public string Call(IEnumerable<string> arguments) => $"{Resource.Target}.{Name}({string.Join(", ", arguments)})";
}

/// <summary>一类隔离资源。<c>$scope</c> 换成 <c>legal</c> 或 <c>invalid</c>，两次准备互不共享。</summary>
internal sealed record IsolatedResource(
    string Environment,
    string[] Imports,
    string Target,
    string Functions,
    string[] Prepare,
    string State,
    string InitialState,
    string[] Release);

/// <summary>隔离资源入口的合法实参与预期效果。签名见 FileLib、SerializationModule、DatabaseTableModule 与 DatabaseTable。</summary>
internal static class ApiIsolatedModuleArgumentDomain
{
    private const string Root = $"root <- \"{ConformanceCase.TempDirPlaceholder}/$scope\"";
    private const string A = "root + \"/a.bin\"";
    private const string D = "root + \"/d\"";
    private const string Out = "root + \"/out\"";
    private const string Zip = "root + \"/z.zip\"";

    /// <summary>状态依次为 a.bin、d、d/e/c.bin、out、out/e/c.bin：文件写内容，目录写 dir，不存在写 -。</summary>
    private static readonly IsolatedResource Files = new(
        "temp_filesystem",
        ["File"],
        "File",
        """
        func Entry(path):string {
            if File.DirectoryExists(path) { return "dir" }
            if File.FileExists(path) { return File.FileRead(path) }
            return "-"
        }
        func State(root):string {
            return Entry(root + "/a.bin") + "," + Entry(root + "/d") + "," + Entry(root + "/d/e/c.bin") + "," + Entry(root + "/out") + "," + Entry(root + "/out/e/c.bin")
        }
        """,
        [
            Root,
            "File.CreateDirectory(root + \"/d/e\")",
            "File.WriteAllBytes(root + \"/a.bin\", [65, 66, 67])",
            "File.WriteAllBytes(root + \"/d/e/c.bin\", [68])"
        ],
        "State(root)",
        "ABC,dir,D,-,-",
        []);

    private static readonly IsolatedResource MessagePackFile = new(
        "temp_filesystem",
        ["File", "Serialization"],
        "Serialization",
        """
        func State(root):string {
            return File.GetFiles(root).Length.ToStr() + ":" + Serialization.MsgPackDeserialize(File.ReadAllBytes(root + "/a.msgpack"))["n"].ToStr()
        }
        """,
        [
            Root,
            "File.CreateDirectory(root)",
            "Serialization.MsgPackSerializeToFile({\"n\": 7}, root + \"/a.msgpack\")"
        ],
        "State(root)",
        // 文件个数与内容；内容经另一个入口读回，不依赖整数的具体编码长度。
        "1:7",
        []);

    private static readonly IsolatedResource Table = new(
        "sqlite_memory",
        ["Database"],
        "users",
        """
        func State(connection):string {
            return Database.ExecuteScalar(connection, "SELECT group_concat(Id || ':' || Name || ':' || Age, ',') FROM (SELECT * FROM users ORDER BY Id)")
        }
        """,
        [
            "c <- Database.CreateSqliteConnection(\"Data Source=:memory:\")",
            "Database.OpenConnection(c)",
            "Database.ExecuteNonQuery(c, \"CREATE TABLE users (Id INTEGER PRIMARY KEY, Name TEXT, Age INTEGER)\")",
            "Database.ExecuteNonQuery(c, \"INSERT INTO users VALUES (1, 'ann', 20), (2, 'bob', 30)\")",
            "users <- Database.Table(c, \"users\")"
        ],
        "State(c)",
        "1:ann:20,2:bob:30",
        ["Database.CloseConnection(c)"]);

    /// <summary>创建单表对象的入口本身，不能先用它准备 <c>users</c>。</summary>
    private static readonly IsolatedResource Connection = Table with { Target = "Database", Prepare = Table.Prepare[..^1] };

    public static IReadOnlyList<IsolatedApi> Apis { get; } =
    [
        Command("API-MOD-003", "AppendAllBytes", [A, "[68, 69]"], "ABCDE,dir,D,-,-"),
        Command("API-MOD-005", "CopyFile", [A, Out], "ABC,dir,D,ABC,-"),
        Command("API-MOD-006", "CreateDirectory", [Out], "ABC,dir,D,dir,-"),
        // 省略 recursive 时只能删除空目录，因此最少参数的对照删除空的 out。
        new("API-MOD-007", "DeleteDirectory", Files,
            new([Out], "$call", null, "ABC,dir,D,-,-"),
            new([D, "true"], "$call", null, "ABC,-,-,dir,-"),
            [new(0), new(1)])
        {
            ExtraPrepare = [$"File.CreateDirectory({Out})"],
            StateBefore = "ABC,dir,D,dir,-"
        },
        Command("API-MOD-008", "DeleteFile", [A], "-,dir,D,-,-"),
        Query("API-MOD-009", "DirectoryExists", D, "PrintLine($call)", "true"),
        Query("API-MOD-012", "FileExists", A, "PrintLine($call)", "true"),
        // 其余各行含绝对路径与时间，只核对首行。
        Query("API-MOD-018", "GetDirectoryInfo", D, "PrintLine($call.Split(\"\\n\")[0])", "目录名: d"),
        Query("API-MOD-019", "GetFileInfo", A, "PrintLine($call.Split(\"\\n\")[0])", "文件名: a.bin"),
        Query("API-MOD-020", "GetFileSize", A, "PrintLine($call)", "3"),
        Command("API-MOD-023", "MoveDirectory", [D, Out], "ABC,-,-,dir,D"),
        Query("API-MOD-024", "ReadAllBytes", A, "bytes <- $call\nPrintLine(bytes.Length.ToStr() + \":\" + bytes[0].ToStr() + \",\" + bytes[2].ToStr())",
            "3:65,67"),
        Command("API-MOD-027", "RenameFile", [A, Out], "-,dir,D,ABC,-"),
        Command("API-MOD-029", "UnpackZip", [Zip, Out], "ABC,dir,D,dir,D") with { ExtraPrepare = [$"File.CompressZip({D}, {Zip})"] },
        Command("API-MOD-030", "WriteAllBytes", [Out, "[70, 71]"], "ABC,dir,D,FG,-"),
        new("API-MOD-033", "ZipReadAll", Files,
            new([Zip], "PrintLine($call)", "[\"c.bin\"]", Files.InitialState),
            new([Zip, "true"], "PrintLine($call)", "[\"e/c.bin\"]", Files.InitialState),
            [new(0), new(1)])
        {
            ExtraPrepare = [$"File.CompressZip({D}, {Zip})"]
        },
        new("API-MOD-275", "MsgPackDeserializeFromFile", MessagePackFile,
            new(["root + \"/a.msgpack\""], "PrintLine($call[\"n\"])", "7", MessagePackFile.InitialState),
            new(["root + \"/a.msgpack\"", "null"], "PrintLine($call[\"n\"])", "7", MessagePackFile.InitialState),
            [new(0), new(1)]),
        new("API-MOD-331", "Table", Connection,
            new(["c", "\"users\""], "PrintLine($call.Find(2)[\"Name\"])", "bob", Table.InitialState),
            new(["c", "\"users\"", "\"Name\""], "PrintLine($call.Find(\"bob\")[\"Id\"])", "2", Table.InitialState),
            [new(0), new(1), new(2)]),
        // 行可以是类实例，因此用整数作为无关类型；主键必须是标量，类实例不是。
        Row("API-MOD-332", "Insert", ["{\"Name\": \"cat\", \"Age\": 40}"], "PrintLine($call)", "3", "1:ann:20,2:bob:30,3:cat:40", "1"),
        Row("API-MOD-333", "Update", ["{\"Id\": 1, \"Age\": 21}"], "PrintLine($call)", "1", "1:ann:21,2:bob:30", "1"),
        Row("API-MOD-334", "Delete", ["1"], "PrintLine($call)", "1", "2:bob:30", "Unrelated()"),
        Row("API-MOD-335", "Find", ["2"], "PrintLine($call[\"Name\"])", "bob", Table.InitialState, "Unrelated()"),
        Row("API-MOD-336", "All", [], "PrintLine($call.Map((row) -> row[\"Name\"]))", "[\"ann\", \"bob\"]", Table.InitialState, null),
        // 字典条件不接受第二个参数，条件的类型错误只能在省略 parameters 时单独触发。
        new("API-MOD-337", "Where", Table,
            new(["{\"Name\": \"ann\"}"], "PrintLine($call.Map((row) -> row[\"Name\"]))", "[\"ann\"]", Table.InitialState),
            new(["\"Age >= @min\"", "{\"min\": 25}"], "PrintLine($call.Map((row) -> row[\"Name\"]))", "[\"bob\"]", Table.InitialState),
            [new(0, "1", FromMinimum: true), new(1, "1")])
    ];

    private static IsolatedApi Command(string id, string name, string[] arguments, string stateAfter)
    {
        var call = new IsolatedCall(arguments, "$call", null, stateAfter);
        return new(id, name, Files, call, call, [.. arguments.Select((_, index) => new WrongArgument(index))]);
    }

    private static IsolatedApi Query(string id, string name, string argument, string show, string output)
    {
        var call = new IsolatedCall([argument], show, output, Files.InitialState);
        return new(id, name, Files, call, call, [new(0)]);
    }

    private static IsolatedApi Row(string id, string name, string[] arguments, string show, string output, string stateAfter, string? wrong)
    {
        var call = new IsolatedCall(arguments, show, output, stateAfter);
        return new(id, name, Table, call, call, wrong is null ? [] : [new(0, wrong)]);
    }
}
