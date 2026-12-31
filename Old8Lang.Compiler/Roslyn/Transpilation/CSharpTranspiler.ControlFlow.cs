using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void EmitBody(CSharpSourceWriter writer, OldStatement body)
    {
        var wrapSignals = HasFinallyControl(body);
        if (wrapSignals)
        {
            writer.WriteLine("try");
            writer.WriteLine("{");
            writer.Indent();
        }

        if (body is BlockStatement block)
        {
            EmitBlock(writer, block);
        }
        else
        {
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                EmitStatement(writer, body);
                EmitPendingFunctions(writer);
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }
        }

        if (wrapSignals)
        {
            writer.Dedent();
            writer.WriteLine("}");
            writer.WriteLine("catch (global::Old8Lang.Runtime.IlSupport.IlControlSignalException __sig)");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine("if (__sig.Kind == global::Old8Lang.Runtime.IlSupport.IlControlKind.Break) break;");
            writer.WriteLine("if (__sig.Kind == global::Old8Lang.Runtime.IlSupport.IlControlKind.Continue) continue;");
            writer.WriteLine("throw;");
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private void EmitLoopBodySignalsStart(CSharpSourceWriter writer, bool wrap)
    {
        if (!wrap) return;
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Indent();
    }

    private void EmitLoopBodySignalsEnd(CSharpSourceWriter writer, bool wrap)
    {
        if (!wrap) return;
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("catch (global::Old8Lang.Runtime.IlSupport.IlControlSignalException __sig)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("if (__sig.Kind == global::Old8Lang.Runtime.IlSupport.IlControlKind.Break) break;");
        writer.WriteLine("if (__sig.Kind == global::Old8Lang.Runtime.IlSupport.IlControlKind.Continue) continue;");
        writer.WriteLine("throw;");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitForIn(CSharpSourceWriter writer, ForInStatement forIn)
    {
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            var itemName = "__item_" + _localCounter++;
            writer.WriteLine(
                $"foreach (var {itemName} in {(_typedLowering ? FastOps : DynamicOps)}.Enumerate(" +
                $"{EmitExpression(forIn.Expression)}, {PositionExpression(forIn.Position)}))");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                var ids = forIn.Ids;
                if (ids.Count == 1)
                {
                    DeclareOrAssignLoopVar(writer, ids[0].IdName, itemName);
                }
                else
                {
                    var destructured = "__destr_" + _localCounter++;
                    writer.WriteLine($"var {destructured} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Destructure({itemName}, {ids.Count});");
                    for (var i = 0; i < ids.Count; i++)
                    {
                        DeclareOrAssignLoopVar(writer, ids[i].IdName, $"{destructured}[{i}]");
                    }
                }

                EmitLoopFilter(writer, forIn.Filter);
                var wrapForInSignals = HasFinallyControl(forIn.Body);
                EmitLoopBodySignalsStart(writer, wrapForInSignals);
                _loopDepth++;
                try
                {
                    if (forIn.Body is BlockStatement block)
                    {
                        PreRegisterFunctions(block);
                        EmitBlockLocals(writer, block);
                        EmitStatements(writer, block.ImportStatements);
                        EmitStatements(writer, block.OtherStatements);
                    }
                    else
                    {
                        EmitStatement(writer, forIn.Body);
                    }

                    EmitPendingFunctions(writer);
                }
                finally
                {
                    _loopDepth--;
                }

                EmitLoopBodySignalsEnd(writer, wrapForInSignals);
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }

            EmitPendingFunctions(writer);
        }
        finally
        {
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private void EmitAsyncForIn(CSharpSourceWriter writer, AsyncForInStatement asyncForIn)
    {
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            var itemName = "__item_" + _localCounter++;
            var source = EmitExpression(asyncForIn.Expression);
            if (_inAsyncFunction)
            {
                writer.WriteLine(
                    $"await foreach (var {itemName} in global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.EnumerateAsync({source}))");
            }
            else
            {
                writer.WriteLine(
                    $"foreach (var {itemName} in global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.EnumerateBlocking({source}))");
            }
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                var ids = asyncForIn.Ids;
                if (ids.Count == 1)
                {
                    DeclareOrAssignLoopVar(writer, ids[0].IdName, itemName);
                }
                else
                {
                    var destructured = "__destr_" + _localCounter++;
                    writer.WriteLine(
                        $"var {destructured} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Destructure({itemName}, {ids.Count});");
                    for (var i = 0; i < ids.Count; i++)
                    {
                        DeclareOrAssignLoopVar(writer, ids[i].IdName, $"{destructured}[{i}]");
                    }
                }

                EmitLoopFilter(writer, asyncForIn.Filter);
                var wrapAsyncSignals = HasFinallyControl(asyncForIn.Body);
                EmitLoopBodySignalsStart(writer, wrapAsyncSignals);
                _loopDepth++;
                try
                {
                    if (asyncForIn.Body is BlockStatement block)
                    {
                        PreRegisterFunctions(block);
                        EmitBlockLocals(writer, block);
                        EmitStatements(writer, block.ImportStatements);
                        EmitStatements(writer, block.OtherStatements);
                    }
                    else
                    {
                        EmitStatement(writer, asyncForIn.Body);
                    }

                    EmitPendingFunctions(writer);
                }
                finally
                {
                    _loopDepth--;
                }

                EmitLoopBodySignalsEnd(writer, wrapAsyncSignals);
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }

            EmitPendingFunctions(writer);
        }
        finally
        {
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private void EmitLoopFilter(CSharpSourceWriter writer, LangExpression? filter)
    {
        if (filter is null) return;
        DeclarePatternBindings(writer, filter, forceShadow: true);
        var condition = EmitConditionExpression(filter);
        writer.WriteLine($"if (!({condition})) continue;");
    }

    private void DeclareOrAssignLoopVar(CSharpSourceWriter writer, string name, string valueExpression)
    {
        if (name == "_") return;
        var slot = DeclareLocal(null, name);
        if (slot.HasDeletion) writer.WriteLine($"bool {slot.AliveName} = true;");
        writer.WriteLine($"object? {slot.CSharpName} = {valueExpression};");
    }

    private void EmitFor(CSharpSourceWriter writer, ForStatement forStatement)
    {
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            string init;
            string? loopName = null;
            LocalSlot? outerSlot = null;
            if (forStatement.Init.Id is { } initId)
            {
                outerSlot = DeclareLocal(null, initId.IdName);
                if (outerSlot.HasDeletion) writer.WriteLine($"bool {outerSlot.AliveName} = true;");
                if (forStatement.Init.Value is ResultPropagationExpression initPropagation)
                {
                    writer.WriteLine($"object? {outerSlot.CSharpName} = null;");
                    var loweredInit = Old8Lang.Execution.ResultPropagationLowering.Lower(
                        forStatement.Init, initPropagation, _currentReturnAnnotation,
                        forStatement.Init.Position, IsBuiltinResultDeclaration());
                    foreach (var loweredStatement in loweredInit)
                        EmitStatement(writer, loweredStatement);
                    init = string.Empty;
                }
                else
                {
                    init = $"object? {outerSlot.CSharpName} = {EmitExpression(forStatement.Init.Value)}";
                }
                loopName = initId.IdName;
            }
            else
            {
                init = EmitSetAsExpression(forStatement.Init);
            }

            var condition = $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({EmitExpression(forStatement.Condition)}, {PositionExpression(forStatement.Condition.Position)})";
            var iterator = forStatement.Operation is SetStatement opSet
                ? EmitSetAsExpression(opSet)
                : throw Unsupported("R1 转译器暂不支持该 for 迭代语句", forStatement.Operation.Position);
            writer.WriteLine($"for ({init}; {condition}; {iterator})");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                LocalSlot? innerSlot = null;
                if (loopName is not null && outerSlot is not null)
                {
                    innerSlot = DeclareLocal(null, loopName);
                    if (innerSlot.HasDeletion) writer.WriteLine($"bool {innerSlot.AliveName} = true;");
                    writer.WriteLine($"object? {innerSlot.CSharpName} = {outerSlot.CSharpName};");
                }

                if (forStatement.Block is BlockStatement block)
                {
                    PreRegisterFunctions(block);
                }

                if (innerSlot is not null && outerSlot is not null)
                {
                    writer.WriteLine("try");
                    writer.WriteLine("{");
                    writer.Indent();
                }

                var wrapForSignals = HasFinallyControl(forStatement.Block);
                EmitLoopBodySignalsStart(writer, wrapForSignals);
                _loopDepth++;
                try
                {
                    if (forStatement.Block is BlockStatement bodyBlock)
                    {
                        EmitBlockLocals(writer, bodyBlock);
                        EmitStatements(writer, bodyBlock.ImportStatements);
                        EmitStatements(writer, bodyBlock.OtherStatements);
                    }
                    else
                    {
                        EmitStatement(writer, forStatement.Block);
                    }

                    EmitPendingFunctions(writer);
                }
                finally
                {
                    _loopDepth--;
                }

                EmitLoopBodySignalsEnd(writer, wrapForSignals);

                if (innerSlot is not null && outerSlot is not null)
                {
                    writer.Dedent();
                    writer.WriteLine("}");
                    writer.WriteLine("finally");
                    writer.WriteLine("{");
                    writer.Indent();
                    writer.WriteLine($"{outerSlot.CSharpName} = {innerSlot.CSharpName};");
                    writer.Dedent();
                    writer.WriteLine("}");
                }
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }

            EmitPendingFunctions(writer);
        }
        finally
        {
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private string EmitSetAsExpression(SetStatement set)
    {
        if (set.Id is not null)
        {
            if (set.Id.IdName == "_") return EmitExpression(set.Value);
            if (FindLocal(set.Id.IdName) is { } local)
            {
                return $"{local.CSharpName} = {SlotStore(local, EmitExpression(set.Value))}";
            }

            if (_plan.TopLevel.ContainsKey(set.Id.IdName))
            {
                return EmitTopLevelAssignExpression(set.Id.IdName, set.Value, set.Position);
            }

            var slot = DeclareLocal(null, set.Id.IdName);
            return $"{slot.CSharpName} = {EmitExpression(set.Value)}";
        }

        throw Unsupported("R1 转译器暂不支持该赋值表达式", set.Position);
    }

    private void EmitSwitch(CSharpSourceWriter writer, SwitchStatement switchStatement)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var switchCase in switchStatement.SwitchCaseList)
        {
            PredeclareSwitchCaseVariables(writer, switchCase.BlockStatement, declared);
        }

        if (switchStatement.DefaultBlockStatement is not null)
        {
            PredeclareSwitchCaseVariables(writer, switchStatement.DefaultBlockStatement, declared);
        }

        var subject = "__switch_" + _localCounter++;
        writer.WriteLine($"object? {subject} = {EmitExpression(switchStatement.SwitchExpression)};");
        var first = true;
        foreach (var switchCase in switchStatement.SwitchCaseList)
        {
            var keyword = first ? "if" : "else if";
            if (switchCase.Expression is RangeLiteralExpression range)
            {
                var start = range.Start is null ? "null" : EmitExpression(range.Start);
                var end = range.End is null ? "null" : EmitExpression(range.End);
                writer.WriteLine(
                    $"{keyword} (global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.MatchRange(" +
                    $"{subject}, {start}, {end}, {(range.IncludeStart ? "true" : "false")}, " +
                    $"{(range.IncludeEnd ? "true" : "false")}))");
            }
            else
            {
                writer.WriteLine($"{keyword} (global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Equal({subject}, {EmitExpression(switchCase.Expression)}))");
            }

            EmitSwitchCaseBody(writer, switchCase.BlockStatement);
            first = false;
        }

        if (switchStatement.DefaultBlockStatement is not null)
        {
            if (!first)
            {
                writer.WriteLine("else");
            }

            EmitSwitchCaseBody(writer, switchStatement.DefaultBlockStatement);
        }
    }

    private void PredeclareSwitchCaseVariables(CSharpSourceWriter writer, BlockStatement block,
        HashSet<string> declared)
    {
        foreach (var statement in block.OtherStatements)
        {
            if (statement is not SetStatement { Id: { } id } || id.IdName == "_") continue;
            if (_plan.TopLevel.ContainsKey(id.IdName) || FindLocal(id.IdName) is not null) continue;
            if (!declared.Add(id.IdName)) continue;
            DeclareLocal(writer, id.IdName, id.AssumptionType);
        }
    }

    private void EmitSwitchCaseBody(CSharpSourceWriter writer, BlockStatement block)
    {
        writer.WriteLine("{");
        writer.Indent();
        EmitStatements(writer, block.ImportStatements);
        EmitStatements(writer, block.OtherStatements);
        writer.Dedent();
        writer.WriteLine("}");
    }
}
