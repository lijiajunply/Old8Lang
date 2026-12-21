using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;
using Old8Lang.Hosting;
using Old8Lang.Modules.Abstractions;

namespace Old8Lang.Tests.Conformance.Language.AsyncGenerators;

public class InteropNullContractTests
{
    public sealed class NativeCapture(string? value)
    {
        public string? Value { get; } = value;
        public bool IsNull() => Value is null;
    }

    private static bool NativeNullArguments(string? text, int? number) => text is null && number is null;

    [Fact]
    public void ListToObjectsPreservesNullElementsAndTheirPositions()
    {
        List<LangValueType> values = [NullLangValue.Instance, IntLangValue.Create(42), NullLangValue.Instance];
        Assert.Equal(new object?[] { null, 42, null }, Apis.ListToObjects(values));
        Assert.Empty(Apis.ListToObjects(null));
        Assert.Throws<ArgumentException>(() => Apis.ListToObjects([IntLangValue.Create(1), null!]));
    }

    [Fact]
    public void ListAndArrayInteropRoundTripPreservesNulls()
    {
        List<object?> input = [null, 42, null];
        var list = new ListLangValue(input);
        var array = new ArrayLangValue(input);
        Assert.Equal(input, Assert.IsType<List<object?>>(LangValueType.ValueToObj(list)));
        Assert.Equal(input, Assert.IsType<object?[]>(LangValueType.ValueToObj(array)));
        Assert.Equal(input, Assert.IsType<List<object?>>(LangValueType.ValueToObj(LangValueType.ObjToValue(input))));
        Assert.Equal(input, Assert.IsType<object?[]>(LangValueType.ValueToObj(LangValueType.ObjToValue(input.ToArray()))));
        Assert.Equal("null", NullLangValue.Instance.ToString());
    }

    [Fact]
    public void DictionaryInteropPreservesNullValues()
    {
        var dictionary = new DictionaryLangValue();
        dictionary.Value.Add((StringLangValue.Create("key"), NullLangValue.Instance));
        var converted = Assert.IsType<Dictionary<object, object?>>(LangValueType.ValueToObj(dictionary));
        Assert.True(converted.ContainsKey("key"));
        Assert.Null(converted["key"]);
    }

    public static bool AcceptNullableIntegers(int?[] values) =>
        values.Length == 3 && values[0] is null && values[1] == 42 && values[2] is null;

    public static bool AcceptNullableStrings(string?[] values) =>
        values.Length == 3 && values[0] is null && values[1] == "value" && values[2] is null;

    public static bool AcceptIntegers(int[] values) => values.Length == 1;

    [Fact]
    public void NativeMethod_ArrayArgumentsPreserveNullElements()
    {
        var manager = new VariateManager();
        var ints = new ListLangValue(new List<LangValueType> { NullLangValue.Instance, IntLangValue.Create(42), NullLangValue.Instance });
        var strings = new ListLangValue(new List<LangValueType> { NullLangValue.Instance, StringLangValue.Create("value"), NullLangValue.Instance });
        var intMethod = new FuncLangValue("ints", typeof(InteropNullContractTests).GetMethod(nameof(AcceptNullableIntegers))!);
        var stringMethod = new FuncLangValue("strings", typeof(InteropNullContractTests).GetMethod(nameof(AcceptNullableStrings))!);
        Assert.True(Assert.IsType<BoolLangValue>(intMethod.Run(manager, [ints])).Value);
        Assert.True(Assert.IsType<BoolLangValue>(stringMethod.Run(manager, [strings])).Value);
    }

    [Fact]
    public void NativeMethod_NullCannotBecomeNonNullableArrayElement()
    {
        var manager = new VariateManager();
        var values = new ListLangValue(new List<LangValueType> { NullLangValue.Instance });
        var method = new FuncLangValue("ints", typeof(InteropNullContractTests).GetMethod(nameof(AcceptIntegers))!);
        Assert.Throws<InvalidCastException>(() => method.Run(manager, [values]));
    }

    [Fact]
    public void NativeDelegateAndConstructor_ReceiveNullArguments()
    {
        var manager = new VariateManager();
        Func<string?, int?, bool> callback = NativeNullArguments;
        var function = new NativeDelegateFuncLangValue("callback", callback);
        Assert.True(Assert.IsType<BoolLangValue>(function.Run(manager, [NullLangValue.Instance, NullLangValue.Instance])).Value);

        var holder = new NativeAnyLangValue(new NativeCapture("initial"));
        holder.New([.. Apis.ListToObjects([NullLangValue.Instance])]);
        Assert.Null(Assert.IsType<NativeCapture>(holder.GetNativeObject()).Value);
    }

    [Theory]
    [InlineData("interpreter")]
    [InlineData("il")]
    [InlineData("vm")]
    public void ModuleNativeConstructor_ReceivesLanguageNull(string mode)
    {
        const string code = """
            import "NullInterop"
            value <- NullInterop.NativeCapture(null)
            Assert.True(value.IsNull())
            """;
        var builder = new Old8HostBuilder();
        builder.Register(new StandardLibraryModuleDescriptor("NullInterop", typeof(NativeCapture).Assembly.GetName().Name!,
            [StandardLibraryTypeExport.NormalClass(typeof(NativeCapture))]));
        var host = builder.Build();
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(code);
        switch (mode)
        {
            case "interpreter": ast.Run(interpreter.Manager); break;
            case "il": Old8Lang.Compiler.Compiler.Compile(ast, "null-interop", interpreter)(); break;
            case "vm": host.CreateVirtualMachine(host.CreateBytecodeCompiler().Compile(ast)).Execute(); break;
            default: throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }
}
