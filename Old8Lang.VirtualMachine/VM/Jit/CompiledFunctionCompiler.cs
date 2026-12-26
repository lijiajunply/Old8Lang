using System.Diagnostics;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;
public partial class VirtualMachine
{
    private static readonly object CompiledFunctionCompileLock = new();

    /// <summary>
    /// 获取（必要时编译）可安全运行于专用委托的函数体。
    /// 编译产物只依赖函数字节码版本和运行期传入的帧数据，可跨虚拟机实例复用。
    /// </summary>
    private bool TryGetCompiledFunction(
        FunctionMetadata function,
        Instruction[] instructionArray,
        out CompiledFunction? compiled)
    {
        if (function.VmCompiledCache is CompiledFunctionCacheEntry cached)
        {
            if (ReferenceEquals(cached.SourceList, function.Instructions) &&
                cached.InstructionCount == function.Instructions.Count &&
                ReferenceEquals(cached.InstructionArray, instructionArray))
            {
                compiled = cached.Compiled;
                return compiled is not null;
            }
        }

        lock (CompiledFunctionCompileLock)
        {
            if (function.VmCompiledCache is CompiledFunctionCacheEntry recheckedEntry &&
                ReferenceEquals(recheckedEntry.SourceList, function.Instructions) &&
                recheckedEntry.InstructionCount == function.Instructions.Count &&
                ReferenceEquals(recheckedEntry.InstructionArray, instructionArray))
            {
                compiled = recheckedEntry.Compiled;
                return compiled is not null;
            }

            if (!CanCompileFunction(function))
            {
                function.VmCompiledCache = new CompiledFunctionCacheEntry(
                    function.Instructions,
                    function.Instructions.Count,
                    instructionArray,
                    null);
                compiled = null;
                return false;
            }

            var compiler = new CompiledFunctionCompiler(this, function);
            CompiledFunction? result;
            _compileAttempts++;
            var started = Stopwatch.GetTimestamp();
            try
            {
                result = compiler.CompileRoot(instructionArray);
                compiler.Commit();
            }
            catch (UnsupportedCompiledFunctionException)
            {
                result = null;
            }
            finally
            {
                _compileTicks += Stopwatch.GetTimestamp() - started;
            }

            if (result is null)
            {
                function.VmCompiledCache = new CompiledFunctionCacheEntry(
                    function.Instructions,
                    function.Instructions.Count,
                    instructionArray,
                    null);
                compiled = null;
                return false;
            }

            function.VmCompiledCache = new CompiledFunctionCacheEntry(
                function.Instructions,
                function.Instructions.Count,
                instructionArray,
                result);
            _compileSuccesses++;
            compiled = result;
            return true;
        }
    }

