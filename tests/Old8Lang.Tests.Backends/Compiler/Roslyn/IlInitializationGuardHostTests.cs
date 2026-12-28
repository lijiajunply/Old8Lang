using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Tests.Backends.Compiler.Roslyn;

/// <summary>
/// 宿主对真实编译出的实例直接使用公开的初始化守卫：无论类是否声明 init 访问器、特化是否开启，结果都必须相同。
/// 只使用公开接口，以便同一文件也能对照旧源码运行。
/// </summary>
public class IlInitializationGuardHostTests
{
    private const string Declarations = """
        import "./shapes.old8" as shapes
        import { Entity, Shape } from "./parents.old8"
        class Plain { public x:int <- 0 }
        class PlainChild : Plain { public y:int <- 1 }
        class Tracked { public id:int { get; init; } }
        class TrackedChild : Tracked { public x:int <- 1 }
        class LateTracked : Plain { public id:int { get; init; } }
        mixin Stamp { public id:int { get; init; } }
        class Stamped : Stamp { public x:int <- 0 }
        class Box { public x:int <- 1 }
        class ImportedPlain : Shape { public y:int <- 1 }
        class ImportedTracked : Entity { public x:int <- 1 }
        record Pair(a:int, b:int) {}
        union State {
            Idle
            Done(n:int)
        }
        """;

    private static readonly string[] Expressions =
    [
        "Plain()", "PlainChild()", "Pair(1, 2)", "State.Done(1)", "Box()", "shapes.make()", "ImportedPlain()",
        "Tracked()", "TrackedChild()", "LateTracked()", "Stamped()", "ImportedTracked()"
    ];

    public static TheoryData<string, bool> Instances() => Rows(Expressions);

    /// <summary>含可写字段 x 的类，供对象初始化器使用。</summary>
    public static TheoryData<string, bool> Initializable() =>
        Rows(["Plain()", "PlainChild()", "Box()", "shapes.make()", "TrackedChild()", "LateTracked()", "Stamped()"]);

    [Theory]
    [MemberData(nameof(Instances))]
    public void Guard_TracksEachCompiledInstance(string expression, bool typedLowering)
    {
        var (first, second) = Create(expression, typedLowering);
        AssertClosed(first);

        PropertyInitGuard.Begin(first);
        PropertyInitGuard.Begin(first);
        AssertClosed(second);
        PropertyInitGuard.End(first);
        AssertOpen(first);
        PropertyInitGuard.End(first);
        AssertClosed(first);

        // 多余的 End 不得使深度变为负数，否则下一次 Begin 会失效。
        PropertyInitGuard.End(first);
        AssertClosed(first);
        PropertyInitGuard.Begin(first);
        AssertOpen(first);
        PropertyInitGuard.End(first);
        AssertClosed(first);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Guard_DistinguishesEqualRecordsAndClones(bool typedLowering)
    {
        var (first, second) = Create("Pair(1, 2)", typedLowering);
        Assert.Equal<object>(first, second);

        PropertyInitGuard.Begin(first);
        var clone = first.CloneRecord();
        Assert.Equal<object>(first, clone);
        AssertClosed(second);
        AssertClosed(clone);

        PropertyInitGuard.Begin(clone);
        PropertyInitGuard.End(first);
        AssertClosed(first);
        AssertOpen(clone);
        PropertyInitGuard.End(clone);
        AssertClosed(clone);
    }

    [Theory]
    [MemberData(nameof(Initializable))]
    public void ObjectInitializer_ExposesOpenGuardToValueFactories(string expression, bool typedLowering)
    {
        var (target, other) = Create(expression, typedLowering);
        var position = new SourcePosition();
        var failure = new InvalidOperationException("boom");
        List<bool> observed = [];
        void Observe() => observed.Add(PropertyInitGuard.IsInitializing(target));

        IlObjectInitializerIntrinsics.Apply(target, ["x"],
        [
            () =>
            {
                Observe();
                AssertClosed(other);
                IlObjectInitializerIntrinsics.Apply(target, ["x"], [() => { Observe(); return 2; }], position);
                Observe();
                Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
                {
                    IlObjectInitializerIntrinsics.Apply(target, ["x"],
                        [() => { Observe(); throw failure; }], position);
                }));
                Observe();
                return 3;
            }
        ], position);

