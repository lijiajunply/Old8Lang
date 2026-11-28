namespace Old8Lang.Bytecode.Debugger;

/// <summary>
/// 断点信息
/// </summary>
public class Breakpoint
{
    /// <summary>断点ID</summary>
    public int Id { get; set; }

    /// <summary>源文件路径</summary>
    public string? FilePath { get; set; }

    /// <summary>行号</summary>
    public int Line { get; set; }

    /// <summary>指令偏移</summary>
    public int InstructionOffset { get; set; }

    /// <summary>限定函数名（null 表示任意函数，按指令偏移命中）</summary>
    public string? FunctionName { get; set; }

    /// <summary>条件表达式（非空时仅条件求值为真才暂停）</summary>
    public string? Condition { get; set; }

    /// <summary>命中次数条件（如 "5"、">=3"、"==2"、"!3"、"%2"；为空表示每次都命中）</summary>
    public string? HitCondition { get; set; }

    /// <summary>日志消息（非空时命中不暂停，只输出消息；支持 {表达式} 占位）</summary>
    public string? LogMessage { get; set; }

    /// <summary>是否启用</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>命中次数</summary>
    public int HitCount { get; set; }
}

/// <summary>
/// 调试器状态
/// </summary>
public enum DebuggerState
{
    /// <summary>未启动</summary>
    NotStarted,

    /// <summary>运行中</summary>
    Running,

    /// <summary>已暂停</summary>
    Paused,

    /// <summary>单步执行中</summary>
    Stepping,

    /// <summary>已完成</summary>
    Finished
}
