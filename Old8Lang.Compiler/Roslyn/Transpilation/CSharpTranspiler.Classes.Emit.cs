using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.LangParser;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void WriteClasses(CSharpSourceWriter writer)
    {
        foreach (var decl in _classOrder)
        {
            if (!decl.IsClass || decl.IsExternal) continue;
            WriteClass(writer, decl);
        }
    }

    private void WriteClass(CSharpSourceWriter writer, ClassDecl decl)
    {
        var parent = decl.ParentName is not null && _classes.TryGetValue(decl.ParentName, out var parentDecl) &&
                     parentDecl.IsClass
            ? parentDecl
            : null;
        writer.WriteLine();
        writer.WriteLine(
            $"private class {decl.CSharpName} : " +
            $"{(parent is null ? "global::Old8Lang.Runtime.IlSupport.IlClassInstance" : parent.CSharpName)}");
        writer.WriteLine("{");
        writer.Indent();
        if (parent is null) writer.WriteLine($"internal {_moduleClassName} __module = null!;");
        WriteInitializationDepth(writer, decl, parent);
        var instanceFields = decl.Fields.Where(static field => !field.IsStatic).ToList();
        var staticFields = decl.Fields.Where(static field => field.IsStatic).ToList();
        foreach (var field in instanceFields)
        {
            writer.WriteLine(FieldDeclaration(decl, field));
        }

        if (instanceFields.Count > 0) writer.WriteLine();
        writer.WriteLine($"public override string ClassName => {CSharpLiteralEncoder.String(decl.Name)};");
        var assignableNames = CollectAssignableNames(decl);
        writer.WriteLine(
            $"public override bool IsAssignableTo(string typeName) => " +
            $"typeName is {string.Join(" or ", assignableNames.Select(CSharpLiteralEncoder.String))} || base.IsAssignableTo(typeName);");
        if (decl.Node.Syntax.IsUnion)
        {
            WriteUnionOverrides(writer, decl);
        }
        else if (decl.Node.Syntax.IsRecord)
        {
            WriteRecordOverrides(writer, decl);
        }

        writer.WriteLine();
        writer.WriteLine("public override bool TryGetField(string name, out object? value)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("switch (name)");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var field in instanceFields)
        {
            writer.WriteLine($"case {CSharpLiteralEncoder.String(field.Name)}: value = {field.CSharpName}; return true;");
        }

        foreach (var field in staticFields)
        {
            var owner = ResolveDeclaringOwner(decl, field.DeclaringClassName);
            writer.WriteLine(
                $"case {CSharpLiteralEncoder.String(field.Name)}: value = __module.{StaticFieldName(owner, field)}; return true;");
        }

        if (parent is null)
        {
            writer.WriteLine("default: value = null; return false;");
        }
        else
        {
            writer.WriteLine("default: return base.TryGetField(name, out value);");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine();
        writer.WriteLine("public override bool TrySetField(string name, object? value)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("switch (name)");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var field in instanceFields)
        {
            writer.WriteLine($"case {CSharpLiteralEncoder.String(field.Name)}: {FieldStore(decl, field)} return true;");
        }

        foreach (var field in staticFields)
        {
            var owner = ResolveDeclaringOwner(decl, field.DeclaringClassName);
            writer.WriteLine(
                $"case {CSharpLiteralEncoder.String(field.Name)}: __module.{StaticFieldName(owner, field)} = value; return true;");
        }

        if (parent is null)
        {
            writer.WriteLine("default: return false;");
        }
        else
        {
            writer.WriteLine("default: return base.TrySetField(name, value);");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine();
        writer.WriteLine("public override global::Old8Lang.Runtime.IlSupport.IlMemberAccess? GetFieldAccess(string name) => name switch");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var field in instanceFields.Concat(staticFields))
        {
            writer.WriteLine(
                $"{CSharpLiteralEncoder.String(field.Name)} => global::Old8Lang.Runtime.IlSupport.IlMemberAccess." +
                $"{IlAccessMemberName(field.IsPrivate, field.IsProtected)},");
        }

        writer.WriteLine(parent is null
            ? "    _ => null"
            : "    _ => base.GetFieldAccess(name)");
        writer.Dedent();
        writer.WriteLine("};");
        writer.WriteLine();
        writer.WriteLine("public override global::Old8Lang.Runtime.IlSupport.IlMemberAccess? GetMethodAccess(string name) => name switch");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var methodGroup in decl.Methods.GroupBy(static method => method.Name, StringComparer.Ordinal))
        {
            var isPrivate = methodGroup.Any(static method => method.IsPrivate);
            var isProtected = !isPrivate && methodGroup.Any(static method => method.IsProtected);
            writer.WriteLine(
                $"{CSharpLiteralEncoder.String(methodGroup.Key)} => global::Old8Lang.Runtime.IlSupport.IlMemberAccess." +
                $"{IlAccessMemberName(isPrivate, isProtected)},");
        }

        writer.WriteLine(parent is null
            ? "    _ => null"
            : "    _ => base.GetMethodAccess(name)");
        writer.Dedent();
        writer.WriteLine("};");
        writer.WriteLine();
        writer.WriteLine("public override bool HasMethodNamed(string name)");
        writer.WriteLine("{");
        writer.Indent();
        var methodNames = decl.Methods.Select(static method => CSharpLiteralEncoder.String(method.Name)).ToList();
        if (methodNames.Count == 0)
        {
            writer.WriteLine(parent is null ? "return false;" : "return base.HasMethodNamed(name);");
        }
        else
        {
            var check = $"name is {string.Join(" or ", methodNames)}";
            writer.WriteLine(parent is null ? $"return {check};" : $"return {check} || base.HasMethodNamed(name);");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine();
        WriteInstanceMethodMetadataOverrides(writer, decl, parent);
        WriteJsonMembersOverride(writer, decl);
        writer.WriteLine();
        writer.WriteLine("protected override bool TryInvokeMethod(string name, global::Old8Lang.Runtime.IlSupport.IlCallArguments call, out object? result)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("switch (name)");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var methodGroup in decl.Methods.Where(static method => !method.IsStatic)
                     .GroupBy(static method => method.Name, StringComparer.Ordinal))
        {
            var methods = CollectClassMethods(decl, methodGroup.Key, false);
            if (methods.Count <= 1)
            {
                var method = methods.Count == 1 ? methods[0] : methodGroup.First();
                writer.WriteLine(
                    $"case {CSharpLiteralEncoder.String(method.Name)}: result = {method.CSharpMethodName}(call); return true;");
            }
            else
            {
                var invocation = EmitClassMethodOverloadInvocation(
                    methodGroup.Key, default, methods, "this.", "call");
                writer.WriteLine(
                    $"case {CSharpLiteralEncoder.String(methodGroup.Key)}: result = {invocation}; return true;");
            }
        }

        if (parent is null)
        {
            writer.WriteLine("default: result = null; return false;");
        }
        else
        {
            writer.WriteLine("default: return base.TryInvokeMethod(name, call, out result);");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
        WriteRequiredOverrides(writer, decl, parent);
        if (decl.InvariantContract is { HasInvariants: true })
        {
            WriteInvariantCheckMethod(writer, decl);
        }

        writer.WriteLine();
        WriteFieldInitializer(writer, decl, parent is not null);
        foreach (var method in decl.Methods.Where(static method => !method.IsStatic))
        {
            WriteInstanceClassMethod(writer, decl, method);
        }

        writer.Dedent();
        writer.WriteLine("}");
    }

    /// <summary>
    /// 为构造时必须进入初始化守卫的类生成深度字段，放在继承链上第一个需要它的类，派生类继承。
    /// 其余类不生成任何成员，沿用基类的弱表实现：宿主直接使用守卫或对象初始化器时，深度仍按实例准确记录。
    /// </summary>
    private void WriteInitializationDepth(CSharpSourceWriter writer, ClassDecl decl, ClassDecl? parent)
    {
        if (!TracksInitialization(decl) || parent is not null && TracksInitialization(parent)) return;
        writer.WriteLine("private int __initDepth;");
        writer.WriteLine("protected override int StoredInitializationDepth { get => __initDepth; set => __initDepth = value; }");
    }

    private static string IlAccessMemberName(bool isPrivate, bool isProtected) =>
        isPrivate ? "Private" : isProtected ? "Protected" : "Public";

    private static void WriteJsonMembersOverride(CSharpSourceWriter writer, ClassDecl decl)
    {
        writer.WriteLine("public override global::System.Collections.Generic.IEnumerable<" +
                         "global::System.Collections.Generic.KeyValuePair<string, object?>> GetJsonMembers()");
        writer.WriteLine("{");
        writer.Indent();
        // 继承的公开成员在前；根基类返回空序列，因此这里一定构成合法的迭代器。
        writer.WriteLine("foreach (var inherited in base.GetJsonMembers()) yield return inherited;");
        foreach (var field in decl.Fields.Where(static field =>
                     !field.IsStatic && !field.IsPrivate && !field.IsProtected &&
                     !Old8Lang.AST.PropertyRuntime.IsHiddenName(field.Name)))
        {
            writer.WriteLine(
                $"yield return new global::System.Collections.Generic.KeyValuePair<string, object?>(" +
                $"{CSharpLiteralEncoder.String(field.Name)}, {field.CSharpName});");
        }

        foreach (var method in decl.Methods.Where(static method =>
                     !method.IsStatic && !method.IsPrivate && !method.IsProtected &&
                     method.Name.StartsWith(Old8Lang.AST.PropertyRuntime.GetterPrefix, StringComparison.Ordinal)))
        {
            var propertyName = method.Name[Old8Lang.AST.PropertyRuntime.GetterPrefix.Length..];
            writer.WriteLine(
                $"yield return new global::System.Collections.Generic.KeyValuePair<string, object?>(" +
                $"{CSharpLiteralEncoder.String(propertyName)}, " +
                $"{method.CSharpMethodName}(new global::Old8Lang.Runtime.IlSupport.IlCallArguments(" +
                "global::System.Array.Empty<object?>(), " +
                "global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>())));");
        }

        writer.Dedent();
        writer.WriteLine("}");
    }

    private void WriteRecordOverrides(CSharpSourceWriter writer, ClassDecl decl)
    {
        var recordFields = decl.Node.Syntax.RecordFields;
        var fieldEntries = string.Join(", ", recordFields.Select(field =>
            $"({CSharpLiteralEncoder.String(field.Name)}, {CSharpLiteralEncoder.String(field.Type)})"));
        writer.WriteLine(
            $"public override global::System.Collections.Generic.IReadOnlyList<(string Name, string Type)> RecordFields => " +
            $"new (string Name, string Type)[] {{ {fieldEntries} }};");
        writer.WriteLine(
            "public override global::Old8Lang.Runtime.IlSupport.IlClassInstance CloneRecord() => " +
            "CloneInstance();");
        writer.WriteLine("public override bool Equals(object? obj)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("if (ReferenceEquals(this, obj)) return true;");
        writer.WriteLine($"if (obj is not {decl.CSharpName} other) return false;");
        if (recordFields.Count == 0)
        {
            writer.WriteLine("return true;");
        }
        else
        {
            var comparisons = recordFields.Select(field =>
                $"global::Old8Lang.Runtime.IlSupport.IlRecordIntrinsics.FieldEquals(this.{RecordFieldCSharpName(decl, field.Name)}, " +
                $"other.{RecordFieldCSharpName(decl, field.Name)})");
            writer.WriteLine($"return {string.Join(" && ", comparisons)};");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("public override int GetHashCode()");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("var hash = new global::System.HashCode();");
        writer.WriteLine($"hash.Add({CSharpLiteralEncoder.String(decl.Name)});");
        foreach (var field in recordFields)
        {
            writer.WriteLine($"hash.Add({RecordFieldCSharpName(decl, field.Name)});");
        }

        writer.WriteLine("return hash.ToHashCode();");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine(
            "public override string ToString() => " +
            "global::Old8Lang.Runtime.IlSupport.IlRecordIntrinsics.RecordToString(this);");
    }

    private static string RecordFieldCSharpName(ClassDecl decl, string fieldName)
    {
        var backingName = PropertyRuntime.BackingFieldName(fieldName);
        var field = decl.Fields.FirstOrDefault(candidate => candidate.Name == backingName);
        return field?.CSharpName ?? CSharpIdentifierEscaper.Escape("__f_" + backingName);
    }

    private void WriteFieldInitializer(CSharpSourceWriter writer, ClassDecl decl, bool hasParent)
    {
        writer.WriteLine("public void __initFields()");
        writer.WriteLine("{");
        writer.Indent();
        if (hasParent) writer.WriteLine("base.__initFields();");
        var savedPrefix = _globalPrefix;
        var savedModulePrefix = _modulePrefix;
        var savedManager = _managerExpression;
        var savedClass = _currentClassName;
        ResetScopes();
        PushScope();
        _functionDepth = 1;
        _globalPrefix = "__module.";
        _managerExpression = "__module.__manager";
        _currentClassName = decl.Name;
        try
        {
            foreach (var field in decl.Fields.Where(static field => !field.IsStatic))
            {
                if (!string.IsNullOrEmpty(field.ModulePrefix)) _modulePrefix = field.ModulePrefix;
                _statementPosition = field.Position;
                var value = FieldInitialValue(decl, field);
                if (TypeSystem.TypeAliasRuntime.MayRequireValidation(field.Annotation) &&
                    field.Value is not ScalarLiteralExpression { IsImplicitFieldDefault: true })
                    value = $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType({value}, " +
                            $"{CSharpLiteralEncoder.String(field.Annotation!)}, {CSharpLiteralEncoder.String(field.Name)}, " +
                            $"{PositionExpression(field.Position)})";
                writer.WriteLine($"{field.CSharpName} = {value};");
            }

            EmitPendingFunctions(writer);
        }
        finally
        {
            _globalPrefix = savedPrefix;
            _modulePrefix = savedModulePrefix;
            _managerExpression = savedManager;
            _currentClassName = savedClass;
            _functionDepth = 0;
            PopScope();
        }

        writer.Dedent();
        writer.WriteLine("}");
    }

    private void WriteInstanceClassMethod(CSharpSourceWriter writer, ClassDecl classDecl, ClassMethodDecl method) =>
        InInstanceMethodContext(classDecl, method, () =>
        {
            if (TryEmitTypedInstanceMethod(writer, classDecl, method)) return;
            var decl = InstanceMethodFunction(method);
            writer.WriteLine();
            writer.WriteLine($"public object? {method.CSharpMethodName}(global::Old8Lang.Runtime.IlSupport.IlCallArguments __call)");
            writer.WriteLine("{");
            writer.Indent();
            WriteProfilingEnter(writer, classDecl.Name + "." + method.Name);
            if (ContainsYield(decl.Body))
                EmitGeneratorFunctionBody(writer, decl);
            else
                EmitFunctionBody(writer, decl, classDecl);
            WriteProfilingExit(writer);
            writer.Dedent();
            writer.WriteLine("}");
        });

    private void InInstanceMethodContext(ClassDecl classDecl, ClassMethodDecl method, Action body)
    {
        var saved = (_globalPrefix, _modulePrefix, _managerExpression, _currentClassName, _thisExpression,
            _inInstanceMethod, _currentInstanceMethod);
        ResetScopes();
        _functionDepth = 0;
        _globalPrefix = "__module.";
        if (!string.IsNullOrEmpty(method.ModulePrefix)) _modulePrefix = method.ModulePrefix;
        _managerExpression = "__module.__manager";
        _currentClassName = classDecl.Name;
        _thisExpression = "this";
        _inInstanceMethod = true;
        _currentInstanceMethod = method;
        try
        {
            body();
        }
        finally
        {
            (_globalPrefix, _modulePrefix, _managerExpression, _currentClassName, _thisExpression,
                _inInstanceMethod, _currentInstanceMethod) = saved;
        }
    }

    private void WriteClassSupportMethods(CSharpSourceWriter writer)
    {
        foreach (var decl in _classOrder)
        {
            if ((!decl.IsClass && !decl.IsMixin) || decl.IsExternal) continue;
            foreach (var method in decl.OwnMethods.Where(static method => method.IsStatic))
            {
                WriteStaticClassMethod(writer, decl, method);
            }

            if (decl.IsClass)
            {
                WriteClassFactory(writer, decl);
            }
        }
    }

    private void WriteStaticClassMethod(CSharpSourceWriter writer, ClassDecl classDecl, ClassMethodDecl method) =>
        InStaticMethodContext(classDecl, method, () =>
        {
            var decl = StaticMethodFunction(method);
            if (TryEmitTypedFunction(writer, decl)) return;
            writer.WriteLine();
            writer.WriteLine($"{ModuleMemberVisibility} object? {method.CSharpMethodName}(global::Old8Lang.Runtime.IlSupport.IlCallArguments __call)");
            writer.WriteLine("{");
            writer.Indent();
            WriteProfilingEnter(writer, classDecl.Name + "." + method.Name);
            if (ContainsYield(decl.Body))
                EmitGeneratorFunctionBody(writer, decl);
            else
                EmitFunctionBody(writer, decl);
            WriteProfilingExit(writer);
            writer.Dedent();
            writer.WriteLine("}");
        });

    private void InStaticMethodContext(ClassDecl classDecl, ClassMethodDecl method, Action body)
    {
        var saved = (_globalPrefix, _modulePrefix, _managerExpression, _currentClassName);
        ResetScopes();
        _functionDepth = 0;
        _globalPrefix = string.Empty;
        if (!string.IsNullOrEmpty(method.ModulePrefix)) _modulePrefix = method.ModulePrefix;
        _managerExpression = "__manager";
        _currentClassName = classDecl.Name;
        try
        {
            body();
        }
        finally
        {
            (_globalPrefix, _modulePrefix, _managerExpression, _currentClassName) = saved;
        }
    }

    private void WriteClassFactory(CSharpSourceWriter writer, ClassDecl decl)
    {
        WriteTypedConstructor(writer, decl);
        var guarded = TracksInitialization(decl);
        writer.WriteLine();
        writer.WriteLine(
            $"{ModuleMemberVisibility} object? {decl.FactoryName}(" +
            $"global::Old8Lang.Runtime.IlSupport.IlCallArguments __call, bool __skipRequired = false)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"var __instance = new {decl.CSharpName}();");
        writer.WriteLine("__instance.__module = this;");
        if (decl.IsBusinessError)
        {
            writer.WriteLine(
                "global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.BindBusinessInstance(__instance);");
        }
        if (guarded)
        {
            writer.WriteLine("global::Old8Lang.Execution.PropertyInitGuard.Begin(__instance);");
            writer.WriteLine("try");
        }

        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("__instance.__initFields();");
        var initMethods = CollectClassMethods(decl, "init", false);
        if (initMethods.Count > 0)
        {
            if (initMethods.Count > 1)
            {
                writer.WriteLine(
                    EmitClassMethodOverloadInvocation("init", decl.Node.Position, initMethods, "__instance.", "__call") +
                    ";");
            }
            else
            {
                writer.WriteLine($"__instance.{initMethods[0].CSharpMethodName}(__call);");
            }
            if (decl.IsBusinessError)
            {
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.EnsureBusinessInitialized(" +
                    $"__instance, {PositionExpression(decl.Node.Position)});");
            }
        }
        else if (decl.IsBusinessError)
        {
            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.InitializeBusinessDefault(" +
                $"__instance, __call, {PositionExpression(decl.Node.Position)});");
        }
        else
        {
            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.IlArgumentBinder.Validate(__call, 0, " +
                $"global::System.Array.Empty<string>(), false, {CSharpLiteralEncoder.String(decl.Name)}, " +
                $"{PositionExpression(decl.Node.Position)});");
            if (decl.InvariantContract is { HasInvariants: true })
            {
                EmitInvariantCheck(writer, decl, "__instance");
            }
        }

        writer.WriteLine(
            $"if (!__skipRequired) global::Old8Lang.Runtime.IlSupport.IlObjectInitializerIntrinsics.ValidateRequired(" +
            $"__instance, {PositionExpression(decl.Node.Position)});");
        writer.Dedent();
        writer.WriteLine("}");
        if (guarded)
            writer.WriteLine("finally { global::Old8Lang.Execution.PropertyInitGuard.End(__instance); }");
        writer.WriteLine("return __instance;");
        writer.Dedent();
        writer.WriteLine("}");
    }

}
