using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private bool CanAccessMember(bool isPrivate, bool isProtected, ClassDecl owner)
    {
        if (!isPrivate && !isProtected) return true;
        if (_currentClassName is null) return false;
        var currentDisplayName = _classes.TryGetValue(_currentClassName, out var currentDecl)
            ? currentDecl.Name
            : _currentClassName;
        if (currentDisplayName == owner.Name) return true;
        if (!isProtected) return false;
        var current = _currentClassName;
        for (var guard = 0; guard < 64 && _classes.TryGetValue(current, out var decl) &&
                            decl.ParentName is { } parent; guard++)
        {
            var parentName = _classes.TryGetValue(parent, out var parentDecl) ? parentDecl.Name : parent;
            if (parentName == owner.Name) return true;
            if (parent == current) break;
            current = parent;
        }

        return false;
    }

    /// <summary>
    /// mixin 成员会展开到使用它的类中生成，此时当前类不是隐藏存储的声明者。只有属性访问器经 this 访问
    /// 同一声明里该属性自己的隐藏存储才放行；按声明来源比对，使用类、派生类与外部代码仍受 private 约束。
    /// </summary>
    private string CallerClassNameExpression() =>
        _currentClassName is null ? "null" : CSharpLiteralEncoder.String(_currentClassName);

    private string CallerClassChainExpression()
    {
        if (_currentClassName is null) return "null";
        var names = new List<string>();
        var current = _currentClassName;
        for (var guard = 0; guard < 64 && !string.IsNullOrEmpty(current); guard++)
        {
            string displayName;
            string? parentName;
            if (_classes.TryGetValue(current, out var decl))
            {
                displayName = decl.Name;
                parentName = decl.ParentName;
            }
            else
            {
                displayName = current;
                parentName = null;
            }

            if (!names.Contains(displayName, StringComparer.Ordinal)) names.Add(displayName);
            if (string.IsNullOrEmpty(parentName) || parentName == current) break;
            current = parentName;
        }

        return "new string[] { " + string.Join(", ", names.Select(static name => CSharpLiteralEncoder.String(name))) + " }";
    }

    private bool IsOwnPropertyStorage(Operation operation, ClassFieldDecl field)
    {
        if (operation.Left is not ThisExpression ||
            _currentInstanceMethod is not { DeclaringClassName: { } declaring } accessor ||
            !string.Equals(declaring, field.DeclaringClassName, StringComparison.Ordinal) ||
            !string.Equals(accessor.ModulePrefix, field.ModulePrefix, StringComparison.Ordinal))
            return false;

        string propertyName;
        if (field.Name.StartsWith(PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            propertyName = field.Name[PropertyRuntime.RequiredMarkerPrefix.Length..];
        else if (field.Name.StartsWith(PropertyRuntime.FieldPrefix, StringComparison.Ordinal))
            propertyName = field.Name[PropertyRuntime.FieldPrefix.Length..];
        else
            return false;

        return accessor.Name == PropertyRuntime.GetterName(propertyName) ||
               accessor.Name == PropertyRuntime.SetterName(propertyName) ||
               accessor.Name == PropertyRuntime.InitSetterName(propertyName);
    }

    private void ValidateKnownClassMember(Operation operation)
    {
        if (operation.Opera != LangTokenType.Dot) return;
        string? className = ResolveKnownReceiverClass(operation.Left);
        if (className is null || !_classes.TryGetValue(className, out var classDecl)) return;
        // 接口类型形参/变量的成员调用按运行期接收者分派；接口本身不生成具体方法体。
        if (classDecl.IsInterface) return;
        string memberName;
        var isMethod = false;
        if (operation.Right is LangId member)
        {
            memberName = member.IdName;
        }
        else
        {
            var (name, _, _, _) = ExtractCall(operation.Right, operation.Position);
            memberName = name;
            isMethod = true;
        }

        if (!TryFindMember(classDecl, memberName, out var field, out var method, out var owner))
        {
            if (classDecl.IsBusinessError &&
                Old8Lang.Error.Enhanced.BusinessErrorRuntime.IsReservedMember(memberName))
            {
                return;
            }

            if (!isMethod && TryFindMember(classDecl, PropertyRuntime.GetterName(memberName),
                    out _, out var getter, out var getterOwner) && getter is not null)
            {
                if (!CanAccessMember(getter.IsPrivate, getter.IsProtected, getterOwner))
                {
                    throw new AccessViolationError(operation, memberName, className,
                        getter.IsPrivate ? "private" : "protected");
                }

                return;
            }

            if (isMethod)
            {
                // 已知类实例上的缺失方法在编译期报 METHOD_NOT_FOUND_ERROR，与 Legacy IL 一致；
                // 会话/模块 extension 声明的同名方法交给运行期扩展分派。
                if (IsBuiltInValueMethodName(memberName) || HasExtensionMethod(memberName)) return;
                throw new MethodNotFoundError(operation.Position, memberName, className);
            }

            throw new AttributeError(operation.Position, memberName, className, false);
        }

        if (isMethod && method is not null && !CanAccessMember(method.IsPrivate, method.IsProtected, owner))
        {
            throw new AccessViolationError(operation, memberName, className,
                method.IsPrivate ? "private" : "protected");
        }

        if (!isMethod && field is not null && !CanAccessMember(field.IsPrivate, field.IsProtected, owner) &&
            !IsOwnPropertyStorage(operation, field))
        {
            throw new AccessViolationError(operation, memberName, className,
                field.IsPrivate ? "private" : "protected");
        }
    }

    private string? ResolveKnownReceiverClass(LangExpression? expression)
    {
        if (expression is ThisExpression) return _currentClassName;
        if (expression is not LangId id) return null;
        if (FindLocal(id.IdName) is { } local)
        {
            if (_localClassTypes.TryGetValue(local, out var localClass)) return localClass;
            if (!string.IsNullOrWhiteSpace(local.AnnotationText) &&
                TryResolveNameOfTypeName(local.AnnotationText!, out var localAnnotated))
            {
                return localAnnotated.Name;
            }

            return null;
        }

        if (_plan.TopLevel.ContainsKey(id.IdName))
        {
            if (_topLevelClassTypes.TryGetValue(id.IdName, out var tracked)) return tracked;
            if (_topLevelAnnotations.TryGetValue(id.IdName, out var annotation) &&
                !string.IsNullOrWhiteSpace(annotation) &&
                TryResolveNameOfTypeName(annotation!, out var topLevelAnnotated))
            {
                return topLevelAnnotated.Name;
            }
        }

        return null;
    }

    private void ValidateFieldAssignment(Operation operation, string className, string memberName)
    {
        if (!_classes.TryGetValue(className, out var classDecl)) return;
        if (!TryFindMember(classDecl, memberName, out var field, out _, out var owner) || field is null)
        {
            if (TryFindPropertySetter(classDecl, memberName, out var setter, out var setterOwner))
            {
                if (!CanAccessMember(setter.IsPrivate, setter.IsProtected, setterOwner))
                {
                    throw new AccessViolationError(operation, memberName, className,
                        setter.IsPrivate ? "private" : "protected");
                }

                return;
            }

            throw new FieldNotDeclaredError(operation, memberName, className);
        }

        if (!CanAccessMember(field.IsPrivate, field.IsProtected, owner) &&
            !IsOwnPropertyStorage(operation, field))
        {
            throw new AccessViolationError(operation, memberName, className,
                field.IsPrivate ? "private" : "protected");
        }
    }

    private static readonly HashSet<string> BuiltInValueMethodNames = new(StringComparer.Ordinal)
    {
        "ToStr", "toString", "ToString", "toStr",
        "ToHash", "toHash",
        "ToInt", "toInt",
        "ToDouble", "toDouble",
        "ToBool", "toBool",
        "ToList", "toList",
        "ToArray", "toArray",
        "ToChar", "toChar",
        "ToTuple", "toTuple",
        "ToDict", "toDict",
        "GetType", "getType", "GetHashCode", "TypeToString"
    };

    private static bool IsBuiltInValueMethodName(string name) => BuiltInValueMethodNames.Contains(name);

    private static ClassFieldDecl? FindFieldDecl(ClassDecl classDecl, string memberName)
    {
        return classDecl.Fields.FirstOrDefault(field => string.Equals(field.Name, memberName, StringComparison.Ordinal));
    }

    private bool TryFindPropertySetter(ClassDecl classDecl, string memberName,
        out ClassMethodDecl setter, out ClassDecl owner)
    {
        if (TryFindMember(classDecl, PropertyRuntime.SetterName(memberName), out _, out var setMethod, out owner) &&
            setMethod is not null)
        {
            setter = setMethod;
            return true;
        }

        if (TryFindMember(classDecl, PropertyRuntime.InitSetterName(memberName), out _, out var initMethod, out owner) &&
            initMethod is not null)
        {
            setter = initMethod;
            return true;
        }

        setter = null!;
        return false;
    }

    private static string? ExtractConstructorClass(LangExpression expression)
    {
        return expression switch
        {
            CallExpression call => call.Id.IdName,
            FunctionCallExpression { FunctionExpression: LangId id } => id.IdName,
            Instance instance => instance.Id.IdName,
            GenericInstanceExpression { BaseExpression: LangId id } => id.IdName,
            _ => null
        };
    }

    private bool IsClassReference(LangId id, out ClassDecl classDecl)
    {
        if (FindLocal(id.IdName) is null && !_plan.TopLevel.ContainsKey(id.IdName) &&
            _classes.TryGetValue(id.IdName, out var found) && (found.IsClass || found.IsMixin) && !found.IsExternal)
        {
            classDecl = found;
            return true;
        }

        classDecl = null!;
        return false;
    }

    private void WriteStaticClassFields(CSharpSourceWriter writer)
    {
        var any = false;
        foreach (var decl in _classOrder)
        {
            if ((!decl.IsClass && !decl.IsMixin) || decl.IsExternal) continue;
            foreach (var field in decl.OwnFields.Where(static field => field.IsStatic))
            {
                writer.WriteLine($"{ModuleMemberVisibility} object? {StaticFieldName(decl, field)};");
                if (IsDeferredStaticField(decl, field))
                    writer.WriteLine($"private bool {StaticFieldInitFlagName(decl, field)};");
                any = true;
            }
        }

        if (any) writer.WriteLine();
    }

    /// <summary>延迟初始化的静态字段访问器（模块类成员方法，不放在 Execute 内）。</summary>
    private void EmitDeferredStaticFieldAccessors(CSharpSourceWriter writer)
    {
        var savedPrefix = _globalPrefix;
        var savedClass = _currentClassName;
        var savedThis = _thisExpression;
        _globalPrefix = string.Empty;
        _currentClassName = null;
        _thisExpression = "this";
        try
        {
            foreach (var decl in _classOrder)
            {
                if ((!decl.IsClass && !decl.IsMixin) || decl.IsExternal) continue;
                var fields = decl.OwnFields.Where(field => field.IsStatic && IsDeferredStaticField(decl, field)).ToList();
                if (fields.Count == 0) continue;
                _currentClassName = decl.Name;
                var genericMark = PushGenericParameters(ClassGenericParameters(decl));
                try
                {
                    foreach (var field in fields)
                    {
                        var fieldName = StaticFieldName(decl, field);
                        var initFlag = StaticFieldInitFlagName(decl, field);
                        _statementPosition = field.Position;
                        PushScope();
                        try
                        {
                            var value = EmitExpression(field.Value);
                            var runtimeAnnotation = RuntimeAnnotation(field.Annotation);
                            if (runtimeAnnotation is not null &&
                                field.Value is not ScalarLiteralExpression { IsImplicitFieldDefault: true })
                                value = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                                        $"{value}, {CSharpLiteralEncoder.String(runtimeAnnotation)}, " +
                                        $"{CSharpLiteralEncoder.String(field.Name)}, {PositionExpression(field.Position)})";
                            var valueVariable = "__static_value_" + _localCounter++;
                            writer.WriteLine();
                            writer.WriteLine($"private object? {StaticFieldGetterName(decl, field)}()");
                            writer.WriteLine("{");
                            writer.Indent();
                            writer.WriteLine($"if (!{initFlag})");
                            writer.WriteLine("{");
                            writer.Indent();
                            writer.WriteLine($"object? {valueVariable} = {value};");
                            EmitPendingFunctions(writer);
                            EmitPendingDirectLambdas(writer);
                            writer.WriteLine($"{fieldName} = {valueVariable};");
                            writer.WriteLine($"{initFlag} = true;");
                            writer.Dedent();
                            writer.WriteLine("}");
                            writer.WriteLine($"return {fieldName};");
                            writer.Dedent();
                            writer.WriteLine("}");
                        }
                        finally
                        {
                            PopScope();
                        }

                        writer.WriteLine();
                        writer.WriteLine($"private void {StaticFieldSetterName(decl, field)}(object? value)");
                        writer.WriteLine("{");
                        writer.Indent();
                        writer.WriteLine($"{initFlag} = true;");
                        writer.WriteLine($"{fieldName} = value;");
                        writer.Dedent();
                        writer.WriteLine("}");
                    }
                }
                finally
                {
                    PopGenericParameters(genericMark);
                }
            }
        }
        finally
        {
            _globalPrefix = savedPrefix;
            _currentClassName = savedClass;
            _thisExpression = savedThis;
        }
    }

    private void EmitStaticFieldInitializers(CSharpSourceWriter writer)
    {
        var savedPrefix = _globalPrefix;
        var savedClass = _currentClassName;
        var savedThis = _thisExpression;
        _globalPrefix = string.Empty;
        _currentClassName = null;
        _thisExpression = "this";
        try
        {
            foreach (var decl in _classOrder)
            {
                if ((!decl.IsClass && !decl.IsMixin) || decl.IsExternal) continue;
                _currentClassName = decl.Name;
                var genericMark = PushGenericParameters(ClassGenericParameters(decl));
                try
                {
                    foreach (var field in decl.OwnFields.Where(static field => field.IsStatic))
                    {
                        if (IsDeferredStaticField(decl, field)) continue;
                        _statementPosition = field.Position;
                        var value = EmitExpression(field.Value);
                        var runtimeAnnotation = RuntimeAnnotation(field.Annotation);
                        if (runtimeAnnotation is not null &&
                            field.Value is not ScalarLiteralExpression { IsImplicitFieldDefault: true })
                            value = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                                    $"{value}, {CSharpLiteralEncoder.String(runtimeAnnotation)}, " +
                                    $"{CSharpLiteralEncoder.String(field.Name)}, {PositionExpression(field.Position)})";
                        writer.WriteLine($"{StaticFieldName(decl, field)} = {value};");
                    }

                }
                finally
                {
                    PopGenericParameters(genericMark);
                }
            }
        }
        finally
        {
            _globalPrefix = savedPrefix;
            _currentClassName = savedClass;
            _thisExpression = savedThis;
        }
    }
}
