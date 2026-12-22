using System.Reflection;
using Old8Lang.AsyncGeneration;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Tests.Runtime.Diagnostics;

public class ErrorSharedModelTests
{
    private static readonly string[] BaseConstructibleTypes =
    [
        "RuntimeError", "ValueError", "TypeError", "IndexError", "KeyError", "ZeroDivisionError",
        "OverflowError", "ArgumentError", "NameError", "AttributeError", "NullReferenceError",
        "InvalidOperationError", "NotImplementedError", "AssertionError", "ImportError", "IOError",
        "FileNotFoundError", "PermissionError", "NetworkError", "ConnectionError", "TimeoutError",
        "ConfigurationError", "StateError", "OperationCancelledError", "AggregateError"
    ];

    [Fact]
    public void ConstructibleWhitelist_AndDescriptors_AreStable()
    {
        var constructible = LangErrorTypes.All.Where(d => d.Constructible).Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        var expected = BaseConstructibleTypes.Append("HttpError").OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, constructible);

        Assert.False(LangErrorTypes.IsConstructible("Exception"));
        Assert.False(LangErrorTypes.IsConstructible("SemanticError"));
        Assert.True(LangErrorTypes.IsConstructible("AggregateError"));
        Assert.False(LangErrorTypes.IsConstructible("DuplicateNameError"));

