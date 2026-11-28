namespace Old8Lang.Debugging;

/// <summary>
/// 调试求值过程中可预期的失败（变量不存在、成员不存在、类型不支持等）。
/// </summary>
/// <remarks>
/// 求值失败属于调试器的正常反馈，不应把调试目标带崩，因此与语言运行时异常分开：
/// 求值器捕获它并转换成 DAP 的错误响应。
/// </remarks>
public sealed class DebugEvaluationException(string message) : Exception(message);
