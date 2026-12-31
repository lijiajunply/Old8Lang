namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>写入的种类：合法、非法（可捕获且目标不变）、非法（报错行）。</summary>
internal enum WriteKind
{
    Valid,
    Rejected,
    Line
}

/// <summary>由约束与写入点拼出程序；预期只来自两者的声明，不来自任何执行模式。</summary>
internal static class MatrixProgram
{
    /// <summary>标记报错行，写入源码前去掉。</summary>
    public const string WriteMarker = "//!";

    public static ConformanceCase? Build(TypeConstraint constraint, WritePoint point, WriteKind kind)
    {
        var value = kind == WriteKind.Valid ? constraint.Good : constraint.Bad;
        if (kind == WriteKind.Line && point.NoLineReason is not null)
        {
            return null;
        }

        return Assemble($"{point.Name}-{constraint.Name}", constraint, kind, point.Setup(constraint),
            point.Write(constraint, value), point.MarksOwnLine, point.Read, point.Result,
            constraint.InitialText, constraint.GoodText,
            ilCompileRejectsLiteral: kind != WriteKind.Valid && point.Name == "declaration" &&
                                      constraint.IlCompileRejectsLiteralDeclaration);
    }

    /// <summary>复合赋值与自增：操作数和初值随约束变化，单独拼装。</summary>
    public static IEnumerable<ConformanceCase> BuildUpdates(TypeConstraint constraint, WriteKind kind)
    {
        if (constraint.Compound is { } compound && (kind == WriteKind.Valid ? compound.Good : compound.Bad) is { } operand)
        {
            yield return Assemble($"compound-{constraint.Name}", constraint, kind,
                $"x:{constraint.Type} <- {constraint.Initial}", $"x +<- {operand}", false, "x", "x",
                constraint.InitialText, compound.GoodText);
        }

        if (constraint.Increment is { } increment && (kind == WriteKind.Valid ? increment.From : increment.BadFrom) is { } from)
        {
            yield return Assemble($"increment-{constraint.Name}", constraint, kind,
                $"x:{constraint.Type} <- {from}", "x++", false, "x", "x", from, increment.Text);
        }
    }

    private static ConformanceCase Assemble(string name, TypeConstraint constraint, WriteKind kind, string setup,
        string write, bool marksOwnLine, string? read, string result, string initialText, string goodText,
        bool ilCompileRejectsLiteral = false)
    {
        string[] prelude = [.. new[] { constraint.Prelude, setup }.Where(part => part.Length > 0)];
        var scenario = constraint.Scenario == "SYN-MOD-005" ? "SYN-MOD-005:type_mismatch_negative" : $"{constraint.Scenario}:normal";
        switch (kind)
        {
            case WriteKind.Valid:
                return Contract.Ok($"MTX-{name}-V", $"{constraint.Scenario}:normal",
                    Clean([.. prelude, write, constraint.Print(result)]), goodText);

            case WriteKind.Rejected:
                var body = string.Join('\n', write.Split('\n').Select(line => "    " + line));
                string[] keep = read is null ? [] : [constraint.Print(read)];
                var rejected = Contract.Ok($"MTX-{name}-R", scenario,
                    Clean([.. prelude, $"try {{\n{body}\n}} catch e {{\n    PrintLine(e.ErrorCode)\n}}", .. keep]),
                    read is null ? "TYPE_ERROR" : $"TYPE_ERROR\n{initialText}");
                return ilCompileRejectsLiteral
                    ? rejected with
                    {
                        ModeOverrides = IlCompileErrorOverride(2)
                    }
                    : rejected;

            default:
                var lines = string.Join('\n', [.. prelude, marksOwnLine ? write : MarkFirstLine(write)]).Split('\n');
                var line = Array.FindIndex(lines, text => text.Contains(WriteMarker, StringComparison.Ordinal)) + 1;
                var error = Contract.Error($"MTX-{name}-L", scenario, Clean(lines), "TYPE_ERROR", line);
                return ilCompileRejectsLiteral
                    ? error with
                    {
                        ModeOverrides = IlCompileErrorOverride(line)
                    }
                    : error;
        }
    }

    private static IReadOnlyDictionary<ExecutionMode, ModeExpectation> IlCompileErrorOverride(int line) =>
        new Dictionary<ExecutionMode, ModeExpectation>
        {
            [ExecutionMode.Il] = ModeExpectation.ExpectError(
                stage: ExecutionStage.Compile,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["列表元素类型不匹配"],
                expectedLine: line,
                differenceDocAnchor: "Docs/MODE_SUPPORT.md#报错阶段不同")
        };

    private static string MarkFirstLine(string write)
    {
        var lines = write.Split('\n');
        lines[0] += " " + WriteMarker;
        return string.Join('\n', lines);
    }

    private static string Clean(IEnumerable<string> parts) =>
        string.Join('\n', parts).Replace(" " + WriteMarker, "", StringComparison.Ordinal);
}
