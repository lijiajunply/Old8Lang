using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error.Enhanced;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

public partial class CompilerVisitor
{
    private static int _catchBindingFieldCounter;

    private sealed class CatchBindingScope
    {
        public string Name { get; init; } = "";
        public string? HiddenFieldName { get; set; }
        public bool HadLocal { get; set; }
        public LocalBuilder? Local { get; set; }
        public bool HadLocalType { get; set; }
        public Type? LocalType { get; set; }
        public bool HadNarrowed { get; set; }
        public Type? Narrowed { get; set; }
        public bool HadLogical { get; set; }
        public ITypeInfo? Logical { get; set; }
        public bool HadAnnotation { get; set; }
        public string? Annotation { get; set; }
        public bool HadClearedFlag { get; set; }
        public LocalBuilder? ClearedFlag { get; set; }
        public bool HadDeletionFlag { get; set; }
        public LocalBuilder? DeletionFlag { get; set; }
        public bool HadArgument { get; set; }
        public int ArgumentIndex { get; set; }
        public bool HadPrecomputed { get; set; }
        public Type? Precomputed { get; set; }
        public bool WasReadonly { get; set; }
        public bool WasInheritedReadonly { get; set; }
        public bool WasLocked { get; set; }
        public bool HadDelegateType { get; set; }
        public Type? DelegateType { get; set; }
        public bool HadDelegateReturn { get; set; }
        public Type? DelegateReturn { get; set; }
        public SharedCapturedLocal? SharedCaptured { get; set; }
        public CapturedLocal? Captured { get; set; }
    }

    private CatchBindingScope PrepareCatchBindingScope(string name, string? hiddenFieldName)
    {
        var scope = new CatchBindingScope { Name = name };
        if (local.LocalVar.TryGetValue(name, out var localVar))
        {
            scope.HadLocal = true;
            scope.Local = localVar;
        }

        if (local.LocalVarTypes.TryGetValue(name, out var localType))
        {
            scope.HadLocalType = true;
            scope.LocalType = localType;
        }

        if (local.NarrowedVarTypes.TryGetValue(name, out var narrowed))
        {
            scope.HadNarrowed = true;
            scope.Narrowed = narrowed;
        }

        if (local.LogicalVarTypes.TryGetValue(name, out var logical))
        {
            scope.HadLogical = true;
            scope.Logical = logical;
        }

        if (local.LocalVarAnnotations.TryGetValue(name, out var annotation))
        {
            scope.HadAnnotation = true;
            scope.Annotation = annotation;
        }

        if (local.AnnotationClearedFlags.TryGetValue(name, out var clearedFlag))
        {
            scope.HadClearedFlag = true;
            scope.ClearedFlag = clearedFlag;
        }

        if (local.DeletionValidityFlags.TryGetValue(name, out var deletionFlag))
        {
            scope.HadDeletionFlag = true;
            scope.DeletionFlag = deletionFlag;
        }

        if (local.ArgumentIndices.TryGetValue(name, out var argumentIndex))
        {
            scope.HadArgument = true;
            scope.ArgumentIndex = argumentIndex;
        }

        if (local.PrecomputedSlotTypes.TryGetValue(name, out var precomputed))
        {
            scope.HadPrecomputed = true;
            scope.Precomputed = precomputed;
        }

        scope.WasReadonly = local.ReadonlyNames.Remove(name);
        scope.WasInheritedReadonly = local.InheritedReadonlyNames.Remove(name);
        scope.WasLocked = local.LockedNames.Remove(name);

        if (local.LocalDelegateTypes.TryGetValue(name, out var delegateType))
        {
            scope.HadDelegateType = true;
            scope.DelegateType = delegateType;
        }

        if (local.LocalDelegateReturnTypes.TryGetValue(name, out var delegateReturn))
        {
            scope.HadDelegateReturn = true;
            scope.DelegateReturn = delegateReturn;
        }

        (scope.SharedCaptured, scope.Captured) = local.DetachCapturedLocal(name);

        local.LocalVar.Remove(name);
        local.LocalVarTypes.Remove(name);
        local.NarrowedVarTypes.Remove(name);
        local.LogicalVarTypes.Remove(name);
        local.LocalVarAnnotations.Remove(name);
        local.AnnotationClearedFlags.Remove(name);
        local.DeletionValidityFlags.Remove(name);
        local.ArgumentIndices.Remove(name);
        local.PrecomputedSlotTypes.Remove(name);
        local.LocalDelegateTypes.Remove(name);
        local.LocalDelegateReturnTypes.Remove(name);

        local.BeginCatchShadow(name);
        if (hiddenFieldName is not null)
        {
            scope.HiddenFieldName = hiddenFieldName;
            local.AsyncStateMachineGenerator!.BeginVariableAlias(name, hiddenFieldName);
        }

        return scope;
    }

