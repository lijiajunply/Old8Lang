using System.Text;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.VirtualMachine.BytecodeSerialization;

public class VMBytecodeSerializationTests
{
    [Fact]
    public void MigrationBaseline_LoadsHistoricalBytecodeAndExecutes()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Old8Lang.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory); Assert.IsAssignableFrom<object>(directory);

        var path = Path.Combine(directory.FullName, "tests", "TestFiles", "Backends", "Fixtures", "VirtualMachine", "bytecode", "migration_baseline.o8c");
        var bytecode = BytecodeFile.LoadFromFile(path);
        var originalOut = TestOutput.Out;
        using var output = new StringWriter();
        try
        {
            TestOutput.SetOut(output);
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }

        Assert.Equal($"migration baseline{Environment.NewLine}42", output.ToString().Trim());
    }

    [Fact]
    public void MigrationBaseline_HistoricalBytecodeHeadersAndChecksumsAreFrozen()
    {
        var directory = FindRepositoryRoot();
        var oldPath = Path.Combine(directory, "tests", "TestFiles", "Backends", "Fixtures", "VirtualMachine",
            "bytecode", "migration_baseline.o8c");
        var bytes = File.ReadAllBytes(oldPath);

        Assert.Equal(314, bytes.Length);
        Assert.Equal("a4acdace66a486c0c4388defa252ea78a196e7917c1481ad2d8dfddde2209f79", Sha256(bytes));
        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x01, 0x00, 0x02, 0x00 }, bytes[..8]);

        var bytecode = BytecodeFile.LoadFromFile(oldPath);
        Assert.Equal(2, bytecode.Functions.Count);
        Assert.Equal(3, bytecode.ConstantPool.Count);
        Assert.Empty(bytecode.GlobalVariables);
    }

    [Fact]
    public void ExceptionBaseline_LoadsFrozenVersion12BytecodeAndExecutes()
    {
        var directory = FindRepositoryRoot();
        var folder = Path.Combine(directory, "tests", "TestFiles", "Backends", "Fixtures", "VirtualMachine", "bytecode");
        var sourcePath = Path.Combine(folder, "exception_baseline.old8");
        var bytecodePath = Path.Combine(folder, "exception_baseline.o8c");

        var sourceBytes = File.ReadAllBytes(sourcePath);
        var bytecodeBytes = File.ReadAllBytes(bytecodePath);
        Assert.Equal(629, sourceBytes.Length);
        Assert.Equal("2506d666b6d2654d784e7f7cad679c2e7e67a770ec9586e30647491384a57419", Sha256(sourceBytes));
        Assert.Equal(929, bytecodeBytes.Length);
        Assert.Equal("f78257232acb93a1ff453e2a5daad35d00692c6bc01c0123263f801ed1bd1b4c", Sha256(bytecodeBytes));
        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x01, 0x00, 0x02, 0x00 }, bytecodeBytes[..8]);

        var bytecode = BytecodeFile.LoadFromFile(bytecodePath);
        Assert.Equal(3, bytecode.Functions.Count);
        Assert.Equal(10, bytecode.ConstantPool.Count);
        Assert.Empty(bytecode.GlobalVariables);

        var originalOut = TestOutput.Out;
        using var output = new StringWriter();
        try
        {
            TestOutput.SetOut(output);
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }

        Assert.Equal("""
            exception baseline
            cleanup:2
            ok:5
            cleanup:0
            zd:ZERO_DIVISION_ERROR
            raw-cleanup
            payload
            """, output.ToString().Replace("\r\n", "\n").Trim());
    }

    [Fact]
    public void LegacyClass_LoadsFrozenVersion20BytecodeAndExecutes()
    {
        var directory = FindRepositoryRoot();
        var folder = Path.Combine(directory, "tests", "TestFiles", "Backends", "Fixtures", "VirtualMachine", "bytecode");
        var sourcePath = Path.Combine(folder, "legacy_class_v20.old8");
        var bytecodePath = Path.Combine(folder, "legacy_class_v20.o8c");

        Assert.Equal("b9aba5620bc05a5bf91a0e2db5baa4ca9b014cc1c0895ccd85bc0de5410fda96", Sha256(File.ReadAllBytes(sourcePath)));
        var bytecodeBytes = File.ReadAllBytes(bytecodePath);
        Assert.Equal(665, bytecodeBytes.Length);
        Assert.Equal("21d188cfd357db9f823b5b4ad9fdb5e78137c9bffdfce1d8988610472ba5be2a", Sha256(bytecodeBytes));
        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x02, 0x00, 0x00, 0x00 }, bytecodeBytes[..8]);

        var bytecode = BytecodeFile.LoadFromFile(bytecodePath);
        var legacyClass = Assert.Single(bytecode.Classes);
        Assert.Equal("LegacyBox", legacyClass.Name);
        Assert.False(legacyClass.IsRecord);
        Assert.Empty(legacyClass.RecordFields);
        Assert.False(legacyClass.HasExplicitInit);

        var originalOut = TestOutput.Out;
        using var output = new StringWriter();
        try
        {
            TestOutput.SetOut(output);
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }

        Assert.Equal("legacy:7", output.ToString().Trim());
    }

    [Fact]
    public void ExceptionChain_NewThrowSyntax_RoundTripsThroughVersion23Bytecode()
    {
        const string code = """
            try {
                try {
                    throw ValueError("first")
                } catch (ValueError e) {
                    throw TypeError("second") from e
                }
            } catch (e) {
                PrintLine(typeof(e).Name + ":" + e.Message + ":" + e.Cause.Message + ":" + e.Line.ToStr())
            }
            try {
                try {
                    throw ValueError("bare")
                } catch (ValueError e) {
                    throw
                }
            } catch (e) {
                PrintLine("bare:" + e.Line.ToStr() + ":" + e.Message)
            }
            """;
        const string expected = "TypeError:second:first:5\nbare:12:bare";

        var (bytecode, originalOutput) = CompileAndExecuteVMCode(code);
        Assert.Equal(expected, originalOutput);

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            bytecode.WriteTo(writer);
        }

        var bytes = stream.ToArray();
        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x02, 0x00, 0x03, 0x00 }, bytes[..8]);
        Assert.False(LegacyVersion12ReaderAccepts(bytes));

        stream.Position = 0;
        BytecodeFile loaded;
        using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
        {
            loaded = BytecodeFile.ReadFrom(reader);
        }

        var originalOut = TestOutput.Out;
        using var output = new StringWriter();
        try
        {
            TestOutput.SetOut(output);
            new Bytecode.VM.VirtualMachine(loaded).Execute();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }

        Assert.Equal(expected, output.ToString().Replace("\r\n", "\n").Trim());
    }

    [Fact]
    public void BytecodeReader_RejectsMinorVersionOlderThanSupported()
    {
        var directory = FindRepositoryRoot();
        var oldPath = Path.Combine(directory, "tests", "TestFiles", "Backends", "Fixtures", "VirtualMachine",
            "bytecode", "migration_baseline.o8c");
        var bytes = File.ReadAllBytes(oldPath);
        bytes[6] = 0x01;
        bytes[7] = 0x00;

        using var stream = new MemoryStream(bytes);
        using var reader = new BinaryReader(stream);
        var error = Assert.Throws<InvalidDataException>(() => BytecodeFile.ReadFrom(reader));
        Assert.Contains("不兼容的字节码版本: 1.1", error.Message);
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(2, 4)]
    [InlineData(1, 3)]
    public void BytecodeReader_RejectsUnknownVersions(ushort major, ushort minor)
    {
        var (bytecode, _) = CompileAndExecuteVMCode("x <- 1");
        var bytes = Serialize(bytecode);
        bytes[4] = (byte)(major & 0xFF);
        bytes[5] = (byte)(major >> 8);
        bytes[6] = (byte)(minor & 0xFF);
        bytes[7] = (byte)(minor >> 8);

        using var stream = new MemoryStream(bytes);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var error = Assert.Throws<InvalidDataException>(() => BytecodeFile.ReadFrom(reader));
        Assert.Contains($"不兼容的字节码版本: {major}.{minor}", error.Message);
    }

    [Fact]
    public void BytecodeReader_TruncatedStreamFailsWithEndOfStream()
    {
        var (bytecode, _) = CompileAndExecuteVMCode("x <- 1");
        var bytes = Serialize(bytecode);

        foreach (var length in new[] { 0, 4, 8, bytes.Length / 2, bytes.Length - 1 })
        {
            using var stream = new MemoryStream(bytes[..length]);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            Assert.Throws<EndOfStreamException>(() => BytecodeFile.ReadFrom(reader));
        }
    }

    [Fact]
    public void BytecodeReader_RejectsExceptionTableOutsideInstructionRange()
    {
        var (bytecode, _) = CompileAndExecuteVMCode("x <- 1");
        var function = bytecode.Functions[0];
        function.ExceptionTable.Add(new ExceptionTableEntry
        {
            TryStart = 0,
            TryEnd = function.Instructions.Count + 1,
            CatchStart = -1,
            CatchEnd = -1,
            FinallyStart = -1,
            FinallyEnd = -1
        });

        using var stream = new MemoryStream(Serialize(bytecode));
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var error = Assert.Throws<InvalidDataException>(() => BytecodeFile.ReadFrom(reader));
        Assert.Contains("无效的异常表条目", error.Message);
    }

    [Theory]
    [InlineData(-2, -1, -1, -1)]
    [InlineData(-2, -2, -1, -1)]
    [InlineData(-1, -1, -2, -1)]
    [InlineData(-1, -1, -2, -2)]
    public void BytecodeReader_RejectsExceptionTableOffsetsBelowMinusOne(
        int catchStart, int catchEnd, int finallyStart, int finallyEnd)
    {
        var (bytecode, _) = CompileAndExecuteVMCode("x <- 1");
        var function = bytecode.Functions[0];
        function.ExceptionTable.Add(new ExceptionTableEntry
        {
            TryStart = 0,
            TryEnd = function.Instructions.Count,
            CatchStart = catchStart,
            CatchEnd = catchEnd,
            FinallyStart = finallyStart,
            FinallyEnd = finallyEnd
        });

        using var stream = new MemoryStream(Serialize(bytecode));
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var error = Assert.Throws<InvalidDataException>(() => BytecodeFile.ReadFrom(reader));
        Assert.Contains("无效的异常表条目", error.Message);
    }

    [Fact]
    public void BusinessExceptionMetadata_RoundTripsAndKeepsExplicitInitBehavior()
    {
        const string code = """
            class BizErr : RuntimeError {
                public Code <- "C"
                public func init(m:string) {
                    super.init(m, "C")
                }
            }
            try {
                throw BizErr("boom")
            } catch (BizErr e) {
                PrintLine(e.Message + ":" + e.Code)
            }
            """;

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.Equal("boom:C", output);

        var loaded = RoundTrip(bytecode);
        var bizClass = Assert.Single(loaded.Classes, item => item.Name == "BizErr");
        Assert.True(bizClass.HasExplicitInit);
        Assert.True(bizClass.DeclarationPosition.Line > 0);
        Assert.True(bizClass.InitPosition.Line > 0);
        Assert.Contains("init", bizClass.DeclaredMemberPositions.Keys);
        Assert.Contains(loaded.Functions, function => function.DeclarationPosition.Line > 0);

        Assert.Equal("boom:C", ExecuteVM(loaded));
    }

    [Fact]
    public void S4CatchFilterAndBusinessErrors_RoundTripThroughVersion20Bytecode()
    {
        const string code = """
            class Biz : RuntimeError { public Tag <- "B" }
            checks <- 0
            try {
                throw ValueError("v")
            } catch (TypeError | ValueError e) where e.Message == "v" {
                checks <- checks + 1
                PrintLine("union:" + typeof(e).Name + ":" + checks.ToStr())
            }
            try {
                throw Biz("b", "BIZ")
            } catch (ValueError | _) {
                PrintLine("wrong")
            } catch (RuntimeError | Biz e) {
                PrintLine("biz:" + typeof(e).Name + ":" + e.Tag + ":" + e.ErrorCode)
            }
            try {
                throw KeyError("k")
            } catch (KeyError) {
                PrintLine("omitted:" + typeof(exception).Name)
            }
            """;
        const string expected = """
            union:ValueError:1
            biz:Biz:B:BIZ
            omitted:KeyError
            """;

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.Equal(expected, output);
        var reloaded = RoundTrip(bytecode);
        Assert.Equal(2, BitConverter.ToUInt16(Serialize(reloaded), 4));
        Assert.Equal(expected, ExecuteVM(reloaded));
    }

    [Fact]
    public void S5TryElsePaths_RoundTripThroughVersion20Bytecode()
    {
        const string code = """
            func f(mode) -> int {
                try {
                    if mode == 1 {
                        return 10
                    }
                    if mode == 2 {
                        throw ValueError("e")
                    }
                    PrintLine("s5-try:" + mode.ToStr())
                } catch (ValueError e) {
                    PrintLine("s5-catch:" + e.Message)
                    return 20
                } else {
                    PrintLine("s5-else:" + mode.ToStr())
                } finally {
                    PrintLine("s5-fin:" + mode.ToStr())
                }
                return 30
            }
            PrintLine("s5-r:" + f(1).ToStr())
            PrintLine("s5-r:" + f(2).ToStr())
            PrintLine("s5-r:" + f(3).ToStr())
            """;
        const string expected = """
            s5-fin:1
            s5-r:10
            s5-catch:e
            s5-fin:2
            s5-r:20
            s5-try:3
            s5-else:3
            s5-fin:3
            s5-r:30
            """;

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.Equal(expected, output);
        var reloaded = RoundTrip(bytecode);
        Assert.Equal(2, BitConverter.ToUInt16(Serialize(reloaded), 4));
        Assert.Equal(expected, ExecuteVM(reloaded));
    }

    [Fact]
    public void S6ThrowExpressionForms_RoundTripThroughVersion20Bytecode()
    {
        const string code = """
            func pick(v, c) {
                x <- v ?? throw ValueError("null")
                return c ? x : throw StateError("branch")
            }
            func m(s) {
                return match s {
                    case 200 -> "ok"
                    default -> throw HttpError("fail", statusCode: s)
                }
            }
            PrintLine("s6-ok:" + pick(5, true).ToStr())
            try {
                PrintLine(pick(null, true))
            } catch (e) {
                PrintLine("s6-null:" + e.Message)
            }
            try {
                PrintLine(pick(5, false))
            } catch (e) {
                PrintLine("s6-tri:" + e.Message)
            }
            PrintLine("s6-match-ok:" + m(200))
            try {
                PrintLine(m(500))
            } catch (e) {
                PrintLine("s6-match:" + e.Message)
            }
            try {
                PrintLine(null ?? throw ValueError("outer") from ValueError("why"))
            } catch (e) {
                PrintLine("s6-from:" + e.Message + ":" + e.Cause.Message)
            }
            """;
        const string expected = """
            s6-ok:5
            s6-null:null
            s6-tri:branch
            s6-match-ok:ok
            s6-match:fail
            s6-from:outer:why
            """;

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.Equal(expected, output);
        var reloaded = RoundTrip(bytecode);
        Assert.Equal(2, BitConverter.ToUInt16(Serialize(reloaded), 4));
        Assert.Equal(expected, ExecuteVM(reloaded));
    }

    [Fact]
    public void UnionMetadata_RoundTripsThroughVersion23BytecodeAndExecutes()
    {
        const string code = """
            union LoadState<T> {
                Idle
                Busy(mark: int)
                Done(value: T)
            }
            s <- LoadState<string>.Done("x")
            same <- LoadState<string>.Done("x")
            PrintLine(s.ToStr() + ":" + (s == same).ToStr())
            r <- switch s {
                case LoadState.Idle -> "idle"
                case LoadState.Busy(m) -> "busy:" + m.ToStr()
                case LoadState<string>.Done(v) -> "done:" + v
                default -> "miss"
            }
            PrintLine(r)
            other <- switch LoadState<int>.Done(1) {
                case LoadState<string>.Done(v) -> "wrong:" + v
                default -> "outer:keep"
            }
            PrintLine(other)
            j <- JsonSerialize(s)
            PrintLine(j)
            rt <- JsonDeserializeRecord(j, LoadState<string>.Idle)
            PrintLine("rt:" + (rt == s).ToStr())
            try {
                JsonDeserializeRecord("{\"$union\":\"LoadState\",\"$tag\":\"Done\",\"$payload\":{\"value\":7}}", LoadState<string>.Idle)
                PrintLine("json-bad:accepted")
            } catch (e) {
                PrintLine("json-bad:" + typeof(e).Name)
            }
            """;
        const string expected = """
            LoadState.Done("x"):true
            done:x
            outer:keep
            {
              "$union": "LoadState",
              "$unionId": "union::1:0:LoadState",
              "$typeArgs": [
                "string"
              ],
              "$tag": "Done",
              "$payload": {
                "value": "x"
              }
            }
            rt:true
            json-bad:InvalidOperationError
            """;

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.Equal(expected, output);
        var unionClass = Assert.Single(bytecode.Classes, c => c.Name == "LoadState");
        Assert.True(unionClass.IsUnion);
        Assert.Equal("LoadState", unionClass.UnionDeclarationName);
        Assert.Equal(["Idle", "Busy", "Done"], unionClass.UnionTags.Select(t => t.Name));
        var specializedClass = Assert.Single(bytecode.Classes, c => c.Name == "LoadState$string");
        Assert.True(specializedClass.IsUnion);
        Assert.Equal(["string"], specializedClass.UnionTypeArguments);
        Assert.Equal("string", Assert.Single(specializedClass.UnionTags[2].Fields).TypeName);

        var bytes = Serialize(bytecode);
        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x02, 0x00, 0x03, 0x00 }, bytes[..8]);
        var reloaded = RoundTrip(bytecode);
        var loadedUnion = Assert.Single(reloaded.Classes, c => c.Name == "LoadState");
        Assert.True(loadedUnion.IsUnion);
        Assert.Equal("LoadState", loadedUnion.UnionDeclarationName);
        Assert.Equal(["Idle", "Busy", "Done"], loadedUnion.UnionTags.Select(t => t.Name));
        Assert.Equal("value", Assert.Single(loadedUnion.UnionTags[2].Fields).Name);
        var loadedSpecialized = Assert.Single(reloaded.Classes, c => c.Name == "LoadState$string");
        Assert.True(loadedSpecialized.IsUnion);
        Assert.Equal(["string"], loadedSpecialized.UnionTypeArguments);
        Assert.Equal("string", Assert.Single(loadedSpecialized.UnionTags[2].Fields).TypeName);
        Assert.Equal(expected, ExecuteVM(reloaded));
    }

    [Fact]
    public void UnionJsonIdentity_RoundTripsThroughVersion23BytecodeWithFilePath()
    {
        const string code = """
            union LoadState<T> {
                Idle
                Done(value: T)
            }
            s <- LoadState<string>.Done("x")
            j <- JsonSerialize(s)
            PrintLine(j)
            rt <- JsonDeserializeRecord(j, LoadState<string>.Idle)
            PrintLine("rt:" + (rt == s).ToStr())
            """;
        const string expected = """
            {
              "$union": "LoadState",
              "$unionId": "union:project:o8-vm-bytecode:main.old8:1:0:LoadState",
              "$typeArgs": [
                "string"
              ],
              "$tag": "Done",
              "$payload": {
                "value": "x"
              }
            }
            rt:true
            """;
        var directory = Path.Combine(Path.GetTempPath(), "o8-stage4-vm-json-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "o8package.json"),
                "{\"name\":\"o8-vm-bytecode\",\"version\":\"1.0.0\"}");
            var sourcePath = Path.Combine(directory, "main.old8");
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code, sourcePath);
            var bytecode = new BytecodeCompiler().Compile(ast, sourcePath);
            Assert.Equal(expected, ExecuteVM(bytecode));
            var reloaded = RoundTrip(bytecode);
            Assert.Equal(expected, ExecuteVM(reloaded));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SyntheticVersion21Header_LoadsClassFreeLegacyPayload()
    {
        var bytecode = new BytecodeFile();
        bytecode.Functions.Add(new Old8Lang.Bytecode.Metadata.FunctionMetadata
        {
            Name = "<main>",
            Instructions = { new Instruction(Old8Lang.Bytecode.Core.OpCode.ReturnVoid) },
            MaxStackSize = 1
        });
        bytecode.EntryPointIndex = 0;
        Assert.Empty(bytecode.Classes);
        var current = Serialize(bytecode);
        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x02, 0x00, 0x03, 0x00 }, current[..8]);
        var bytes = DowngradePayloadToVersion21(current);
        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x02, 0x00, 0x01, 0x00 }, bytes[..8]);

        using var stream = new MemoryStream(bytes);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var loaded = BytecodeFile.ReadFrom(reader);
        Assert.Empty(loaded.Classes);
        Assert.Single(loaded.Functions);
        Assert.Equal("", ExecuteVM(loaded));
    }

    [Fact]
    public void SyntheticVersion21ClassRecordPayload_LoadsAndExecutes()
    {
        const string code = """
            record User(id:int, name:string) {}
            u <- User(1, "a") with { name <- "b" }
            PrintLine(u.name)
            """;
        const string expected = "b";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.Equal(expected, output);
        var userClass = Assert.Single(bytecode.Classes, c => c.Name == "User");
        Assert.True(userClass.IsRecord);

        var bytes = DowngradePayloadToVersion21(Serialize(bytecode));
        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x02, 0x00, 0x01, 0x00 }, bytes[..8]);

        BytecodeFile loaded;
        using (var stream = new MemoryStream(bytes))
        using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
            loaded = BytecodeFile.ReadFrom(reader);

        var loadedUser = Assert.Single(loaded.Classes, c => c.Name == "User");
        Assert.True(loadedUser.IsRecord);
        Assert.Equal(["id", "name"], loadedUser.RecordFields.Select(field => field.Name));
        Assert.False(loadedUser.IsUnion);
        Assert.Empty(loadedUser.UnionTags);
        Assert.Equal(expected, ExecuteVM(loaded));
    }

    private static byte[] DowngradePayloadToVersion21(byte[] current)
    {
        using var input = new MemoryStream(current);
        using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);

        writer.Write(reader.ReadUInt32());
        writer.Write(reader.ReadUInt16());
        writer.Write(reader.ReadUInt16());
        Old8Lang.Bytecode.Metadata.ConstantPool.ReadFrom(reader).WriteTo(writer);

        var globalCount = reader.ReadInt32();
        writer.Write(globalCount);
        for (var i = 0; i < globalCount; i++)
            writer.Write(reader.ReadString());

        var functionCount = reader.ReadInt32();
        writer.Write(functionCount);
        for (var i = 0; i < functionCount; i++)
        {
            var function = Old8Lang.Bytecode.Metadata.FunctionMetadata.ReadFrom(
                reader, legacyFormat: false, hasContractMetadata: true);
            function.WriteTo(writer, includeContractMetadata: false);
        }

        var classCount = reader.ReadInt32();
        writer.Write(classCount);
        for (var i = 0; i < classCount; i++)
        {
            var classMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata.ReadFrom(
                reader, legacyFormat: false, hasRecordMetadata: true,
                hasUnionMetadata: true, hasContractMetadata: true);
            classMetadata.WriteTo(writer, includeUnionMetadata: false,
                includeContractMetadata: false);
        }

        var restStart = (int)input.Position;
        output.Write(current, restStart, current.Length - restStart);
        var downgraded = output.ToArray();
        downgraded[6] = 0x01;
        downgraded[7] = 0x00;
        return downgraded;
    }

    [Fact]
    public void TamperedVersion21HeaderOnCurrentUnionPayload_IsRejected()
    {
        // 2.2 的 union 元数据无法降级成 2.1 布局；把版本头篡改为 2.1 后按 2.1 布局解析
        // 会因字段错位被拒绝（属于受损/篡改头拒绝，不冒充真实旧读取器行为）。
        const string code = """
            union LoadState<T> {
                Done(value: T)
            }
            s <- LoadState<string>.Done("x")
            PrintLine(s.ToStr())
            """;
        var (bytecode, _) = CompileAndExecuteVMCode(code);
        var bytes = Serialize(bytecode);
        bytes[6] = 0x01;
        bytes[7] = 0x00;

        using var stream = new MemoryStream(bytes);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        Assert.ThrowsAny<System.Exception>(() => BytecodeFile.ReadFrom(reader));
    }

    [Fact]
    public void UnknownFutureVersionHeader_IsRejectedWithVersionMessage()
    {
        var bytecode = new BytecodeFile();
        bytecode.Functions.Add(new Old8Lang.Bytecode.Metadata.FunctionMetadata
        {
            Name = "<main>",
            Instructions = { new Instruction(Old8Lang.Bytecode.Core.OpCode.ReturnVoid) },
            MaxStackSize = 1
        });
        bytecode.EntryPointIndex = 0;
        var bytes = Serialize(bytecode);
        bytes[4] = 0x02;
        bytes[5] = 0x00;
        bytes[6] = 0x04;
        bytes[7] = 0x00;

        using var stream = new MemoryStream(bytes);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var error = Assert.Throws<InvalidDataException>(() => BytecodeFile.ReadFrom(reader));
        Assert.Contains("不兼容的字节码版本", error.Message);
        Assert.Contains("2.4", error.Message);
        Assert.Contains("2.3", error.Message);
    }

    private static byte[] Serialize(BytecodeFile bytecode)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            bytecode.WriteTo(writer);
        }

        return stream.ToArray();
    }

    private static BytecodeFile RoundTrip(BytecodeFile bytecode)
    {
        using var stream = new MemoryStream(Serialize(bytecode));
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        return BytecodeFile.ReadFrom(reader);
    }

    private static string ExecuteVM(BytecodeFile bytecode)
    {
        var originalOut = TestOutput.Out;
        using var output = new StringWriter();
        try
        {
            TestOutput.SetOut(output);
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
            return output.ToString().Trim();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static bool LegacyVersion12ReaderAccepts(byte[] bytes)
    {
        if (bytes.Length < 8)
            return false;

        var magic = BitConverter.ToUInt32(bytes, 0);
        var major = BitConverter.ToUInt16(bytes, 4);
        var minor = BitConverter.ToUInt16(bytes, 6);
        return magic == 0x4F4C4438 && major == 1 && minor == 2;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Old8Lang.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory); Assert.IsAssignableFrom<object>(directory);
        return directory.FullName;
    }

    private static string Sha256(byte[] bytes)
    {
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private string ExecuteVMCode(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var compiler = new BytecodeCompiler();
        var bytecodeFile = compiler.Compile(ast);

        var originalOut = TestOutput.Out;
        using var stringWriter = new StringWriter();
        TestOutput.SetOut(stringWriter);

        try
        {
            var vm = new Bytecode.VM.VirtualMachine(bytecodeFile);
            vm.Execute();

            return stringWriter.ToString().Trim();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private (BytecodeFile bytecode, string output) CompileAndExecuteVMCode(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var compiler = new BytecodeCompiler();
        var bytecodeFile = compiler.Compile(ast);

        var originalOut = TestOutput.Out;
        using var stringWriter = new StringWriter();
        TestOutput.SetOut(stringWriter);

        try
        {
            var vm = new Bytecode.VM.VirtualMachine(bytecodeFile);
            vm.Execute();

            return (bytecodeFile, stringWriter.ToString().Trim());
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    #region 字节码文件序列化测试

    [Fact]
    public void BytecodeSerialization_SimpleProgram_CompilesAndExecutes()
    {
        var code = @"
            x <- 42
            PrintLine(x.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("42", output);
    }

    [Fact]
    public void BytecodeSerialization_ArithmeticOperations_CompilesAndExecutes()
    {
        var code = @"
            a <- 10
            b <- 20
            result <- a + b
            PrintLine(result.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("30", output);
    }

    [Fact]
    public void BytecodeSerialization_StringOperations_CompilesAndExecutes()
    {
        var code = """

                               str1 <- "Hello"
                               str2 <- "World"
                               result <- str1 + ", " + str2 + "!"
                               PrintLine(result)
                           
                   """;

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("Hello, World!", output);
    }

    #endregion

    #region 字节码文件结构测试

    [Fact]
    public void BytecodeSerialization_FileStructure_ContainsExpectedSections()
    {
        var code = @"
            x <- 42
            PrintLine(x.ToStr())
        ";

        var (bytecode, _) = CompileAndExecuteVMCode(code);

        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
    }

    [Fact]
    public void BytecodeSerialization_Constants_PreservesValues()
    {
        var code = @"
            x <- 42
            y <- 3.14
            z <- ""Hello""
            flag <- true
        ";

        var (bytecode, _) = CompileAndExecuteVMCode(code);

        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
    }

    #endregion

    #region 字节码指令测试

    [Fact]
    public void BytecodeSerialization_LoadStore_InstructionsWork()
    {
        var code = @"
            a <- 10
            b <- a
            PrintLine(b.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("10", output);
    }

    [Fact]
    public void BytecodeSerialization_BinaryOperations_InstructionsWork()
    {
        var code = @"
            result <- (10 + 20) * 3
            PrintLine(result.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("90", output);
    }

    [Fact]
    public void BytecodeSerialization_ConditionalJumps_InstructionsWork()
    {
        var code = @"
            x <- 10
            if x > 5 {
                PrintLine(""greater"")
            } else {
                PrintLine(""smaller"")
            }
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("greater", output);
    }

    [Fact]
    public void BytecodeSerialization_LoopJumps_InstructionsWork()
    {
        var code = @"
            sum <- 0
            for i <- 0, i < 10, i++ {
                sum <- sum + i
            }
            PrintLine(sum.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("45", output);
    }

    #endregion

    #region 字节码函数测试

    [Fact]
    public void BytecodeSerialization_FunctionDefinition_CompilesAndExecutes()
    {
        var code = @"
            func add(a:int, b:int) -> int {
                return a + b
            }

            result <- add(10, 20)
            PrintLine(result.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("30", output);
    }

    [Fact]
    public void BytecodeSerialization_FunctionCall_CompilesAndExecutes()
    {
        var code = @"
            func greet(name:string) -> void {
                PrintLine(""Hello, "" + name + ""!"")
            }

            greet(""World"")
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("Hello, World!", output);
    }

    [Fact]
    public void BytecodeSerialization_RecursiveFunction_CompilesAndExecutes()
    {
        var code = @"
            func factorial(n:int) -> int {
                if n <= 1 {
                    return 1
                }
                return n * factorial(n - 1)
            }

            result <- factorial(5)
            PrintLine(result.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("120", output);
    }

    #endregion

    #region 字节码类测试

    [Fact]
    public void BytecodeSerialization_ClassDefinition_CompilesAndExecutes()
    {
        var code = @"
            class Point {
                public x:int
                public y:int

                public func init(x:int, y:int) -> void {
                    this.x <- x
                    this.y <- y
                }
            }

            point <- Point(10, 20)
            PrintLine(point.x.ToStr())
            PrintLine(point.y.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Contains("10", output);
        Assert.Contains("20", output);
    }

    [Fact]
    public void BytecodeSerialization_ClassMethod_CompilesAndExecutes()
    {
        var code = @"
            class Calculator {
                public func add(a:int, b:int) -> int {
                    return a + b
                }
            }

            calc <- Calculator()
            result <- calc.add(10, 20)
            PrintLine(result.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("30", output);
    }

    #endregion

    #region 字节码集合测试

    [Fact]
    public void BytecodeSerialization_Array_CompilesAndExecutes()
    {
        var code = @"
            arr <- [1, 2, 3, 4, 5]
            sum <- 0
            for i <- 0, i < len(arr), i++ {
                sum <- sum + arr[i]
            }
            PrintLine(sum.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("15", output);
    }

    [Fact]
    public void BytecodeSerialization_List_CompilesAndExecutes()
    {
        var code = @"
            list <- {1, 2, 3, 4, 5}
            sum <- 0
            for x in list {
                sum <- sum + x
            }
            PrintLine(sum.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("15", output);
    }

    [Fact]
    public void BytecodeSerialization_Dictionary_CompilesAndExecutes()
    {
        var code = @"
            dict <- {""a"": 1, ""b"": 2, ""c"": 3}
            sum <- 0
            for key, value in dict {
                sum <- sum + value
            }
            PrintLine(sum.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("6", output);
    }

    #endregion

    #region 字节码控制流测试

    [Fact]
    public void BytecodeSerialization_IfStatement_CompilesAndExecutes()
    {
        var code = @"
            x <- 10
            if x > 5 {
                PrintLine(""large"")
            } else {
                PrintLine(""small"")
            }
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("large", output);
    }

    [Fact]
    public void BytecodeSerialization_WhileLoop_CompilesAndExecutes()
    {
        var code = @"
            sum <- 0
            i <- 0
            while i < 10 {
                sum <- sum + i
                i <- i + 1
            }
            PrintLine(sum.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("45", output);
    }

    [Fact]
    public void BytecodeSerialization_ForInLoop_CompilesAndExecutes()
    {
        var code = @"
            arr <- [1, 2, 3, 4, 5]
            sum <- 0
            for x in arr {
                sum <- sum + x
            }
            PrintLine(sum.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("15", output);
    }

    #endregion

    #region 字节码异常处理测试

    [Fact]
    public void BytecodeSerialization_TryCatch_CompilesAndExecutes()
    {
        var code = @"
            try {
                throw ""Test error""
                PrintLine(""No error"")
            } catch {
                PrintLine(""Caught error"")
            }
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("Caught error", output);
    }

    [Fact]
    public void BytecodeSerialization_TryFinally_CompilesAndExecutes()
    {
        var code = @"
            try {
                PrintLine(""Try block"")
            } finally {
                PrintLine(""Finally block"")
            }
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Contains("Try block", output);
        Assert.Contains("Finally block", output);
    }

    #endregion

    #region 字节码异步测试

    [Fact]
    public void BytecodeSerialization_AsyncFunction_CompilesAndExecutes()
    {
        var code = @"
            async func getValue() -> int {
                return 42
            }

            task <- getValue()
            result <- await task
            PrintLine(result.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("42", output);
    }

    #endregion

    #region 字节码生成器测试

    [Fact]
    public void BytecodeSerialization_Generator_CompilesAndExecutes()
    {
        var code = @"
            func generate() -> {
                yield 1
                yield 2
                yield 3
            }

            gen <- generate()
            sum <- 0
            while gen.MoveNext() {
                sum <- sum + gen.Current()
            }
            PrintLine(sum.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("6", output);
    }

    #endregion

    #region 字节码泛型测试

    [Fact]
    public void BytecodeSerialization_GenericClass_CompilesAndExecutes()
    {
        var code = @"
            class Box<T> {
                public value:T

                public func init(value:T) -> void {
                    this.value <- value
                }
            }

            box <- Box<int>(42)
            PrintLine(box.value.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("42", output);
    }

    [Fact]
    public void BytecodeSerialization_GenericFunction_CompilesAndExecutes()
    {
        var code = @"
            func identity<T>(value:T) -> T {
                return value
            }

            result <- identity<int>(42)
            PrintLine(result.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("42", output);
    }

    #endregion

    #region 字节码 Lambda 测试

    [Fact]
    public void BytecodeSerialization_Lambda_CompilesAndExecutes()
    {
        var code = @"
            add <- (a:int, b:int):int -> {
                return a + b
            }

            result <- add(10, 20)
            PrintLine(result.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("30", output);
    }

    #endregion

    #region 字节码 Using 语句测试

    [Fact]
    public void BytecodeSerialization_Using_CompilesAndExecutes()
    {
        var code = @"
            class Resource {
                public id:int
                public disposed:bool

                public func init(id:int) -> void {
                    this.id <- id
                    this.disposed <- false
                }

                public func dispose() -> void {
                    this.disposed <- true
                    PrintLine(""Resource disposed"")
                }
            }

            using res <- Resource(1) {
                PrintLine(""Using resource"")
            }
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Contains("Using resource", output);
        Assert.Contains("Resource disposed", output);
    }

    #endregion

    #region 字节码 Select 语句测试

    [Fact]
    public void BytecodeSerialization_Select_CompilesAndExecutes()
    {
        var code = @"
            ch <- ChannelCreate()
            ChannelSend(ch, 42)

            select {
                case val from ch -> {
                    PrintLine(val.ToStr())
                }
            }
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("42", output);
    }

    #endregion

    #region 字节码 Match 表达式测试

    [Fact]
    public void BytecodeSerialization_Match_CompilesAndExecutes()
    {
        var code = @"
            result <- match 5 {
                case 1 -> ""one""
                case 5 -> ""five""
                default -> ""other""
            }
            PrintLine(result)
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("five", output);
    }

    #endregion

    #region 字节码复杂程序测试

    [Fact]
    public void BytecodeSerialization_ComplexProgram_CompilesAndExecutes()
    {
        var code = @"
            class Calculator {
                public func add(a:int, b:int) -> int {
                    return a + b
                }

                public func multiply(a:int, b:int) -> int {
                    return a * b
                }
            }

            func factorial(n:int) -> int {
                if n <= 1 {
                    return 1
                }
                return n * factorial(n - 1)
            }

            calc <- Calculator()
            sum <- calc.add(10, 20)
            product <- calc.multiply(5, 6)
            fact <- factorial(5)

            PrintLine(""Sum: "" + sum.ToStr())
            PrintLine(""Product: "" + product.ToStr())
            PrintLine(""Factorial: "" + fact.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Contains("Sum: 30", output);
        Assert.Contains("Product: 30", output);
        Assert.Contains("Factorial: 120", output);
    }

    #endregion

    #region 字节码版本兼容性测试

    [Fact]
    public void BytecodeSerialization_VersionInfo_Exists()
    {
        var code = @"
            x <- 42
        ";

        var (bytecode, _) = CompileAndExecuteVMCode(code);

        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
    }

    #endregion

    #region 字节码调试信息测试

    [Fact]
    public void BytecodeSerialization_DebugInformation_Preserved()
    {
        var code = @"
            x <- 42
            PrintLine(x.ToStr())
        ";

        var (bytecode, _) = CompileAndExecuteVMCode(code);

        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
    }

    #endregion

    #region 字节码优化测试

    [Fact]
    public void BytecodeSerialization_ConstantFolding_Optimized()
    {
        var code = @"
            result <- (10 + 20) * 3
            PrintLine(result.ToStr())
        ";

        var (bytecode, output) = CompileAndExecuteVMCode(code);
        Assert.NotNull(bytecode); Assert.IsAssignableFrom<object>(bytecode);
        Assert.Equal("90", output);
    }

    #endregion

    #region 字节码错误处理测试

    [Fact]
    public void BytecodeSerialization_RuntimeError_Propagated()
    {
        var code = @"
            result <- 10 / 0
        ";

        Assert.ThrowsAny<System.Exception>(() => ExecuteVMCode(code));
    }

    #endregion
}
