using System.Text.RegularExpressions;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>已知类型接收者的成员降级：字段直接访问，方法直接或经虚分派调用，构造直接传参。</summary>
public sealed partial class CSharpTranspiler
{
    /// <summary>方法与构造的定位适配层：名称到完整声明文本，按名称排序保证生成源码稳定。</summary>
    private readonly SortedDictionary<string, string> _memberAdapters = new(StringComparer.Ordinal);

    [GeneratedRegex(@"^(-?\d+|true|false|null|this|@?__l_\d+_\w+)$")]
    private static partial Regex SimpleOperand();

    private ClassLayout? CurrentLayout => _inInstanceMethod && _thisExpression == "this" && _currentClassName is not null
        ? LayoutByName(_currentClassName)
        : null;

    /// <summary>
    /// 降级接收者。只处理可能得到类类型的形态，避免把类名、模块名当作变量发射。
    /// 失败时结果留在缓存中，由通用路径继续使用。
    /// </summary>
    private bool TryLowerReceiver(LangExpression? expression, out Lowered receiver, out ClassLayout layout)
    {
        receiver = default;
        layout = null!;
        var eligible = expression switch
        {
            ThisExpression => CurrentLayout is not null,
            LangId id => FindLocal(id.IdName) is { ClassType: not null } ||
                         (FindLocal(id.IdName) is null && !_plan.TopLevel.ContainsKey(id.IdName) &&
                          CurrentLayout is { } current && FindFieldLayout(current, id.IdName) is not null),
            Operation { Opera: LangTokenType.Dot, Left: not SuperExpression } => _layouts.Count > 0,
            CallExpression or FunctionCallExpression { FunctionExpression: LangId } or Instance => _layouts.Count > 0,
            _ => false
        };
        if (!eligible) return false;
        receiver = Lower(expression!, default);
        if (receiver.Type.Kind == StaticKind.Class &&
            _layoutsByCSharpName.TryGetValue(receiver.Type.ClassName!, out layout!))
            return true;
        _loweredLeaves[expression!] = receiver;
        return false;
    }

    private bool TryLowerMember(Operation operation, out Lowered lowered)
    {
        lowered = default;
        if (_layouts.Count == 0 || operation.Right is null) return false;
        if (operation.Left is SuperExpression) return TryLowerSuperCall(operation, out lowered);
        if (operation.Left is LangId { IdName: var name } && _lockedWrappers.Contains(name)) return false;
        if (!TryLowerReceiver(operation.Left, out var receiver, out var layout)) return false;
        if (operation.Right is LangId member
                ? TryLowerFieldRead(receiver, layout, member.IdName, operation.Position, out lowered)
                : TryLowerMethodCall(receiver, layout, operation, out lowered))
            return true;
        _loweredLeaves[operation.Left!] = receiver;
        return false;
    }

    private bool TryLowerFieldRead(Lowered receiver, ClassLayout layout, string name, SourcePosition position,
        out Lowered lowered)
    {
        lowered = default;
        var target = receiver.Code == "this"
            ? "this"
            : $"({receiver.Code} ?? throw {FastOps}.NullMember({CSharpLiteralEncoder.String(name)}, " +
              $"{SourceArguments(position)}))";
        if (FindFieldLayout(layout, name) is { } field)
        {
            if (!CanAccessMember(field.Field.IsPrivate, field.Field.IsProtected, field.Owner)) return false;
            lowered = new Lowered($"{target}.{field.Field.CSharpName}", field.Storage);
            return true;
        }

        if (TryFindMember(layout.Decl, name, out _, out _, out _) ||
            FindMethodMember(layout, PropertyRuntime.GetterName(name)) is not { } getter ||
            !CanAccessMember(getter.Method.IsPrivate, getter.Method.IsProtected, getter.Layout.Decl))
            return false;
        lowered = new Lowered($"{target}.{getter.VirtualName ?? getter.ImplName}()", getter.Signature.ReturnType);
        return true;
    }

    private bool TryLowerMethodCall(Lowered receiver, ClassLayout layout, Operation operation, out Lowered lowered)
    {
        lowered = default;
        var (name, arguments, namedArguments, position) = ExtractCall(operation.Right, operation.Position);
        // null.ToStr() 得到 "null" 而不是空引用错误，init 只由构造与 super 调用。
        if (name == "init" || (receiver.Code != "this" && name is "ToStr" or "toStr" or "ToString" or "toString"))
            return false;
        return FindMethodMember(layout, name) is { } member &&
               CanAccessMember(member.Method.IsPrivate, member.Method.IsProtected, member.Layout.Decl) &&
               TryLowerMemberCall(receiver, member, member.VirtualName ?? member.ImplName, arguments, namedArguments,
                   position, out lowered);
    }