        Assert.Equal("VALUE_ERROR", LangErrorTypes.GetDefaultCode("ValueError"));
        Assert.Equal("HTTP_ERROR", LangErrorTypes.GetDefaultCode("HttpError"));
        Assert.Equal("OPERATION_CANCELLED_ERROR", LangErrorTypes.GetDefaultCode("OperationCancelledError"));
        Assert.Equal("RuntimeError", LangErrorTypes.All.First(d => d.Name == "ValueError").Parent);
        Assert.Equal("SemanticError", LangErrorTypes.All.First(d => d.Name == "ArgumentError").Parent);
        Assert.Equal("RuntimeError", LangErrorTypes.All.First(d => d.Name == "FileNotFoundError").Parent);
        Assert.Equal("IOError", LangErrorTypes.All.First(d => d.Name == "NetworkError").Parent);
        Assert.Equal("NetworkError", LangErrorTypes.All.First(d => d.Name == "HttpError").Parent);
        Assert.Equal("Exception", LangErrorTypes.All.First(d => d.Name == "AggregateError").Parent);
    }

    [Fact]
    public void Factory_AppliesDefaultsValidationAndHttpStatus()
    {
        var position = new SourcePosition(3, 4, "unit.old8");
        var body = LangErrorFactory.Create("ValueError", ["bad"], [], position);
        Assert.Equal("ValueError", body.TypeName);
        Assert.Equal("VALUE_ERROR", body.ErrorCode);
        Assert.Equal("bad", body.Message);
        Assert.False(body.HasData);
        Assert.Null(body.NativeException);

        var named = LangErrorFactory.Create("ValueError", ["m"],
            [new KeyValuePair<string, object?>("errorCode", " Custom_Code ")], position);
        Assert.Equal(" Custom_Code ", named.ErrorCode);

        var http = LangErrorFactory.Create("HttpError", ["failed", 599], [], position);
        Assert.Equal(599, http.HttpStatusCode);
        Assert.Equal("HTTP_ERROR", http.ErrorCode);

        Assert.Throws<TypeError>(() => LangErrorFactory.Create("ValueError", [1], [], position));
        Assert.Throws<ValueError>(() => LangErrorFactory.Create("ValueError", ["m", "  "], [], position));
        Assert.Throws<ArgumentError>(() => LangErrorFactory.Create("ValueError", [], [], position));
        Assert.Throws<ArgumentError>(() => LangErrorFactory.Create("ValueError", ["m", "c", "extra"], [], position));
        Assert.Throws<ArgumentError>(() => LangErrorFactory.Create("ValueError", ["m"],
            [new KeyValuePair<string, object?>("unknown", 1)], position));
        Assert.Throws<TypeError>(() => LangErrorFactory.Create("ValueError", [null], [], position));
        Assert.Throws<ValueError>(() => LangErrorFactory.Create("HttpError", ["m", 99], [], position));
        Assert.Throws<ValueError>(() => LangErrorFactory.Create("HttpError", ["m", 600], [], position));
        Assert.Throws<TypeError>(() => LangErrorFactory.Create("HttpError", ["m", "404"], [], position));
        Assert.Throws<NameError>(() => LangErrorFactory.Create("Exception", ["m"], [], position));
        Assert.Throws<ArgumentError>(() => LangErrorFactory.Create("AggregateError", ["m"], [], position));
    }

    [Fact]
    public void Wrap_FindsActiveHandler_AndRestoresOuterScope()
    {
        Assert.Null(LangErrorRuntime.WrapObject(1).Record);
        var outerCapture = LangErrorRuntime.CreateRawThrowCapture(7, null, new SourcePosition(10, 1, "outer.old8"));
        var innerCapture = LangErrorRuntime.CreateRawThrowCapture(7, null, new SourcePosition(20, 1, "inner.old8"));

        LangErrorRuntime.PushHandler(7, outerCapture);
        Assert.Same(outerCapture, LangErrorRuntime.WrapObject(7));
        Assert.Equal("outer.old8", LangErrorRuntime.WrapObject(7).Record!.Position.FileName);

        LangErrorRuntime.PushHandler(7, innerCapture);
        Assert.Equal("inner.old8", LangErrorRuntime.WrapObject(7).Record!.Position.FileName);

        LangErrorRuntime.PopHandler();
        var outerAgain = LangErrorRuntime.WrapObject(7);
        Assert.Same(outerCapture, outerAgain);
        Assert.Equal("outer.old8", outerAgain.Record!.Position.FileName);
        LangErrorRuntime.PopHandler();

        var standalone = LangErrorRuntime.WrapObject(7);
        Assert.Null(standalone.Record);
        Assert.Equal("7", standalone.Body.Message);
        Assert.Equal("RuntimeError", standalone.Body.TypeName);
        Assert.Equal("RUNTIME_ERROR", standalone.Body.ErrorCode);

        var nullStandalone = LangErrorRuntime.WrapObject(null);
        Assert.Null(nullStandalone.Record);
        Assert.Equal("null", nullStandalone.Body.Message);
        Assert.Null(nullStandalone.Body.RawValue);
    }

    [Fact]
    public void Wrap_MatchesNullOnlyNull_AndReferenceIdentityForObjects()
    {
        var nullCapture = LangErrorRuntime.CreateRawThrowCapture(null, null, new SourcePosition(1, 1));
        LangErrorRuntime.PushHandler(null, nullCapture);
        try
        {
            Assert.Same(nullCapture, LangErrorRuntime.WrapObject(null));
            var scalar = LangErrorRuntime.WrapObject(false);
            Assert.NotSame(nullCapture, scalar);
            Assert.Null(scalar.Record);
        }
        finally
        {
            LangErrorRuntime.PopHandler();
        }

        var box = new object();
        var objectCapture = LangErrorRuntime.CreateRawThrowCapture(box, null, new SourcePosition(2, 1));
        LangErrorRuntime.PushHandler(box, objectCapture);
        try
        {
            Assert.Same(objectCapture, LangErrorRuntime.WrapObject(box));
            Assert.NotSame(objectCapture, LangErrorRuntime.WrapObject(new object()));
        }
        finally
        {
            LangErrorRuntime.PopHandler();
        }
    }

    [Fact]
    public void Scopes_IsolateHandlersAcrossTaskAndFunctionBoundaries()
    {
        var capture = LangErrorRuntime.CreateRawThrowCapture("x", null, new SourcePosition(1, 1));
        using (LangErrorRuntime.BeginHostScope())
        {
            LangErrorRuntime.PushHandler("x", capture);
            Assert.Equal(1, LangErrorRuntime.GetHandlerDepth());

            using (LangErrorRuntime.BeginTaskScope())
            {
                Assert.Equal(0, LangErrorRuntime.GetHandlerDepth());
                Assert.Null(LangErrorRuntime.WrapObject("x").Record);
            }

            Assert.Equal(1, LangErrorRuntime.GetHandlerDepth());

            using (LangErrorRuntime.BeginFunctionScope())
            {
                Assert.Equal(0, LangErrorRuntime.GetHandlerDepth());
            }

            Assert.Equal(1, LangErrorRuntime.GetHandlerDepth());

            using (LangErrorRuntime.BeginHostScope())
            {
                Assert.Equal(1, LangErrorRuntime.GetHandlerDepth());
            }

            Assert.Equal(1, LangErrorRuntime.GetHandlerDepth());
        }

        Assert.Equal(0, LangErrorRuntime.GetHandlerDepth());
        using (LangErrorRuntime.BeginHostScope())
        {
            Assert.Equal(0, LangErrorRuntime.GetHandlerDepth());
        }

        Assert.Equal(0, LangErrorRuntime.GetHandlerDepth());
    }

    [Fact]
    public void InternalControlSignal_IsExcludedFromCapture()
    {
        var signal = new GeneratorAbortException();
        Assert.True(LangErrorRuntime.IsInternalControlSignal(signal));
        Assert.True(LangErrorRuntime.IsInternalControlSignal(
            new TargetInvocationException(signal)));
        Assert.False(LangErrorRuntime.IsInternalControlSignal(new InvalidOperationException("x")));

        var thrown = Assert.Throws<GeneratorAbortException>(() =>
            LangErrorRuntime.CaptureException(signal, new SourcePosition(1, 1)));
        Assert.Same(signal, thrown);

        var wrapped = Assert.Throws<GeneratorAbortException>(() =>
            LangErrorRuntime.FromException(new TargetInvocationException(signal)));
        Assert.Same(signal, wrapped);
    }

    [Fact]
    public void BodyDataView_IsAllocatedLazily_AndThrowRecordIsPerThrow()
    {
        var position = new SourcePosition(5, 2, "lazy.old8");
        var body = LangErrorFactory.Create("RuntimeError", ["m"], [], position);
        Assert.False(body.HasData);
        var created = 0;
        var view = body.GetOrCreateDataView(() =>
        {
            created++;
            return new Dictionary<string, object?>();
        });
        Assert.Equal(1, created);
        Assert.True(body.HasData);
        Assert.Same(view, body.GetOrCreateDataView(() =>
        {
            created++;
            return new Dictionary<string, object?>();
        }));
        Assert.Equal(1, created);

        var first = LangErrorRuntime.ThrowLanguageError(body, new SourcePosition(1, 1, "a.old8"));
        var second = LangErrorRuntime.ThrowLanguageError(body, new SourcePosition(2, 1, "b.old8"));
        Assert.NotSame(first.ThrowRecord, second.ThrowRecord);
        Assert.Same(body, first.ThrowRecord!.Body);
        Assert.Equal("a.old8", first.ThrowRecord!.Position.FileName);
        Assert.Equal("b.old8", second.ThrowRecord!.Position.FileName);
    }

    [Fact]
    public void InheritanceMapping_MatchesLegacyClrMatrix_WithoutUnapprovedCandidates()
    {
        static string LegacyParentName(ErrorTypeDescriptor descriptor, IReadOnlyList<ErrorTypeDescriptor> all)
        {
            if (descriptor.Name == "Exception")
                return string.Empty;

            var baseType = descriptor.ClrType!.BaseType;
            while (baseType is not null)
            {
                if (baseType == typeof(Old8Exception))
                    return "Exception";
                var match = all.FirstOrDefault(d => d.ClrType == baseType);
                if (match is not null)
                    return match.Name;
                baseType = baseType.BaseType;
            }

            return "Exception";
        }

        var all = LangErrorTypes.All;
        var names = all.Select(d => d.Name).Append("Exception").Distinct().ToArray();

        foreach (var descriptor in all)
        {
            Assert.Equal(LegacyParentName(descriptor, all), LangErrorTypes.GetParentName(descriptor));

            var legacyAncestors = new HashSet<string>(StringComparer.Ordinal);
            var current = descriptor.Name;
            while (!string.IsNullOrEmpty(current))
            {
                legacyAncestors.Add(current);
                if (current == "Exception")
                    break;
                var currentDescriptor = all.First(d => d.Name == current);
                current = LegacyParentName(currentDescriptor, all);
            }

            foreach (var candidate in names)
            {
                Assert.Equal(legacyAncestors.Contains(candidate),
                    LangErrorTypes.IsSameOrSubtype(descriptor.Name, candidate));
            }

            Assert.True(LangErrorTypes.IsSameOrSubtype(descriptor.Name, "Old8Exception"));
        }

        foreach (var deferred in new[] { "ArithmeticError", "LookupError", "DirectoryNotFoundError" })
        {
            Assert.False(LangErrorTypes.TryGet(deferred, out _));
            Assert.DoesNotContain(all, d => d.Parent == deferred);
        }
    }
}
