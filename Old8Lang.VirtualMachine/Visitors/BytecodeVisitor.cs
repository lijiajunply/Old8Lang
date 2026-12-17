using Old8Lang.AST.Expression;
using Old8Lang.Runtime;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// 字节码访问者 - 将AST节点转换为字节码指令
/// </summary>
public partial class BytecodeVisitor(BytecodeCompiler compiler) : IBytecodeVisitor
{
    private readonly BytecodeCompiler _compiler = compiler ?? throw new ArgumentNullException(nameof(compiler));
    private readonly List<Instruction> _instructions = [];
    private int _currentStackSize;
    private int _maxStackSize;

    // 循环标签栈 - 用于 break 和 continue
    private readonly Stack<LoopLabels> _loopLabels = new();

    // 当前正在编译的 catch 处理体层数（用于 break/continue/return 退出时的处理器栈清理）
    private int _activeCatchHandlerCount;

    /// <summary>
    /// 当前正在编译的 AST 节点位置。
    /// </summary>
    /// <remarks>
    /// 每个 <c>Visit*</c> 方法入口都会调用 <see cref="MarkPosition"/> 刷新它，
    /// <see cref="Emit(OpCode, object?)"/> 再把它写进指令的调试信息。
    /// 虚拟机运行期报错依赖这些字段给出源码位置（此前从未写入，位置恒为 <c>0:0</c>）。
    /// </remarks>
    private SourcePosition _currentPosition;

    /// <summary>
    /// 循环标签 - 存储 break 和 continue 的跳转位置
    /// </summary>
    private class LoopLabels
    {
        public List<int> BreakJumps { get; } = [];
        public List<int> ContinueJumps { get; } = [];
        public int ContinueTarget { get; set; }
        public int CatchDepth { get; init; }
    }

    /// <summary>
    /// 退出当前处理体时移除对应数量的活动处理器记录。
    /// </summary>
    private void EmitPopCatchHandlers(int count)
    {
        for (var i = 0; i < count; i++)
        {
            Emit(OpCode.CallNative, new object[] { 0, "__error_pop" });
            Emit(OpCode.Pop);
        }
    }

    /// <summary>
    /// 获取生成的指令列表
    /// </summary>
    public List<Instruction> GetInstructions() => _instructions;

    /// <summary>
    /// 获取最大栈深度
    /// </summary>
    public int MaxStackSize => _maxStackSize;

    /// <summary>
    /// 记录当前编译到的源码位置（在 <c>Visit*</c> 入口调用）
    /// </summary>
    protected void MarkPosition(IOldLangTree node)
    {
        if (node is null) return;

        var position = node.Position;
        // 未知位置（解析器未填）不覆盖已知位置，避免把外层语句的位置冲掉
        if (position.Line > 0 || position.Column > 0)
        {
            _currentPosition = position;
        }
    }

    /// <summary>
    /// 添加指令（带当前源码位置）
    /// </summary>
    protected void Emit(OpCode opCode, object? operand = null)
    {
        // 解析器构造的 SourcePosition 不一定带文件名（导入模块的路径在 ModuleLoader 里），
        // 因此这里回退到编译器记录的当前源文件，保证每条指令都能归属到真实文件。
        var sourceFile = string.IsNullOrWhiteSpace(_currentPosition.FileName)
            ? _compiler.SourceFilePath
            : _currentPosition.FileName;

        _instructions.Add(new Instruction(opCode, operand)
            .WithDebugInfo(sourceFile, _currentPosition.Line, _currentPosition.Column));
        UpdateStackSize(opCode);
    }

    /// <summary>
    /// 添加指令(带调试信息)
    /// </summary>
    protected void Emit(OpCode opCode, object? operand, string? sourceFile, int? lineNumber)
    {
        var instruction = new Instruction(opCode, operand).WithDebugInfo(sourceFile, lineNumber);
        _instructions.Add(instruction);
        UpdateStackSize(opCode);
    }