    private CatchBindingScope BeginCatchBinding(string name, LocalBuilder boundLocal)
    {
        var asyncStorage = local.AsyncStateMachineGenerator is not null;
        string? hiddenFieldName = null;
        if (asyncStorage)
        {
            hiddenFieldName = $"<>catch_binding_{Interlocked.Increment(ref _catchBindingFieldCounter)}";
            local.DefineVariable(ilGenerator, hiddenFieldName, typeof(object));
        }

        var scope = PrepareCatchBindingScope(name, hiddenFieldName);
        if (asyncStorage)
        {
            var field = ((Old8Lang.AsyncGeneration.AsyncStateMachineGenerator)
                local.AsyncStateMachineGenerator!).VariableFields[hiddenFieldName!];
            ilGenerator.Emit(OpCodes.Ldarg_0);
            ilGenerator.Emit(OpCodes.Ldloc, boundLocal);
            ilGenerator.Emit(OpCodes.Stfld, field);
        }
        else
        {
            var wrapper = ilGenerator.DeclareLocal(typeof(object));
            ilGenerator.Emit(OpCodes.Ldloc, boundLocal);
            ilGenerator.Emit(OpCodes.Stloc, wrapper);
            local.AddLocalVar(name, wrapper);
        }

        local.LocalVarTypes[name] = typeof(object);
        return scope;
    }

    private CatchBindingScope BeginExistingAsyncCatchBinding(string name, string hiddenFieldName)
    {
        var scope = PrepareCatchBindingScope(name, hiddenFieldName);
        local.LocalVarTypes[name] = typeof(object);
        return scope;
    }

    private void EndCatchBinding(CatchBindingScope scope)
    {
        var name = scope.Name;
        if (scope.HiddenFieldName is not null)
        {
            local.AsyncStateMachineGenerator?.EndVariableAlias(name);
        }

        local.EndCatchShadow(name);

        local.LocalVar.Remove(name);
        local.LocalVarTypes.Remove(name);
        local.NarrowedVarTypes.Remove(name);
        local.LogicalVarTypes.Remove(name);
        local.LocalVarAnnotations.Remove(name);
        local.AnnotationClearedFlags.Remove(name);
        local.DeletionValidityFlags.Remove(name);
        local.ArgumentIndices.Remove(name);
        local.PrecomputedSlotTypes.Remove(name);
        local.LocalDelegateTypes.Remove(name);
        local.LocalDelegateReturnTypes.Remove(name);
        local.RestoreCapturedLocal(name, scope.SharedCaptured, scope.Captured);

        if (scope.HadLocal) local.LocalVar[name] = scope.Local!;
        if (scope.HadLocalType) local.LocalVarTypes[name] = scope.LocalType!;
        if (scope.HadNarrowed) local.NarrowedVarTypes[name] = scope.Narrowed!;
        if (scope.HadLogical) local.LogicalVarTypes[name] = scope.Logical!;
        if (scope.HadAnnotation) local.LocalVarAnnotations[name] = scope.Annotation!;
        if (scope.HadClearedFlag) local.AnnotationClearedFlags[name] = scope.ClearedFlag!;
        if (scope.HadDeletionFlag) local.DeletionValidityFlags[name] = scope.DeletionFlag!;
        if (scope.HadArgument) local.ArgumentIndices[name] = scope.ArgumentIndex;
        if (scope.HadPrecomputed) local.PrecomputedSlotTypes[name] = scope.Precomputed!;
        if (scope.HadDelegateType) local.LocalDelegateTypes[name] = scope.DelegateType!;
        if (scope.HadDelegateReturn) local.LocalDelegateReturnTypes[name] = scope.DelegateReturn!;
        if (scope.WasReadonly) local.ReadonlyNames.Add(name);
        if (scope.WasInheritedReadonly) local.InheritedReadonlyNames.Add(name);
        if (scope.WasLocked) local.LockedNames.Add(name);
    }

    private void EmitCatchFilterCheck(LangExpression filter, Label nextCatchLabel)
    {
        var accepted = ilGenerator.DeclareLocal(typeof(bool));
        var done = ilGenerator.DefineLabel();

        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        ilGenerator.Emit(OpCodes.Stloc, accepted);

        ilGenerator.BeginExceptionBlock();
        filter.Accept(this);
        var filterType = filter.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (filterType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, filterType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(CatchFilterRuntime).GetMethod(nameof(CatchFilterRuntime.IsAccepted))!);
        ilGenerator.Emit(OpCodes.Stloc, accepted);
        ilGenerator.Emit(OpCodes.Leave, done);

        ilGenerator.BeginCatchBlock(typeof(Exception));
        var filterError = ilGenerator.DeclareLocal(typeof(Exception));
        ilGenerator.Emit(OpCodes.Stloc, filterError);
        var catchable = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, filterError);
        ilGenerator.Emit(OpCodes.Call,
            typeof(CatchFilterRuntime).GetMethod(nameof(CatchFilterRuntime.IsCatchableFailure))!);
        ilGenerator.Emit(OpCodes.Brtrue, catchable);
        EmitPopHandlerState(ilGenerator);
        ilGenerator.Emit(OpCodes.Rethrow);
        ilGenerator.MarkLabel(catchable);
        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        ilGenerator.Emit(OpCodes.Stloc, accepted);
        ilGenerator.Emit(OpCodes.Leave, done);
        ilGenerator.EndExceptionBlock();

        ilGenerator.MarkLabel(done);
        var pass = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, accepted);
        ilGenerator.Emit(OpCodes.Brtrue, pass);
        EmitPopHandlerState(ilGenerator);
        ilGenerator.Emit(OpCodes.Br, nextCatchLabel);
        ilGenerator.MarkLabel(pass);
    }
}