    private bool TryLowerSuperCall(Operation operation, out Lowered lowered)
    {
        lowered = default;
        if (operation.Right is null or LangId || CurrentLayout?.Parent is not { } parent) return false;
        var (name, arguments, namedArguments, position) = ExtractCall(operation.Right, operation.Position);
        if (name == parent.Decl.Name) name = "init";
        if (name == "init" && CollectClassMethods(parent.Decl, "init", false).Count != 1) return false;
        // super 必须落到父类实现；走虚方法会回到当前覆盖版本。
        return FindMethodMember(parent, name) is { } member &&
               TryLowerMemberCall(new Lowered("this", parent.Type), member, member.ImplName, arguments, namedArguments,
                   position, out lowered);
    }

    private bool TryLowerMemberCall(Lowered receiver, MethodMember member, string target,
        IReadOnlyList<LangExpression> arguments, IReadOnlyList<NamedArgument> namedArguments, SourcePosition position,
        out Lowered lowered)
    {
        lowered = default;
        if (!HasDirectShape(member.Decl, arguments, namedArguments)) return false;
        var values = LowerArguments(member.Signature, arguments, out var shape);
        var validates = shape.Contains('o');
        // 覆盖版本的形参名与声明位置可能不同，校验错误须由实际执行的版本报告。
        if (validates && target == member.VirtualName)
        {
            KeepLowered(arguments, values);
            return false;
        }

        string code;
        var simple = receiver.Code == "this" || values.All(static value => SimpleOperand().IsMatch(value.Code));
        var name = CSharpLiteralEncoder.String(member.Method.Name);
        if (!validates && simple)
        {
            var instance = receiver.Code == "this"
                ? "this"
                : $"({receiver.Code} ?? throw {FastOps}.NullReceiver({name}, {SourceArguments(position)}))";
            code = $"{instance}.{target}({JoinCodes(values)})";
        }
        else
        {
            // 先求值全部实参，再检查空接收者，最后按序校验。
            var adapter = $"__b{shape}_{target}";
            if (_trialSignature is null)
                _memberAdapters[adapter] = MemberAdapter(adapter, shape, member, target, name);
            var separator = values.Count == 0 ? string.Empty : ", ";
            code = $"{adapter}({receiver.Code}{separator}{JoinCodes(values)}, {SourceArguments(position)})";
        }

        lowered = new Lowered(code, member.Signature.ReturnType);
        if (lowered.Type.IsObject)
            lowered = lowered with
            {
                Code = $"global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult({code})"
            };
        return true;
    }

    private static string JoinCodes(IEnumerable<Lowered> values) =>
        string.Join(", ", values.Select(static value => value.Code));

    private string MemberAdapter(string adapter, string shape, MethodMember member, string target, string name)
    {
        var (parameters, forwarded) = AdapterParameters(member.Decl, member.Signature, shape);
        var separator = parameters.Count == 0 ? string.Empty : ", ";
        return $"private static {member.Signature.ReturnType.ClrText} {adapter}({member.Layout.Type.ClrText} __self" +
               $"{separator}{string.Join(", ", parameters)}, string __file, int __line, int __column) => " +
               $"(__self ?? throw {FastOps}.NullReceiver({name}, __file, __line, __column))" +
               $".{target}({string.Join(", ", forwarded)});";
    }

    /// <summary>构造：参数满足条件时直接创建实例并调用强类型 <c>init</c>。</summary>
    private bool TryLowerConstructor(string name, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, out Lowered lowered)
    {
        lowered = default;
        if (_imports.Functions.ContainsKey(name) || _imports.Classes.ContainsKey(name) ||
            _imports.StandardMembers.ContainsKey(name) || _managedExternFunctions.ContainsKey(name) ||
            _nativeExternFunctions.ContainsKey(name) || _enums.ContainsKey(name) ||
            LayoutByName(name) is not { } layout || !TryGetConstructor(layout, out var init))
            return false;
        var target = ConstructorName(layout);
        IReadOnlyList<Lowered> values = [];
        if (init is null)
        {
            if (arguments.Count != 0 || namedArguments.Count != 0) return false;
        }
        else
        {
            if (!HasDirectShape(init.Decl, arguments, namedArguments)) return false;
            values = LowerArguments(init.Signature, arguments, out var shape);
            if (shape.Contains('o'))
            {
                // 通用形态先执行字段初值再校验实参；初值有副作用时顺序可见，不能提前校验。
                if (!HasPureInitializers(layout))
                {
                    KeepLowered(arguments, values);
                    return false;
                }

                var adapter = $"__b{shape}{target}";
                if (_trialSignature is null)
                {
                    var (parameters, forwarded) = AdapterParameters(init.Decl, init.Signature, shape);
                    _memberAdapters[adapter] = $"private {layout.Decl.CSharpName} {adapter}(" +
                                               $"{string.Join(", ", parameters)}) => {target}({string.Join(", ", forwarded)});";
                }

                target = adapter;
            }
        }

        if (!HasPureInitializers(layout)) _needsMark = true;
        lowered = new Lowered($"{_globalPrefix}{target}({JoinCodes(values)})", layout.Type);
        return true;
    }

