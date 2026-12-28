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
        if (_currentClassName == owner.Name) return true;
        if (!isProtected) return false;
        var current = _currentClassName;
        while (_classes.TryGetValue(current, out var decl) && decl.ParentName is { } parent)
        {
            if (parent == owner.Name) return true;
            current = parent;
        }

        return false;
    }

    /// <summary>
    /// mixin 成员会展开到使用它的类中生成，此时当前类不是隐藏存储的声明者。只有属性访问器经 this 访问
    /// 同一声明里该属性自己的隐藏存储才放行；按声明来源比对，使用类、派生类与外部代码仍受 private 约束。
    /// </summary>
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
                any = true;
            }
        }

        if (any) writer.WriteLine();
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
                foreach (var field in decl.OwnFields.Where(static field => field.IsStatic))
                {
                    _statementPosition = field.Position;
                    writer.WriteLine($"{StaticFieldName(decl, field)} = {EmitExpression(field.Value)};");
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
