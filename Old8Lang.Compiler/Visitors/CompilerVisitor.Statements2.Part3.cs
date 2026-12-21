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
    /// <summary>
    /// 在异步状态机里发射 try 成功分支：只有 try 体正常落底（标志置位）才进入 else，
    /// 并把 try 体内被块作用域隐藏的分支绑定重新暴露给 else。
    /// </summary>
    private void EmitAsyncElse(TryStatement node, string normalFlagVar)
    {
        var skipElseLabel = ilGenerator.DefineLabel();
        local.LoadVariable(ilGenerator, normalFlagVar, node.Position);
        ilGenerator.Emit(OpCodes.Brfalse, skipElseLabel);

        var elseScope = local.PushBlockScope();
        try
        {
            local.BindTryElseBindings(node);
            local.BindTryElseAsyncBindings(ilGenerator, node);
            node.ElseBlock!.Accept(this);
        }
        finally
        {
            local.PopBlockScope(elseScope);
        }

        ilGenerator.MarkLabel(skipElseLabel);
    }

    /// <summary>
    /// 在外层异步 finally guard 内部发射同步 try/catch 块（catch 体本身不含挂起点）。
    /// </summary>
    private void EmitSyncCatchInsideGuard(TryStatement node, IAsyncStateMachineGenerator sm, string? normalFlagVar)
    {
        var innerEndLabel = ilGenerator.DefineLabel();
        var handlerDepthLocal = ilGenerator.DeclareLocal(typeof(int));
        EmitSaveHandlerDepth(ilGenerator, handlerDepthLocal);

        sm.MarkProtectedRegionPreEntry(ilGenerator, node);
        ilGenerator.BeginExceptionBlock();
        sm.EnterProtectedRegion(ilGenerator, node);

        var prevProtected = local.IsInProtectedRegion;
        local.IsInProtectedRegion = true;
        node.TryBlock.Accept(this);

        if (normalFlagVar is not null)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            local.StoreVariable(ilGenerator, normalFlagVar, node.Position);
            local.EndTryElseCapture(node);
        }

        ilGenerator.BeginCatchBlock(typeof(Exception));
        var exceptionLocal = ilGenerator.DeclareLocal(typeof(Exception));
        ilGenerator.Emit(OpCodes.Stloc, exceptionLocal);
        var captureLocal = ilGenerator.DeclareLocal(typeof(CapturedLangError));
        var boundLocal = ilGenerator.DeclareLocal(typeof(object));
        EmitPrepareCatchEntry(ilGenerator, exceptionLocal, captureLocal, boundLocal,
            handlerDepthLocal, node.Position);

        foreach (var clause in node.CatchClauses)
        {
            var nextCatchLabel = ilGenerator.DefineLabel();
            var filter = clause.Filter;
            var catchBlock = clause.Body;

            EmitCatchClauseTypeMatch(exceptionLocal, clause, nextCatchLabel);

            EmitPushHandlerState(ilGenerator, boundLocal, captureLocal, handlerDepthLocal);

            // 命名 catch 用自己的变量名；裸 catch 绑定隐含名 exception。
            var catchVariableName = ResolveCatchVariableName(clause);

            CatchBindingScope? bindingScope = null;
            if (catchVariableName is not null)
            {
                bindingScope = BeginCatchBinding(catchVariableName, boundLocal);
            }

            if (filter is not null)
            {
                EmitCatchFilterCheck(filter, nextCatchLabel);
            }

            var bodyDoneLabel = ilGenerator.DefineLabel();
            ilGenerator.BeginExceptionBlock();
            local.IsInProtectedRegion = true;
            catchBlock.Accept(this);
            ilGenerator.Emit(OpCodes.Leave, bodyDoneLabel);
            ilGenerator.BeginFinallyBlock();
            EmitPopHandlerState(ilGenerator);
            ilGenerator.EndExceptionBlock();
            ilGenerator.MarkLabel(bodyDoneLabel);
            local.IsInProtectedRegion = prevProtected;

            if (bindingScope is not null)
            {
                EndCatchBinding(bindingScope);
            }
            ilGenerator.Emit(OpCodes.Leave, innerEndLabel);
            ilGenerator.MarkLabel(nextCatchLabel);
        }

        ilGenerator.Emit(OpCodes.Rethrow);
        ilGenerator.EndExceptionBlock();

        local.IsInProtectedRegion = prevProtected;
        ilGenerator.MarkLabel(innerEndLabel);
    }

    /// <summary>
    /// 发射异步 catch 降级：CLR catch 块仅保存异常并匹配索引，catch 块体搬移到 EndExceptionBlock 之后。
    /// </summary>
    private void EmitAsyncCatchCore(TryStatement node, IAsyncStateMachineGenerator sm, int id, string? normalFlagVar)
    {
        var caughtExVar = $"<>c_ex_{id}";
        var matchedIdxVar = $"<>c_idx_{id}";
        local.DefineVariable(ilGenerator, caughtExVar, typeof(Exception));
        local.DefineVariable(ilGenerator, matchedIdxVar, typeof(int));
        var handlerDepthLocal = ilGenerator.DeclareLocal(typeof(int));
        var captureLocal = ilGenerator.DeclareLocal(typeof(CapturedLangError));
        var boundLocal = ilGenerator.DeclareLocal(typeof(object));
        EmitSaveHandlerDepth(ilGenerator, handlerDepthLocal);

        var catchDispatchLabel = ilGenerator.DefineLabel();
        var afterCatchLabel = ilGenerator.DefineLabel();
        var catchBindingFields = new string?[node.CatchClauses.Count];

        ilGenerator.Emit(OpCodes.Ldc_I4_M1);
        local.StoreVariable(ilGenerator, matchedIdxVar, node.Position);
        ilGenerator.Emit(OpCodes.Ldnull);
        local.StoreVariable(ilGenerator, caughtExVar, node.Position);

        sm.MarkProtectedRegionPreEntry(ilGenerator, node);
        ilGenerator.BeginExceptionBlock();
        sm.EnterProtectedRegion(ilGenerator, node);

        var prevProtected = local.IsInProtectedRegion;
        local.IsInProtectedRegion = true;
        node.TryBlock.Accept(this);

        if (normalFlagVar is not null)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            local.StoreVariable(ilGenerator, normalFlagVar, node.Position);
            local.EndTryElseCapture(node);
        }

        ilGenerator.Emit(OpCodes.Leave, afterCatchLabel);

        ilGenerator.BeginCatchBlock(typeof(Exception));
        var exceptionLocal = ilGenerator.DeclareLocal(typeof(Exception));
        ilGenerator.Emit(OpCodes.Stloc, exceptionLocal);
        ilGenerator.Emit(OpCodes.Ldloc, exceptionLocal);
        local.StoreVariable(ilGenerator, caughtExVar, node.Position);
        EmitPrepareCatchEntry(ilGenerator, exceptionLocal, captureLocal, boundLocal,
            handlerDepthLocal, node.Position);

        for (var i = 0; i < node.CatchClauses.Count; i++)
        {
            var clause = node.CatchClauses[i];
            var filter = clause.Filter;
            var nextCatchLabel = ilGenerator.DefineLabel();

            EmitCatchClauseTypeMatch(exceptionLocal, clause, nextCatchLabel);

            EmitPushHandlerState(ilGenerator, boundLocal, captureLocal, handlerDepthLocal);

            var catchVariableName = ResolveCatchVariableName(clause);
            CatchBindingScope? bindingScope = null;
            if (catchVariableName is not null)
            {
                bindingScope = BeginCatchBinding(catchVariableName, boundLocal);
                catchBindingFields[i] = bindingScope.HiddenFieldName;
            }

            if (filter is not null)
            {
                EmitCatchFilterCheck(filter, nextCatchLabel);
            }

            if (bindingScope is not null)
            {
                EndCatchBinding(bindingScope);
            }

            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            local.StoreVariable(ilGenerator, matchedIdxVar, node.Position);
            ilGenerator.Emit(OpCodes.Leave, catchDispatchLabel);

            ilGenerator.MarkLabel(nextCatchLabel);
        }

        ilGenerator.Emit(OpCodes.Rethrow);
        ilGenerator.EndExceptionBlock();
        local.IsInProtectedRegion = prevProtected;

        // 搬移到 CLR 异常块外部的 catch 体分派（可自由 await）
        ilGenerator.MarkLabel(catchDispatchLabel);
        for (var i = 0; i < node.CatchClauses.Count; i++)
        {
            var clause = node.CatchClauses[i];
            var catchBlock = clause.Body;
            var nextDispatchLabel = ilGenerator.DefineLabel();

            local.LoadVariable(ilGenerator, matchedIdxVar, node.Position);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Bne_Un, nextDispatchLabel);

            // 命名 catch 用自己的变量名；裸 catch 绑定隐含名 exception。
            var dispatchVariableName = ResolveCatchVariableName(clause);

            CatchBindingScope? dispatchScope = null;
            if (dispatchVariableName is not null)
            {
                dispatchScope = BeginExistingAsyncCatchBinding(
                    dispatchVariableName, catchBindingFields[i]!);
            }

            catchBlock.Accept(this);
            EmitPopHandlerState(ilGenerator);

            if (dispatchScope is not null)
            {
                EndCatchBinding(dispatchScope);
            }

            ilGenerator.Emit(OpCodes.Br, afterCatchLabel);
            ilGenerator.MarkLabel(nextDispatchLabel);
        }

        ilGenerator.MarkLabel(afterCatchLabel);
    }

    /// <summary>
    /// 检查语句是否包含 Return 语句
    /// </summary>
    private bool ContainsReturnStatement(OldStatement statement)
    {
        if (statement is ReturnStatement) return true;
        for (int i = 0; i < statement.Count; i++)
        {
            var child = statement[i];
            if (child != null && ContainsReturnStatement(child)) return true;
        }
        return false;
    }

    /// <summary>
    /// 访问 YieldStatement 节点（编译器）
    /// </summary>
    public object? VisitYieldStatement(YieldStatement node)
    {
        if (local.AsyncStateMachineGenerator is { IsAsyncGenerator: true } asyncGen)
        {
            node.YieldExpression.Accept(this);
            var valueType = node.YieldExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            asyncGen.EmitYield(ilGenerator, node, valueType);
            return null;
        }

        // 同步生成器在 IL 后端没有实现：`yield` 不会发射任何指令，
        // 而调用方仍按「函数返回生成器对象」使用，整个方法会被 JIT 判为无效 IL。
        // 这里给出明确错误，避免把无效 IL 留到运行期。
        throw new CompilerException(
            "IL 模式暂不支持同步生成器（yield）：该语句没有 IL 实现，请改用解释器或虚拟机模式执行",
            node.Position);
    }

    private static bool ContainsYieldStatement(OldStatement? statement)
    {
        switch (statement)
        {
            case null:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                return false;
            case YieldStatement:
                return true;
            case BlockStatement block:
                for (var i = 0; i < block.Count; i++)
                {
                    if (ContainsYieldStatement(block[i])) return true;
                }
                return false;
            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    if (ContainsYieldStatement(child.Block)) return true;
                }
                return ContainsYieldStatement(ifStmt.ElseBlock);
            case WhileStatement whileStmt:
                return ContainsYieldStatement(whileStmt.Block);
            case ForStatement forStmt:
                return ContainsYieldStatement(forStmt.Block);
            case ForInStatement forInStmt:
                return ContainsYieldStatement(forInStmt.Body);
            case AsyncForInStatement asyncForInStmt:
                return ContainsYieldStatement(asyncForInStmt.Body);
            case SwitchStatement switchStmt:
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    if (ContainsYieldStatement(caseStmt.BlockStatement)) return true;
                }
                return ContainsYieldStatement(switchStmt.DefaultBlockStatement);
            case CaseStatement caseStmt:
                return ContainsYieldStatement(caseStmt.BlockStatement);
            case SelectStatement selectStmt:
                foreach (var selectCase in selectStmt.Cases)
                {
                    if (ContainsYieldStatement(selectCase.BlockStatement)) return true;
                }
                return ContainsYieldStatement(selectStmt.DefaultCase);
            case TryStatement tryStmt:
                if (ContainsYieldStatement(tryStmt.TryBlock)) return true;
                foreach (var clause in tryStmt.CatchClauses)
                {
                    if (ContainsYieldStatement(clause.Body)) return true;
                }
                return ContainsYieldStatement(tryStmt.FinallyBlock);
            case UsingStatement usingStmt:
                return ContainsYieldStatement(usingStmt.BlockStatement);
            case DeferStatement deferStmt:
                return ContainsYieldStatement(deferStmt.Statement);
            default:
                for (var i = 0; i < statement.Count; i++)
                {
                    if (ContainsYieldStatement(statement[i])) return true;
                }
                return false;
        }
    }

    /// <summary>
    /// 访问 CaseStatement 节点（编译器）
    /// </summary>
    public object? VisitCaseStatement(CaseStatement node)
    {
        // CaseStatement 由 SwitchStatement 的 IL 生成逻辑直接处理；独立访问时按原实现生成。
        var labelCase = ilGenerator.DefineLabel();
        node.Expression.Accept(this);
        ilGenerator.Emit(OpCodes.Br, labelCase);
        ilGenerator.MarkLabel(labelCase);
        node.BlockStatement.Accept(this);
        return null;
    }

    /// <summary>
    /// 访问 ClassInit 节点（编译器）
    /// </summary>
    public object? VisitClassInit(ClassInit node)
    {
        // 前向物化父类时会重入本方法（A extends B、B extends A 会无限递归）。
        // 用「正在生成」集合发现循环继承，抛出可捕获的语言错误而不是栈溢出。
        var className = node.Syntax.ClassName;
        if (!local.MaterializingClasses.Add(node))
        {
            throw new TypeError(node.Position,
                $"检测到循环继承：类 '{className}' 直接或间接继承了自身");
        }

        try
        {
            return VisitClassInitCore(node);
        }
        finally
        {
            local.MaterializingClasses.Remove(node);
        }
    }

    /// <summary>
    /// 登记块内全部类声明（类名 → 声明节点），供 <see cref="VisitClassInitCore"/> 解析前向父链。
    /// </summary>
    /// <remarks>
    /// 块的声明部分（<see cref="BlockStatement.ImportStatements"/>）按源码顺序逐个编译，
    /// 子类写在父类之前时，父类此时还不在 <see cref="LocalManager.ClassVar"/> 里，
    /// 父链会退回 <c>LangObject</c>、父类字段/方法对子类不可见。先登记声明节点，
    /// 解析父类时再按需物化，保持解释器「类声明整体可见」的语义。
    /// </remarks>
    private static void RegisterForwardClassDeclarations(BlockStatement block, LocalManager target)
    {
        foreach (var statement in block.ImportStatements)
        {
            if (statement is ClassInit classInit)
            {
                target.PendingClassDeclarations.TryAdd(classInit.Syntax.ClassName, classInit);
            }
        }
    }

    /// <summary>
    /// 父类写在本类之后（前向声明）时，先按登记表物化父类类型，供常规父链解析使用。
    /// </summary>
    private void MaterializeForwardParentClass(ClassInit node, LocalManager target)
    {
        var template = node.GetTypeTemplate();
        var parentClassName = template.ParentClassName;
        if (string.IsNullOrEmpty(parentClassName))
        {
            return;
        }

        // 父类已生成，或已是泛型模板（裸泛型父类由下方的特化分支处理）。
        if (target.ClassVar.ContainsKey(parentClassName) ||
            target.GenericClasses.ContainsKey(parentClassName))
        {
            return;
        }

        if (!target.PendingClassDeclarations.TryGetValue(parentClassName, out var pending) ||
            pending is not ClassInit pendingClass)
        {
            return;
        }

        // 直接物化父类：VisitClassInit 的「正在生成」集合负责发现 A extends B、B extends A
        // 这类循环继承并抛语言错误，这里不要重复登记父类名。
        pendingClass.Accept(this);
    }

    private TypeTemplate ResolveClassTemplateForCompiler(ClassInit node, LocalManager target)
    {
        if (!ClassSyntaxRuntimeFactory.ContainsColonInheritance(node.Syntax))
        {
            return node.GetTypeTemplate();
        }

        var classified = ClassInheritanceClassifier.Classify(
            node.Syntax,
            name => ResolveInheritableSymbolForCompiler(name, target));

        return ClassSyntaxRuntimeFactory.CreateResolved(
            node.Syntax,
            classified,
            nested => ResolveClassTemplateForCompiler(nested, target));
    }

    private static ResolvedInheritableSymbol ResolveInheritableSymbolForCompiler(string name, LocalManager target)
    {
        if (ClassInheritanceClassifier.IsBuiltinNonInheritableName(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (target.PendingClassDeclarations.TryGetValue(name, out var pending) &&
            pending is ClassInit pendingInit)
        {
            var syntax = pendingInit.Syntax;
            var kind = syntax.IsInterface
                ? InheritableSymbolKind.Interface
                : syntax.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                syntax.ClassName,
                syntax.GenericParameters is { Count: > 0 },
                syntax.GenericParameters?.Count ?? 0);
        }

        if (target.GenericClasses.TryGetValue(name, out var genericTemplate))
        {
            var kind = genericTemplate.IsInterface
                ? InheritableSymbolKind.Interface
                : genericTemplate.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                genericTemplate.ClassName,
                genericTemplate.IsGeneric,
                genericTemplate.GenericParameters?.Count ?? 0);
        }

        if (target.Interpreter?.Manager.GetAny(new LangId(name)) is TypeTemplate runtimeTemplate)
        {
            var kind = runtimeTemplate.IsInterface
                ? InheritableSymbolKind.Interface
                : runtimeTemplate.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                runtimeTemplate.ClassName,
                runtimeTemplate.IsGeneric,
                runtimeTemplate.GenericParameters?.Count ?? 0);
        }

        if (target.ClassVar.TryGetValue(name, out var compiledType))
        {
            if (compiledType.IsEnum)
            {
                return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
            }

            var kind = compiledType.IsInterface
                ? InheritableSymbolKind.Interface
                : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(kind, name);
        }

        if (target.DelegateVar.ContainsKey(name) ||
            target.LocalVar.ContainsKey(name) ||
            target.Interpreter?.Manager.GetValue(new LangId(name)) is not null)
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (LangErrorTypes.IsSubclassable(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        return new ResolvedInheritableSymbol(InheritableSymbolKind.Unknown, name);
    }

} 
