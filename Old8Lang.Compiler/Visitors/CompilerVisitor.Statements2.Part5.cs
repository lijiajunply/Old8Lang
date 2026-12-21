using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using System.Reflection.Emit;
using Old8Lang.Compiler.Helpers;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;

namespace Old8Lang.AST.Visitor;
partial class CompilerVisitor
{
    private Dictionary<string, Type> CompileNestedClasses(ClassInit node, LocalManager local)
    {
        var nestedTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
        var template = node.GetTypeTemplate();

        foreach (var memberExpr in EnumerateTemplateMembers(template))
        {
            if (memberExpr is not TypeTemplate nestedTemplate)
            {
                continue;
            }

            var qualifiedName = template.ClassName + "." + nestedTemplate.ClassName;
            if (!local.ClassVar.ContainsKey(qualifiedName))
            {
                var qualifiedTemplate = new TypeTemplate(
                    qualifiedName,
                    nestedTemplate.Variates,
                    nestedTemplate.StaticVariates,
                    nestedTemplate.ParentClassName,
                    nestedTemplate.IsMixin,
                    nestedTemplate.MixinNames,
                    nestedTemplate.ImplementsNames,
                    nestedTemplate.IsInterface,
                    nestedTemplate.IsAbstract,
                    nestedTemplate.GenericParameters,
                    nestedTemplate.ParentGenericTypeParameters,
                    nestedTemplate.Position);

                var nestedInit = ClassInitRuntimeExtensions.CreateForTemplate(qualifiedTemplate);
                nestedInit.Accept(this);
            }

            if (local.ClassVar.TryGetValue(qualifiedName, out var nestedType) && nestedType is Type completedType)
            {
                nestedTypes[nestedTemplate.ClassName] = completedType;
            }
        }

        return nestedTypes;
    }

    /// <summary>
    /// 为泛型类生成一个非泛型的「静态外壳」类型。
    /// </summary>
    /// <remarks>
    /// 泛型类的静态成员属于未特化的类本身：解释器把 <c>Holder.count</c> 解析到同一个
    /// TypeTemplate，两种特化都读写同一份存储。IL 的泛型类只登记模板、不生成类型，
    /// 因此 <c>Holder.count</c> / <c>Holder.bump()</c> 会被当成未声明变量。
    /// 这里为模板生成只含静态字段与静态方法的同名类型，并登记到 <see cref="LocalManager.ClassVar"/>，
    /// 让类名的静态访问和普通类一样解析；特化类型随后复用外壳的静态字段，实现跨特化共享。
    /// 静态成员签名或方法体引用类型参数时（无法在不特化的前提下编译）不生成外壳，退回旧行为。
    /// </remarks>
    private void TryDefineGenericStaticShell(ClassInit node, LocalManager local)
    {
        var template = node.GetTypeTemplate();
        var className = template.ClassName;

        // 没有静态成员就不生成外壳：否则同名非泛型类型会抢占类名解析，
        // 使 Box<T> 这类只有实例方法的泛型类在 'Box(...)' 调用时找不到实例方法。
        if (template.StaticVariates.Count == 0)
        {
            return;
        }

        if (local.ClassVar.ContainsKey(className))
        {
            return;
        }

        if (!GenericStaticMembersAreTypeParameterFree(template))
        {
            return;
        }

        try
        {
            var shellTemplate = new TypeTemplate(
                className,
                new Dictionary<ClassMemberId, LangExpression>(),
                template.StaticVariates,
                null,
                false,
                null,
                null,
                false,
                false,
                null,
                null,
                template.Position);
            var shellInit = ClassInitRuntimeExtensions.CreateForTemplate(shellTemplate);
            shellInit.Accept(this);
        }
        catch (Exception)
        {
            // 外壳只是解析入口；生成失败时撤销登记，让静态成员仍按原路径（经特化类型）处理。
            local.ClassVar.Remove(className);
        }
    }

    /// <summary>
    /// 判断泛型类的静态成员签名是否完全不含类型参数。
    /// </summary>
    private static bool GenericStaticMembersAreTypeParameterFree(TypeTemplate template)
    {
        if (template.GenericParameters is not { Count: > 0 } genericParameters)
        {
            return true;
        }

        var parameterNames = genericParameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);

        bool ReferencesTypeParameter(string? annotation)
        {
            if (string.IsNullOrWhiteSpace(annotation))
            {
                return false;
            }

            var tokens = annotation.Split(
                ['<', '>', ',', '?', '[', ']', '(', ')', '.', ' ', '\t'],
                StringSplitOptions.RemoveEmptyEntries);
            return tokens.Any(parameterNames.Contains);
        }

        foreach (var (memberId, memberExpr) in template.StaticVariates)
        {
            if (ReferencesTypeParameter(memberId.AssumptionType))
            {
                return false;
            }

            if (memberExpr is not FuncLangValue funcValue)
            {
                continue;
            }

            if (ReferencesTypeParameter(funcValue.Id?.AssumptionType))
            {
                return false;
            }

            if (funcValue.Ids is { } parameters &&
                parameters.Any(parameter => ReferencesTypeParameter(parameter.AssumptionType)))
            {
                return false;
            }
        }

        return true;
    }
}
 