        Assert.Equal(5, observed.Count);
        Assert.DoesNotContain(false, observed);
        Assert.Equal(3, Convert.ToInt32(target.GetField("x", position)));
        AssertClosed(target);

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
        {
            IlObjectInitializerIntrinsics.Apply(target, ["x"], [() => { Observe(); throw failure; }], position);
        }));
        Assert.True(observed[^1]);
        Assert.Equal(3, Convert.ToInt32(target.GetField("x", position)));
        AssertClosed(target);
    }

    /// <summary>不同实例可以并发进入守卫；同一实例的并发进入从来不是原子操作，这里不作要求。</summary>
    [Theory]
    [Trait("Category", "PerformanceSmoke")]
    [InlineData(true)]
    [InlineData(false)]
    public void Guard_KeepsConcurrentInstancesIndependent(bool typedLowering)
    {
        var (first, _) = Create("Pair(1, 2)", typedLowering);
        var targets = Enumerable.Range(0, 64).Select(_ => first.CloneRecord()).ToArray();
        var mismatches = 0;

        Parallel.ForEach(targets, target =>
        {
            for (var i = 0; i < 500; i++)
            {
                PropertyInitGuard.Begin(target);
                PropertyInitGuard.Begin(target);
                PropertyInitGuard.End(target);
                if (!PropertyInitGuard.IsInitializing(target)) Interlocked.Increment(ref mismatches);
                PropertyInitGuard.End(target);
                if (PropertyInitGuard.IsInitializing(target)) Interlocked.Increment(ref mismatches);
            }
        });

        Assert.Equal(0, mismatches);
        AssertClosed(first);
    }

    private static TheoryData<string, bool> Rows(string[] expressions)
    {
        var data = new TheoryData<string, bool>();
        foreach (var expression in expressions)
        foreach (var typedLowering in (bool[])[true, false])
            data.Add(expression, typedLowering);
        return data;
    }

    private static void AssertOpen(IlClassInstance instance)
    {
        Assert.True(PropertyInitGuard.IsInitializing(instance));
        PropertyInitGuard.EnsureInitializing(instance, "x");
    }

    private static void AssertClosed(IlClassInstance instance)
    {
        Assert.False(PropertyInitGuard.IsInitializing(instance));
        Assert.Throws<InvalidOperationError>(() => PropertyInitGuard.EnsureInitializing(instance, "x"));
    }

    /// <summary>编译并执行一次程序，从导出的全局变量取得同一表达式构造的两个实例。</summary>
    private static (IlClassInstance First, IlClassInstance Second) Create(string expression, bool typedLowering)
    {
        var directory = Directory.CreateTempSubdirectory("o8-guard-");
        try
        {
            // 与主模块的 Box 同名，用来确认名称遮蔽不会混淆两个类。
            File.WriteAllText(Path.Combine(directory.FullName, "shapes.old8"), """
                class Box { public x:int <- 5 }
                func make():object { return Box() }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "parents.old8"), """
                class Shape { public x:int <- 0 }
                class Entity { public id:int { get; init; } }
                """);
            var path = Path.Combine(directory.FullName, "main.old8");
            var source = $"{Declarations}\nfirst <- {expression}\nsecond <- {expression}\n";
            File.WriteAllText(path, source);

            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(source, path), path, interpreter,
                new CompilationOptions(UseDiskCache: false, EnableTypedLowering: typedLowering))();
            return (Exported(interpreter, "first"), Exported(interpreter, "second"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static IlClassInstance Exported(LangInterpreter interpreter, string name) =>
        Assert.IsAssignableFrom<IlClassInstance>(
            Assert.IsType<NativeAnyLangValue>(interpreter.Manager.GetValue(new LangId(name))).GetNativeObject());
}