    private bool CanCompileFunction(FunctionMetadata function)
    {
        if (function.IsAsync || function.IsGenerator || function.IsDecorated ||
            function.NeedsClosureEnvironment || function.Contract is not null ||
            function.OwnerContract is not null)
        {
            return false;
        }

        if (function.ParamsParameterIndex >= 0 ||
            function.GenericTypeMapping is { Count: > 0 } ||
            function.ExceptionTable.Count > 0)
        {
            return false;
        }

        foreach (var defaultValue in function.DefaultValues)
        {
            if (defaultValue is not null)
            {
                return false;
            }
        }

        if (function.LocalCount < 0 || function.LocalCount > 128 ||
            function.Instructions.Count == 0 || function.Instructions.Count > 2048)
        {
            return false;
        }

        if (!IsFunctionInMainBytecodeFile(function))
        {
            return false;
        }

        var instructions = function.GetInstructionArray();
        ClassMetadata? ownerClass = null;
        for (int i = 0; i < instructions.Length; i++)
        {
            var ins = instructions[i];
            if (ins.OpCode == OpCode.CallMethod)
            {
                ownerClass ??= FindFunctionOwnerClass(function);
                if (ownerClass is not null && ins.Operand is object[] callOperands &&
                    callOperands.Length >= 2 && callOperands[1] is string calledMethod &&
                    IsOwnerNonPublicMethodInHierarchy(ownerClass, calledMethod))
                {
                    return false;
                }

                continue;
            }

            if (ins.OpCode is not (OpCode.GetField or OpCode.SetField))
            {
                continue;
            }

            if (ins.Operand is not string fieldName || fieldName.Length == 0)
            {
                return false;
            }

            // 构造结束标记（）等控制操作数不是真实字段访问，仍由 HValidateRequired 处理。
            if (fieldName[0] is '\u0001' or '\u0002' or '\u0003')
            {
                if (fieldName[0] != '\u0002')
                {
                    return false;
                }

                continue;
            }

            if (fieldName.StartsWith(AST.PropertyRuntime.FieldPrefix, StringComparison.Ordinal) ||
                fieldName.StartsWith(AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            ownerClass ??= FindFunctionOwnerClass(function);
            if (ownerClass is not null && IsOwnerNonPublicFieldOrAccessor(ownerClass, fieldName))
            {
                return false;
            }
        }

        return true;
    }

    private ClassMetadata? FindFunctionOwnerClass(FunctionMetadata function)
    {
        foreach (var cls in _bytecodeFile.Classes)
        {
            foreach (var method in cls.Methods)
            {
                if (ReferenceEquals(method.Function, function))
                {
                    return cls;
                }
            }

            foreach (var method in cls.StaticMethods)
            {
                if (ReferenceEquals(method.Function, function))
                {
                    return cls;
                }
            }
        }

        ClassMetadata? best = null;
        foreach (var cls in _bytecodeFile.Classes)
        {
            if (function.Name.StartsWith(cls.Name + ".", StringComparison.Ordinal) &&
                (best is null || cls.Name.Length > best.Name.Length))
            {
                best = cls;
            }
        }

        return best;
    }

    private bool IsOwnerNonPublicMethodInHierarchy(ClassMetadata ownerClass, string methodName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var current = ownerClass;
        while (current is not null && visited.Add(current.Name))
        {
            foreach (var method in current.Methods)
            {
                if (method.Name == methodName && method.AccessModifier != AccessModifier.Public)
                {
                    return true;
                }
            }

            foreach (var method in current.StaticMethods)
            {
                if (method.Name == methodName && method.AccessModifier != AccessModifier.Public)
                {
                    return true;
                }
            }

            if (string.IsNullOrEmpty(current.BaseClassName))
            {
                break;
            }

            current = FindClassMetadata(current.BaseClassName);
        }

        return false;
    }

    private bool IsOwnerNonPublicFieldOrAccessor(ClassMetadata ownerClass, string fieldName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var current = ownerClass;
        while (current is not null && visited.Add(current.Name))
        {
            foreach (var field in current.Fields)
            {
                if (field.Name == fieldName)
                {
                    return field.AccessModifier != AccessModifier.Public;
                }
            }

            foreach (var field in current.StaticFields)
            {
                if (field.Name == fieldName)
                {
                    return field.AccessModifier != AccessModifier.Public;
                }
            }

            foreach (var method in current.Methods)
            {
                if ((method.Name == AST.PropertyRuntime.GetterName(fieldName) ||
                     method.Name == AST.PropertyRuntime.SetterName(fieldName) ||
                     method.Name == AST.PropertyRuntime.InitSetterName(fieldName)) &&
                    method.AccessModifier != AccessModifier.Public)
                {
                    return true;
                }
            }

            if (string.IsNullOrEmpty(current.BaseClassName))
            {
                break;
            }

            current = FindClassMetadata(current.BaseClassName);
        }

        return false;
    }

    private bool IsFunctionInMainBytecodeFile(FunctionMetadata function)
    {
        foreach (var candidate in _bytecodeFile.Functions)
        {
            if (ReferenceEquals(candidate, function))
            {
                return true;
            }
        }

        foreach (var cls in _bytecodeFile.Classes)
        {
            foreach (var method in cls.Methods)
            {
                if (ReferenceEquals(method.Function, function)) return true;
            }

            foreach (var method in cls.StaticMethods)
            {
                if (ReferenceEquals(method.Function, function)) return true;
            }
        }

        foreach (var extension in _bytecodeFile.Extensions)
        {
            foreach (var method in extension.Methods)
            {
                if (ReferenceEquals(method, function)) return true;
            }
        }

        return false;
    }

    private sealed class UnsupportedCompiledFunctionException : Exception
    {
    }
}