    /// <summary>
    /// 更新栈大小
    /// </summary>
    private void UpdateStackSize(OpCode opCode)
    {
        // 简化的栈大小计算
        switch (opCode)
        {
            case OpCode.LoadConst:
            case OpCode.LoadLocal:
            case OpCode.LoadGlobal:
            case OpCode.LoadNull:
            case OpCode.LoadTrue:
            case OpCode.LoadFalse:
            case OpCode.Dup:
            case OpCode.LoadSuper:  // 加载 super 引用（压入 this）
            case OpCode.LoadThis:   // 加载 this 引用
            case OpCode.LoadAnnotationCleared: // 压入「注解已被 del 清除」布尔值
            case OpCode.DslExecute:           // 执行原文 DSL 块并压入结果
                _currentStackSize++;
                break;

            case OpCode.Pop:
            case OpCode.StoreLocal:
            case OpCode.StoreGlobal:
                _currentStackSize--;
                break;

            case OpCode.Swap:
                // 交换栈顶两个元素，栈大小不变
                break;

            case OpCode.Add:
            case OpCode.Sub:
            case OpCode.Mul:
            case OpCode.Div:
            case OpCode.Mod:
            case OpCode.Equal:
            case OpCode.NotEqual:
            case OpCode.Greater:
            case OpCode.Less:
            case OpCode.GreaterEqual:
            case OpCode.LessEqual:
            case OpCode.And:
            case OpCode.Or:
                _currentStackSize--; // 弹出2个,压入1个
                break;

            case OpCode.Neg:
            case OpCode.Not:
            case OpCode.IsNull:
                // 弹出1个,压入1个,无变化
                break;

            case OpCode.Return:
                _currentStackSize = 0;
                break;
        }

        if (_currentStackSize > _maxStackSize)
            _maxStackSize = _currentStackSize;
    }

    /// <summary>
    /// 获取当前指令位置
    /// </summary>
    protected int GetCurrentPosition() => _instructions.Count;

    /// <summary>
    /// 从主构造函数参数字段获取值的辅助方法
    /// C#主构造函数参数被编译为P格式的字段
    /// </summary>
    protected T? GetPrimaryConstructorParameter<T>(object node, string paramName) where T : class
    {
        var fieldName = $"<{paramName}>P";
        var field = node.GetType().GetField(fieldName, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        return field?.GetValue(node) as T;
    }

    /// <summary>
    /// 在指定位置插入跳转指令（保留原有调试信息）
    /// </summary>
    protected void PatchJump(int instructionIndex, int targetPosition)
    {
        var instruction = _instructions[instructionIndex];
        instruction.Operand = targetPosition;
    }

    /// <summary>
    /// 取出形参的默认值常量；形参上的函数类型注解（如 <c>f:(int) -> int</c>）不算默认值。
    /// </summary>
    /// <remarks>
    /// 解析器对「冒号后不是标识符」的形参走默认值分支，函数类型注解因此落成 lambda 形态的
    /// <see cref="LangId.DefaultValue"/>。它在语义上只是类型装饰（调用时从不求值），
    /// 交给 <see cref="EvaluateConstantExpression"/> 会被当成非常量默认值拒绝编译。
    /// </remarks>
    private object? EvaluateParameterDefaultValue(LangExpression? expression)
    {
        if (expression is null || _compiler.IsFunctionTypeAnnotation(expression))
            return null;

        return EvaluateConstantExpression(expression);
    }

    /// <summary>
    /// 计算常量表达式的值（用于默认参数）
    /// </summary>
    private object? EvaluateConstantExpression(LangExpression expr)
    {
        return expr switch
        {
            ScalarLiteralExpression literal => EvaluateConstantExpression(ScalarLiteralRuntimeValueFactory.Create(literal)),
            IntLangValue intVal => intVal.Value,
            DoubleLangValue doubleVal => doubleVal.Value,
            StringLangValue stringVal => stringVal.Value,
            BoolLangValue boolVal => boolVal.Value,
            CharLangValue charVal => charVal.Value,
            NullLangValue => null,
            _ => throw new NotSupportedException($"虚拟机模式不支持非常量默认参数表达式: {expr.GetType().Name}")
        };
    }
}
