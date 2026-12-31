using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.LangParser;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Syntax;
using System.Collections;
using System.Reflection;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void CollectDeferredStaticFields()
    {
        _deferredStaticFieldKeys.Clear();
        var analysisFields = new List<(ClassDecl Decl, ClassFieldDecl Field, string Key, HashSet<string> TopLevel)>();
        var localFieldKeys = new HashSet<string>(StringComparer.Ordinal);

        var localTopLevel = new HashSet<string>(_plan.TopLevel.Keys, StringComparer.Ordinal);
        AddStaticReferenceNames(localTopLevel, _program);
        foreach (var imported in _imports.Variables.Keys) localTopLevel.Add(imported);
        foreach (var imported in _imports.Functions.Keys) localTopLevel.Add(imported);
        foreach (var imported in _imports.Classes.Keys) localTopLevel.Add(imported);
        foreach (var alias in _imports.ModuleAliases.Keys) localTopLevel.Add(alias);

        foreach (var decl in _classOrder)
        {
            if ((!decl.IsClass && !decl.IsMixin) || decl.IsExternal) continue;
            foreach (var field in decl.OwnFields.Where(static field => field.IsStatic))
            {
                var key = StaticFieldKey(decl, field);
                localFieldKeys.Add(key);
                analysisFields.Add((decl, field, key, localTopLevel));
            }
        }

        // 外部模块的静态字段直接复用提供方模块实际算出的延迟键集合，
        // 避免根模块与声明模块各自启发式判定不一致而调用不存在的 getter。
        foreach (var decl in _classOrder)
        {
            if ((!decl.IsClass && !decl.IsMixin) || !decl.IsExternal) continue;
            if (_deferredStaticFields is not null &&
                _deferredStaticFields.TryGet(decl.ModulePrefix, out var providerKeys))
            {
                foreach (var field in decl.OwnFields.Where(static field => field.IsStatic))
                {
                    var key = StaticFieldKey(decl, field);
                    if (providerKeys.Contains(key)) _deferredStaticFieldKeys.Add(key);
                }

                continue;
            }

            var fallbackTopLevel = TopLevelNamesOfExternalModule(decl.ModulePrefix);
            foreach (var field in decl.OwnFields.Where(static field => field.IsStatic))
                analysisFields.Add((decl, field, StaticFieldKey(decl, field), fallbackTopLevel));
        }

        var dependencies = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var item in analysisFields)
        {
            AnalyzeStaticInitializer(item.Decl, item.Field.Value, item.TopLevel,
                out var referencesTopLevel, out var fieldDependencies);
            if (referencesTopLevel) _deferredStaticFieldKeys.Add(item.Key);
            dependencies[item.Key] = fieldDependencies;
        }

        // 传递闭包：初始化表达式引用另一个延迟静态字段时，自身也必须延迟，
        // 否则会在模块体尚未初始化完时提前触发对方求值。
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var item in analysisFields)
            {
                if (_deferredStaticFieldKeys.Contains(item.Key)) continue;
                if (!dependencies[item.Key].Any(_deferredStaticFieldKeys.Contains)) continue;
                _deferredStaticFieldKeys.Add(item.Key);
                changed = true;
            }
        }

        if (_deferredStaticFields is not null)
        {
            _deferredStaticFields.Publish(_modulePrefix,
                localFieldKeys.Where(_deferredStaticFieldKeys.Contains));
        }
    }

    private HashSet<string> TopLevelNamesOfExternalModule(string modulePrefix)
    {
        var info = _imports.ImportedModules.Values.FirstOrDefault(candidate =>
            string.Equals(candidate.ModulePrefix, modulePrefix, StringComparison.Ordinal));
        if (info is null) return new HashSet<string>(StringComparer.Ordinal);
        try
        {
            var names = new HashSet<string>(VariableSlotPlanner.Plan(info.Program).TopLevel.Keys,
                StringComparer.Ordinal);
            AddStaticReferenceNames(names, info.Program);
            AddImportedReferenceNames(names, info.Program, modulePrefix);
            return names;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }
    }

    /// <summary>把外部模块通过 import 引入的本地符号名（含别名）加入延迟静态判定集合。</summary>
    private void AddImportedReferenceNames(HashSet<string> names, BlockStatement program, string modulePrefix)
    {
        var info = _imports.ImportedModules.Values.FirstOrDefault(candidate =>
            string.Equals(candidate.ModulePrefix, modulePrefix, StringComparison.Ordinal));
        if (info?.ImportedLocalNames is { } importedNames)
        {
            names.UnionWith(importedNames);
            return;
        }

        var sawWildcardImport = false;
        foreach (var statement in program.ImportStatements.Concat(program.OtherStatements))
        {
            if (statement is not ImportStatement import) continue;
            if (import.Specifiers.Count > 0)
            {
                foreach (var specifier in import.Specifiers) names.Add(specifier.Alias);
            }
            else if (import.ModuleAlias is null)
            {
                sawWildcardImport = true;
            }

            if (import.ModuleAlias is { } alias) names.Add(alias);
        }

        if (!sawWildcardImport) return;
        foreach (var module in _imports.ImportedModules.Values)
        {
            if (string.Equals(module.ModulePrefix, modulePrefix, StringComparison.Ordinal)) continue;
            try
            {
                names.UnionWith(VariableSlotPlanner.Plan(module.Program).TopLevel.Keys);
                AddStaticReferenceNames(names, module.Program);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
            {
                // 忽略无法规划的外部模块。
            }
        }
    }

    /// <summary>
    /// 把模块顶层声明的函数与类名也送入静态初始化延迟判定：静态字段初值调用顶层函数/类构造时，
    /// 不能在模块顶层变量尚未初始化、模块 try/catch 尚未建立前就提前求值。
    /// </summary>
    private static void AddStaticReferenceNames(HashSet<string> names, BlockStatement program)
    {
        foreach (var statement in program.ImportStatements.Concat(program.OtherStatements))
        {
            switch (statement)
            {
                case FuncInit { Id: { } funcId }:
                    names.Add(funcId.IdName);
                    break;
                case AsyncFuncInit { Id: { } asyncId }:
                    names.Add(asyncId.IdName);
                    break;
                case ClassInit classInit when !string.IsNullOrEmpty(classInit.Syntax.ClassName):
                    names.Add(classInit.Syntax.ClassName);
                    break;
            }
        }
    }

    private void AnalyzeStaticInitializer(ClassDecl decl, LangExpression expression,
        HashSet<string> topLevelNames, out bool referencesTopLevel, out HashSet<string> fieldDependencies)
    {
        referencesTopLevel = false;
        fieldDependencies = new HashSet<string>(StringComparer.Ordinal);
        if (expression is null) return;
        var stack = new Stack<object>();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        stack.Push(expression);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node)) continue;
            switch (node)
            {
                case LangId id:
                    if (topLevelNames.Contains(id.IdName))
                    {
                        referencesTopLevel = true;
                    }
                    else if (TryFindStaticField(decl, id.IdName, out var bareField, out var bareOwner))
                    {
                        fieldDependencies.Add(StaticFieldKey(bareOwner, bareField));
                    }

                    if (id.DefaultValue is not null) stack.Push(id.DefaultValue);
                    continue;
                case Operation
                {
                    Opera: LangTokenType.Dot,
                    Right: LangId member
                } memberAccess:
                    var handled = false;
                    if (memberAccess.Left is LangId classId &&
                        !topLevelNames.Contains(classId.IdName) &&
                        TryResolveClassForStaticDependency(classId, decl, out var targetClass) &&
                        TryFindStaticField(targetClass, member.IdName, out var targetField, out var targetOwner))
                    {
                        fieldDependencies.Add(StaticFieldKey(targetOwner, targetField));
                        handled = true;
                    }
                    else if (memberAccess.Left is SuperExpression &&
                             TryResolveParentClass(decl, out var parentClass) &&
                             TryFindStaticField(parentClass, member.IdName, out var parentField, out var parentOwner))
                    {
                        fieldDependencies.Add(StaticFieldKey(parentOwner, parentField));
                        handled = true;
                    }

                    if (handled)
                    {
                        continue;
                    }

                    // 成员访问右侧是实例成员名，不是可独立引用的变量；只遍历左侧表达式。
                    if (memberAccess.Left is LangId leftId &&
                        topLevelNames.Contains(leftId.IdName))
                        referencesTopLevel = true;
                    if (memberAccess.Left is not null) stack.Push(memberAccess.Left);
                    continue;
                case LambdaExpression lambda:
                    if (lambda.Body is not null) stack.Push(lambda.Body);
                    continue;
            }

            foreach (var child in AstNodeTraversal.EnumerateChildren(node))
                stack.Push(child);
        }
    }

    private bool TryResolveClassForStaticDependency(LangId id, ClassDecl current, out ClassDecl target)
    {
        target = null!;
        if (_imports.Classes.TryGetValue(id.IdName, out var importedSymbol))
        {
            var imported = _classOrder.FirstOrDefault(candidate =>
                candidate.ModulePrefix == importedSymbol.ModulePrefix &&
                candidate.Name == importedSymbol.Name &&
                (candidate.IsClass || candidate.IsMixin));
            if (imported is not null)
            {
                target = imported;
                return true;
            }
        }

        var local = _classOrder.FirstOrDefault(candidate =>
            candidate.ModulePrefix == current.ModulePrefix &&
            candidate.Name == id.IdName && (candidate.IsClass || candidate.IsMixin));
        if (local is not null)
        {
            target = local;
            return true;
        }

        return false;
    }

    private bool TryResolveParentClass(ClassDecl decl, out ClassDecl parent)
    {
        parent = null!;
        if (decl.ParentName is null) return false;
        var found = _classOrder.FirstOrDefault(candidate =>
            candidate.ModulePrefix == decl.ModulePrefix && candidate.Name == decl.ParentName);
        if (found is null && _classes.TryGetValue(decl.ParentName, out var fallback)) found = fallback;
        if (found is null || (!found.IsClass && !found.IsMixin)) return false;
        parent = found;
        return true;
    }

    private static void CollectClassDeclarations(OldStatement statement, List<ClassInit> output)
    {
        switch (statement)
        {
            case ClassInit classInit:
                output.Add(classInit);
                foreach (var member in classInit.Body.ImportStatements.Concat(classInit.Body.OtherStatements))
                {
                    if (member is ClassInit nested) CollectClassDeclarations(nested, output);
                }
                break;
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements))
                    CollectClassDeclarations(child, output);
                break;
        }
    }

}
