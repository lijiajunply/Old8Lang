using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Runtime.Dsl;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 执行模块操作指令
    /// </summary>
    private void ExecuteModuleOperation(Instruction instruction)
    {
        switch (instruction.OpCode)
        {
            case OpCode.LoadModule:
            {
                // 加载模块
                string moduleName = (string)instruction.Operand!;
                LoadModule(moduleName);
            }
                break;

            case OpCode.ImportSymbol:
            {
                // 导入符号: import { symbol } from "module"
                var operands = (object[])instruction.Operand!;
                string moduleName = (string)operands[0];
                string symbolName = (string)operands[1];
                var runtimeModuleName = ResolveModuleRuntimeName(moduleName);

                if (!_moduleRegistry.TryGetModuleSymbol(runtimeModuleName, symbolName, out var symbol))
                {
                    throw new ImportError(GetPosition(instruction), moduleName,
                        $"模块 '{moduleName}' 中未找到符号 '{symbolName}'");
                }

                // 将符号添加到当前全局变量（导出值为 null 的变量同样算导入成功）
                SetGlobalValue(symbolName, symbol);
                RecordImportedGlobalAlias(symbolName, runtimeModuleName, symbolName);
            }
                break;

            case OpCode.ImportSymbolAs:
            {
                // 导入符号并重命名: import { symbol as alias } from "module"
                var operands = (object[])instruction.Operand!;
                string moduleName = (string)operands[0];
                string symbolName = (string)operands[1];
                string alias = (string)operands[2];
                var runtimeModuleName = ResolveModuleRuntimeName(moduleName);

                if (!_moduleRegistry.TryGetModuleSymbol(runtimeModuleName, symbolName, out var symbol))
                {
                    throw new ImportError(GetPosition(instruction), moduleName,
                        $"模块 '{moduleName}' 中未找到符号 '{symbolName}'");
                }

                // 使用别名添加到全局变量
                SetGlobalValue(alias, symbol);
                RecordImportedGlobalAlias(alias, runtimeModuleName, symbolName);
            }
                break;

            case OpCode.ImportAll:
            {
                // 导入所有符号: import * from "module"
                string moduleName = (string)instruction.Operand!;
                var runtimeModuleName = ResolveModuleRuntimeName(moduleName);

                var module = _moduleRegistry.GetModule(runtimeModuleName);
                if (module == null)
                {
                    throw new ImportError(GetPosition(instruction), moduleName, $"模块 '{moduleName}' 未加载");
                }

                // 导入所有导出的符号（含模块顶层变量，与解释器/IL 的提升口径一致）
                foreach (var symbolName in module.GetExportedSymbolNames())
                {
                    var symbol = module.GetSymbol(symbolName);
                    SetGlobalValue(symbolName, symbol);
                    RecordImportedGlobalAlias(symbolName, runtimeModuleName, symbolName);
                }
            }
                break;

            case OpCode.GetModuleSymbol:
            {
                // 获取模块符号: moduleName.symbolName
                var operands = (object[])instruction.Operand!;
                string moduleName = (string)operands[0];
                string symbolName = (string)operands[1];
                var runtimeModuleName = ResolveModuleRuntimeName(moduleName);

                if (!_moduleRegistry.TryGetModuleSymbol(runtimeModuleName, symbolName, out var symbol))
                {
                    throw new ImportError(GetPosition(instruction), moduleName,
                        $"模块 '{moduleName}' 中未找到符号 '{symbolName}'");
                }

                Stack.PushObject(symbol);
            }
                break;

            case OpCode.DslExecute:
            {
                var operands = (object[])instruction.Operand!;
                var dslId = (string)operands[0];
                var body = (string)operands[1];
                var sourceFile = (string)operands[2];
                var bodyLine = (int)operands[3];
                var bodyColumn = (int)operands[4];

                var position = new SourcePosition(
                    bodyLine,
                    bodyColumn,
                    sourceFile.Length > 0 ? sourceFile : null,
                    dslId);
                var value = DslRuntime.Execute(
                    _dslPlugins,
                    new DslPluginRequest(
                        dslId,
                        body,
                        sourceFile,
                        position,
                        DslRuntimeBridge.ResolveSourceDirectory(sourceFile)));
                Stack.PushObject(value);
            }
                break;

            case OpCode.DebugPrint:
            {
                int messageIndex = instruction.IntOperand;
                var message = _bytecodeFile.ConstantPool.GetConstant(messageIndex);
                var stackContents = string.Join(", ",
                    Stack.ToObjectArrayTopToBottom().Select(x => x is null ? "null" : DescribeValueType(x)));
                Console.WriteLine($"{message} - 栈深度:{Stack.Count}, 内容:[{stackContents}]");
            }
                break;

        }
    }

    /// <summary>
    /// 记录本文件顶层从其它模块导入的变量，模块加载时据此绑定提供方的共享单元（Todo 2456）。
    /// </summary>
    /// <remarks>
    /// 只对模块顶层变量生效：函数/类在导入时是值拷贝（函数还是带模块环境的闭包），
    /// 若把它们的名字也绑成提供方存储单元，调用方会拿到裸函数元数据而丢掉模块环境。
    /// </remarks>
    private void RecordImportedGlobalAlias(string localName, string moduleName, string symbolName)
    {
        var runtimeModuleName = ResolveModuleRuntimeName(moduleName);
        var module = _moduleRegistry.GetModule(runtimeModuleName);
        if (module == null || !module.IsVariableExport(symbolName))
        {
            return;
        }

        _importedGlobalAliases[localName] = (runtimeModuleName, symbolName);
    }

    /// <summary>
    /// 本文件重新给某个名字赋值后，原来的导入别名不再成立（局部赋值遮蔽导入）。
    /// </summary>
    private void ClearImportedGlobalAlias(string name)
    {
        if (_importedGlobalAliases.Count != 0)
        {
            _importedGlobalAliases.Remove(name);
        }
    }
}