    private string ConstructorName(ClassLayout layout) =>
        CSharpIdentifierEscaper.Escape($"{_modulePrefix}__newT{layout.Ordinal}_{layout.Decl.Name}");

    private bool TryGetConstructor(ClassLayout layout, out MethodMember? init)
    {
        init = null;
        if (RequiresInitGuard(layout.Decl) || HasRequiredMembers(layout.Decl)) return false;
        var methods = CollectClassMethods(layout.Decl, "init", false);
        if (methods.Count == 0) return true;
        if (methods.Count > 1) return false;
        init = FindMethodMember(layout, "init");
        return init is not null && ReferenceEquals(init.Method, methods[0]);
    }

    private static bool HasPureInitializers(ClassLayout layout) => layout.SelfAndAncestors().All(static item =>
        item.Decl.Fields.Where(static field => !field.IsStatic).All(static field => field.Value is
            ScalarLiteralExpression or Operation { Left: null, Right: ScalarLiteralExpression } or
            ListLiteralExpression { Elements.Count: 0 } or ArrayLiteralExpression { Elements.Count: 0 } or
            DictionaryLiteralExpression { Items.Count: 0 }));

    private void WriteTypedConstructor(CSharpSourceWriter writer, ClassDecl decl)
    {
        if (!_layouts.TryGetValue(decl, out var layout) || !TryGetConstructor(layout, out var init)) return;
        var parameters = init is null
            ? []
            : init.Signature.Parameters.Select(static (parameter, index) => $"{parameter.Type.ClrText} __a{index}").ToArray();
        writer.WriteLine();
        writer.WriteLine($"private {decl.CSharpName} {ConstructorName(layout)}({string.Join(", ", parameters)})");
        writer.WriteLine("{");
        writer.Indent();
        EmitMissingInterfaceGuard(writer, decl);
        writer.WriteLine($"var __instance = new {decl.CSharpName}();");
        writer.WriteLine("__instance.__module = this;");
        writer.WriteLine("__instance.__initFields();");
        if (init is not null)
            writer.WriteLine($"__instance.{init.ImplName}(" +
                             $"{string.Join(", ", parameters.Select(static (_, index) => $"__a{index}"))});");
        writer.WriteLine("return __instance;");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private bool TryEmitTypedInstanceMethod(CSharpSourceWriter writer, ClassDecl classDecl, ClassMethodDecl method)
    {
        if (!_layouts.TryGetValue(classDecl, out var layout) ||
            !layout.Methods.TryGetValue(method.Name, out var member) || member.IsRejected ||
            !ReferenceEquals(member.Method, method))
            return false;
        EmitCoreFunction(writer, member.Decl, member.Signature, "internal ", member.ImplName);
        if (member.VirtualName is not null)
        {
            var parameters = member.Signature.Parameters
                .Select(static (parameter, index) => $"{parameter.Type.ClrText} __a{index}").ToArray();
            writer.WriteLine($"internal {(member.IsGroupRoot ? "virtual" : "override")} " +
                             $"{member.Signature.ReturnType.ClrText} {member.VirtualName}({string.Join(", ", parameters)}) => " +
                             $"{member.ImplName}({string.Join(", ", parameters.Select(static (_, index) => $"__a{index}"))});");
        }

        EmitGenericForwarder(writer, member.Decl, member.Signature, "public ", member.ImplName);
        return true;
    }

    /// <summary>已知接收者的字段写入；返回 false 时由通用路径处理。</summary>
    private bool TryEmitFieldWrite(CSharpSourceWriter writer, SetStatement set)
    {
        if (set.LeftExpression is not Operation { Opera: LangTokenType.Dot, Left: { } left, Right: LangId member } ||
            left is SuperExpression || !TryLowerReceiver(left, out var receiver, out var layout))
            return false;
        if (TryEmitFieldStore(writer, receiver, layout, member.IdName, set)) return true;
        _loweredLeaves[left] = receiver;
        return false;
    }

    private bool TryEmitFieldStore(CSharpSourceWriter writer, Lowered receiver, ClassLayout layout, string name,
        SetStatement set)
    {
        if (FindFieldLayout(layout, name) is not { } field ||
            !CanAccessMember(field.Field.IsPrivate, field.Field.IsProtected, field.Owner) ||
            TryFindMember(layout.Decl, PropertyRuntime.RequiredMarkerName(name), out _, out _, out _))
            return false;
        var annotation = NormalizeAnnotation(field.Field.Annotation);
        var isLocal = SimpleOperand().IsMatch(receiver.Code);
        var instance = receiver.Code;
        if (!isLocal && annotation is null)
        {
            // 无注解字段的通用形态先求值接收者，再求值右侧。
            instance = NewTemp();
            writer.WriteLine($"{receiver.Type.ClrText} {instance} = {receiver.Code};");
        }

        var value = LowerFieldValue(field, annotation, name, set);
        if (receiver.Code == "this")
        {
            writer.WriteLine($"this.{field.Field.CSharpName} = {value};");
            return true;
        }

        if (!SimpleOperand().IsMatch(value))
        {
            var temp = NewTemp();
            writer.WriteLine($"{field.Storage.ClrText} {temp} = {value};");
            value = temp;
        }

        writer.WriteLine($"({instance} ?? throw {FastOps}.NullTarget({CSharpLiteralEncoder.String(name)}, " +
                         $"{SourceArguments(set.Position)})).{field.Field.CSharpName} = {value};");
        return true;
    }

    private string LowerFieldValue(FieldLayout field, string? annotation, string name, SetStatement set)
    {
        if (field.Storage.Kind is StaticKind.Int or StaticKind.Char or StaticKind.String)
            return LowerScalarValue(set.Value, field.Storage, annotation!, name, set, isField: true);
        var value = Lower(set.Value, default);
        if (field.Storage.IsNative)
        {
            return TryCoerce(value, field.Storage, out var code)
                ? code
                : AssignNative(value.Code, field.Storage, annotation!, name, set);
        }

        if (annotation is null) return value.Code;
        if (IsPlainScalarAnnotation(annotation) && TryScalarClrType(annotation) == "double" &&
            value.Type.Kind == StaticKind.Int)
            return $"(double)({value.Code})";
        _needsMark = true;
        return $"{DynamicOps}.ValidateFieldType({value.Code}, {CSharpLiteralEncoder.String(RuntimeAnnotation(annotation))}, " +
               $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(set.Position)})";
    }

    private string AssignNative(string code, StaticType type, string annotation, string name, SetStatement set) =>
        type.Kind == StaticKind.Class
            ? $"{FastOps}.AssignClass<{type.ClassName}>({code}, {AssignmentArguments(annotation, name, set)})"
            : $"{FastOps}.Assign{type.Kind}({code}, {AssignmentArguments(annotation, name, set)})";

    /// <summary>按注解校验后的动态值转为原生类型。</summary>
    private static string ConvertNative(string code, StaticType type) => type.Kind == StaticKind.Class
        ? $"{FastOps}.CastClass<{type.ClassName}>({code})"
        : ConvertObjectToScalar(code, type.ClrText.TrimEnd('?'));

    /// <summary>不经注解校验的写入点（解构、选择、模式绑定）存入类槽位。</summary>
    private static string SlotStore(LocalSlot slot, string code) => slot.ClassType is null
        ? code
        : $"{FastOps}.CastClass<{slot.ClassType}>({code})";

    private static StaticType SlotType(LocalSlot slot) => slot.ClassType is null
        ? StaticType.FromClr(slot.ClrType)
        : StaticType.Class(slot.ClassType);

    private FieldLayout? LayoutOf(ClassDecl decl, ClassFieldDecl field) =>
        _layouts.TryGetValue(decl, out var layout) ? layout.Fields.GetValueOrDefault(field.Name) : null;

    private string FieldDeclaration(ClassDecl decl, ClassFieldDecl field) => LayoutOf(decl, field) is { } layout
        ? $"internal {layout.Storage.ClrText} {field.CSharpName};"
        : $"protected object? {field.CSharpName};";

    /// <summary>动态写入边界的赋值文本：原生字段在此做最后一次类型检查。</summary>
    private string FieldStore(ClassDecl decl, ClassFieldDecl field)
    {
        if (LayoutOf(decl, field) is not { Storage: { IsNative: true } storage }) return $"{field.CSharpName} = value;";
        var generic = storage.Kind == StaticKind.Class ? $"<{storage.ClassName}>" : string.Empty;
        return $"{field.CSharpName} = {FastOps}.Store{storage.Kind}{generic}(value, " +
               $"{CSharpLiteralEncoder.String(field.Annotation!.Trim())}, {CSharpLiteralEncoder.String(field.Name)});";
    }

    private string FieldInitialValue(ClassDecl decl, ClassFieldDecl field)
    {
        if (LayoutOf(decl, field) is not { Storage: { IsNative: true } storage }) return EmitExpression(field.Value);
        var value = Lower(field.Value, default);
        return TryCoerce(value, storage, out var code) ? code : ConvertNative(value.Code, storage);
    }

    private void WriteMemberAdapters(CSharpSourceWriter writer)
    {
        foreach (var text in _memberAdapters.Values) writer.WriteLine(text);
        _memberAdapters.Clear();
    }
}
