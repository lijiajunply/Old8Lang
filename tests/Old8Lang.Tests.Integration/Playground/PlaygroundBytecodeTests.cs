using System.Text;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Frontend;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

[Collection("Sequential")]
public class PlaygroundBytecodeTests
{
    private static byte[] Serialize(BytecodeFile bytecode)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            bytecode.WriteTo(writer);
        }

        return stream.ToArray();
    }

    private static BytecodeFile MinimalMain(params Instruction[] instructions)
    {
        var file = new BytecodeFile { EntryPointIndex = 0 };
        var main = new FunctionMetadata
        {
            Name = "<main>",
            LocalCount = 0,
            MaxStackSize = 4,
            Instructions = [.. instructions]
        };
        file.Functions.Add(main);
        return file;
    }

    private static async Task<PlaygroundResult> RunBytesAsync(byte[] bytes)
    {
        var result = await new PlaygroundRunner().RunBytecodeAsync(bytes, "", _ => { });
        return result;
    }

    [Fact]
    public async Task ValidCompiledO8c_RunsAndSupportsAsync()
    {
        const string source = """
            async func compute(x:int):int {
                await Task.Delay(5)
                return x + 1
            }
            PrintLine(await compute(41))
            """;
        var ast = SourceParser.Parse(source);
        var bytecode = new BytecodeCompiler(PlaygroundModules.CreateCatalog()).Compile(ast);
        var bytes = Serialize(bytecode);

        var output = new StringBuilder();
        var result = await new PlaygroundRunner().RunBytecodeAsync(bytes, "", text => output.Append(text));
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("42\n", output.ToString());
    }

    [Fact]
    public async Task CorruptOrEmptyBytes_AreRejectedWithInvalidBytecode()
    {
        foreach (var bytes in new[] { [], Encoding.UTF8.GetBytes("not bytecode") })
        {
            var result = await RunBytesAsync(bytes);
            Assert.Equal(PlaygroundStatus.Rejected, result.Status);
            Assert.Equal(PlaygroundErrorCodes.InvalidBytecode, Assert.Single(result.Diagnostics).Code);
        }
    }

    [Fact]
    public async Task OversizeBytes_AreRejected()
    {
        var bytes = new byte[BytecodeReadOptions.BrowserStrict.MaxFileBytes + 1];
        var result = await RunBytesAsync(bytes);
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(PlaygroundErrorCodes.InvalidBytecode, Assert.Single(result.Diagnostics).Code);
    }

    [Theory]
    [InlineData(OpCode.LoadConst, 999)]
    [InlineData(OpCode.Jump, 999)]
    [InlineData(OpCode.LoadLocal, 99)]
    [InlineData(OpCode.MakeFunction, 99)]
    public async Task InvalidOperandReferences_AreRejected(OpCode opCode, int operand)
    {
        var file = MinimalMain(new Instruction(opCode, operand));
        if (opCode == OpCode.MakeFunction)
        {
            // MakeFunction 需要返回后再结束，保证指令结构合法但函数索引越界。
            file.Functions[0].Instructions.Add(new Instruction(OpCode.LoadNull));
            file.Functions[0].Instructions.Add(new Instruction(OpCode.Return));
        }

        var result = await RunBytesAsync(Serialize(file));
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(PlaygroundErrorCodes.InvalidBytecode, result.Diagnostics[0].Code);
    }

    [Fact]
    public async Task UnknownOpcode_AndBadExceptionTable_AreRejected()
    {
        var unknown = MinimalMain(new Instruction((OpCode)250));
        Assert.Equal(PlaygroundErrorCodes.InvalidBytecode, (await RunBytesAsync(Serialize(unknown))).Diagnostics[0].Code);

        var badTable = MinimalMain(new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return));
        badTable.Functions[0].ExceptionTable.Add(new ExceptionTableEntry
        {
            TryStart = 0,
            TryEnd = 99,
            CatchStart = -1,
            CatchEnd = -1,
            FinallyStart = -1,
            FinallyEnd = -1,
            ExceptionType = "any"
        });
        Assert.Equal(PlaygroundErrorCodes.InvalidBytecode, (await RunBytesAsync(Serialize(badTable))).Diagnostics[0].Code);
    }

    [Fact]
    public async Task OversizeGlobalString_AndTooManyConstants_AreRejected()
    {
        var hugeString = MinimalMain(
            new Instruction(OpCode.LoadConst, 0),
            new Instruction(OpCode.Pop),
            new Instruction(OpCode.LoadNull),
            new Instruction(OpCode.Return));
        hugeString.ConstantPool.AddConstant(new string('x', BytecodeReadOptions.BrowserStrict.MaxStringBytes + 1));
        Assert.Equal(PlaygroundErrorCodes.InvalidBytecode, (await RunBytesAsync(Serialize(hugeString))).Diagnostics[0].Code);

        var manyConstants = MinimalMain(new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return));
        for (var i = 0; i <= BytecodeReadOptions.BrowserStrict.MaxConstantPoolEntries; i++)
            manyConstants.ConstantPool.AddConstant(i);
        Assert.Equal(PlaygroundErrorCodes.InvalidBytecode, (await RunBytesAsync(Serialize(manyConstants))).Diagnostics[0].Code);
    }

    [Fact]
    public async Task DeeplyNestedConstant_IsRejectedByRecursionLimit()
    {
        object nested = "leaf";
        for (var i = 0; i < BytecodeReadOptions.BrowserStrict.MaxRecursionDepth + 10; i++)
            nested = new object?[] { nested };
        var file = MinimalMain(new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return));
        file.ConstantPool.AddConstant(nested);
        Assert.Equal(PlaygroundErrorCodes.InvalidBytecode, (await RunBytesAsync(Serialize(file))).Diagnostics[0].Code);
    }

    [Fact]
    public async Task MaliciousClassMethodBody_IsScannedAndRejected()
    {
        var ast = SourceParser.Parse("""
            class Hidden {
                func m() {
                    return 1
                }
            }
            PrintLine("ok")
            """);
        var compiled = new BytecodeCompiler(PlaygroundModules.CreateCatalog()).Compile(ast);
        var method = compiled.Classes.Single().Methods.Single();
        method.Function.Instructions.Insert(0, new Instruction(OpCode.ThreadCreate));

        var result = await RunBytesAsync(Serialize(compiled));
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message == "浏览器中不支持线程");
    }

    [Fact]
    public async Task DisallowedDependency_InO8c_IsRejected()
    {
        var file = MinimalMain(new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return));
        file.Dependencies.Add(new ModuleDependency("OS"));
        var result = await RunBytesAsync(Serialize(file));
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(PlaygroundErrorCodes.Unsupported, Assert.Single(result.Diagnostics).Code);
    }

    [Theory]
    [InlineData(0x80)]
    [InlineData(0x81)]
    [InlineData(0x82)]
    [InlineData(0x83)]
    [InlineData(0x84)]
    [InlineData(0x85)]
    [InlineData(0x86)]
    [InlineData(0x87)]
    [InlineData(0x88)]
    [InlineData(0x89)]
    [InlineData(0x8A)]
    [InlineData(0x8B)]
    [InlineData(0x8C)]
    [InlineData(0x92)]
    public async Task ConcurrentAndBlockingOpcodes_AreRejected(int opcode)
    {
        var file = MinimalMain(new Instruction((OpCode)opcode));
        var result = await RunBytesAsync(Serialize(file));
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(PlaygroundErrorCodes.Unsupported, diagnostic.Code);
        Assert.True(diagnostic.Message is "浏览器中不支持线程" or "浏览器中不支持阻塞等待");
    }

    [Fact]
    public async Task NegativeEntryPointIndex_IsRejected()
    {
        var file = MinimalMain(new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return));
        file.EntryPointIndex = -1;
        var result = await RunBytesAsync(Serialize(file));
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(PlaygroundErrorCodes.InvalidBytecode, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public async Task ThreadVariableAssignment_IsRejected()
    {
        var ast = SourceParser.Parse("""
            Thread <- 1
            PrintLine("SHOULD_NOT_PRINT")
            """);
        var compiled = new BytecodeCompiler(PlaygroundModules.CreateCatalog()).Compile(ast);
        var result = await RunBytesAsync(Serialize(compiled));
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message == "浏览器中不支持线程");
    }

    [Fact]
    public async Task DuplicateSignatureDecoy_DoesNotHideBlockingCallInMaliciousBody()
    {
        var safeWait = new FunctionMetadata
        {
            Name = "Wait",
            Instructions = { new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return) }
        };
        var file = MinimalMain(new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return));
        file.ConstantPool.AddConstant(1);

        FunctionMetadata Duplicate(string name, params Instruction[] instructions)
        {
            var function = new FunctionMetadata
            {
                Name = name,
                Parameters = ["x"],
                ParameterTypes = ["int"],
                LocalCount = 1,
                MaxStackSize = 4,
                DeclarationPosition = new SourcePosition(2, 1)
            };
            function.Instructions.AddRange(instructions);
            return function;
        }

        file.Functions.Add(Duplicate("dup",
            new Instruction(OpCode.LoadConst, 0),
            new Instruction(OpCode.CallMethod, new object?[] { 1, "Wait" }),
            new Instruction(OpCode.Pop),
            new Instruction(OpCode.LoadNull),
            new Instruction(OpCode.Return)));
        file.Functions.Add(Duplicate("dup",
            new Instruction(OpCode.NewObject, "Flow"),
            new Instruction(OpCode.Pop),
            new Instruction(OpCode.LoadNull),
            new Instruction(OpCode.Return)));
        file.Classes.Add(new ClassMetadata
        {
            Name = "Flow",
            Methods = [new MethodMetadata { Name = "Wait", Function = safeWait }]
        });

        var result = await RunBytesAsync(Serialize(file));
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message == "浏览器中不支持阻塞等待");
    }

    [Fact]
    public async Task DuplicateSignatureFunctions_AllBodiesAreScanned()
    {
        var file = MinimalMain(new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return));
        FunctionMetadata Duplicate(params Instruction[] instructions)
        {
            var function = new FunctionMetadata
            {
                Name = "dup",
                Parameters = ["x"],
                ParameterTypes = ["int"],
                LocalCount = 1,
                MaxStackSize = 4,
                DeclarationPosition = new SourcePosition(3, 1)
            };
            function.Instructions.AddRange(instructions);
            return function;
        }

        file.Functions.Add(Duplicate(
            new Instruction(OpCode.LoadLocal, 0),
            new Instruction(OpCode.Return)));
        file.Functions.Add(Duplicate(
            new Instruction(OpCode.ThreadCreate),
            new Instruction(OpCode.Pop),
            new Instruction(OpCode.LoadNull),
            new Instruction(OpCode.Return)));

        var result = await RunBytesAsync(Serialize(file));
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message == "浏览器中不支持线程");
    }

    [Fact]
    public async Task ValidMinimalO8c_Runs()
    {
        var file = MinimalMain(new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return));
        var result = await RunBytesAsync(Serialize(file));
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
    }
}
