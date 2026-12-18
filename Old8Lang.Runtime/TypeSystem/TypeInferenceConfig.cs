namespace Old8Lang.TypeSystem;

/// <summary>
/// 类型推断策略配置
/// </summary>
public class TypeInferenceConfig
{
    private static readonly AsyncLocal<bool?> EnableTypeInferenceState = new();
    private static readonly AsyncLocal<bool?> InferParameterTypesFromCallsState = new();
    private static readonly AsyncLocal<bool?> InferReturnTypesFromBodyState = new();
    private static readonly AsyncLocal<bool?> FallbackToDynamicState = new();
    private static readonly AsyncLocal<double?> MinimumConfidenceState = new();
    private static readonly AsyncLocal<bool?> DebugOutputState = new();

    /// <summary>
    /// 单例实例
    /// </summary>
    public static TypeInferenceConfig Instance { get; } = new();

    private bool _isScoped;
    private bool _enableTypeInference = true;
    private bool _inferParameterTypesFromCalls = true;
    private bool _inferReturnTypesFromBody = true;
    private bool _fallbackToDynamic = true;
    private double _minimumConfidence = 0.5;
    private bool _debugOutput;

    private TypeInferenceConfig() { }

    /// <summary>
    /// 创建与调用选项绑定的独立配置，避免分析过程读写全局异步上下文配置。
    /// </summary>
    public static TypeInferenceConfig CreateScoped(
        bool enableTypeInference,
        bool inferParameterTypesFromCalls = true,
        bool inferReturnTypesFromBody = true,
        bool fallbackToDynamic = true,
        double minimumConfidence = 0.5,
        bool debugOutput = false)
    {
        return new TypeInferenceConfig
        {
            _isScoped = true,
            _enableTypeInference = enableTypeInference,
            _inferParameterTypesFromCalls = inferParameterTypesFromCalls,
            _inferReturnTypesFromBody = inferReturnTypesFromBody,
            _fallbackToDynamic = fallbackToDynamic,
            _minimumConfidence = minimumConfidence,
            _debugOutput = debugOutput
        };
    }

    /// <summary>
    /// 是否启用渐进式类型推断（默认：true；按异步执行上下文隔离，避免并发测试串味）
    /// </summary>
    public bool EnableTypeInference
    {
        get => _isScoped ? _enableTypeInference : EnableTypeInferenceState.Value ?? true;
        set { if (_isScoped) _enableTypeInference = value; else EnableTypeInferenceState.Value = value; }
    }

    /// <summary>
    /// 是否允许从函数调用处推断参数类型（默认：true）
    /// </summary>
    public bool InferParameterTypesFromCalls
    {
        get => _isScoped ? _inferParameterTypesFromCalls : InferParameterTypesFromCallsState.Value ?? true;
        set { if (_isScoped) _inferParameterTypesFromCalls = value; else InferParameterTypesFromCallsState.Value = value; }
    }

    /// <summary>
    /// 是否允许从return语句推断返回类型（默认：true）
    /// </summary>
    public bool InferReturnTypesFromBody
    {
        get => _isScoped ? _inferReturnTypesFromBody : InferReturnTypesFromBodyState.Value ?? true;
        set { if (_isScoped) _inferReturnTypesFromBody = value; else InferReturnTypesFromBodyState.Value = value; }
    }

    /// <summary>
    /// 是否在无法推断时回退到动态类型（默认：true）
    /// </summary>
    public bool FallbackToDynamic
    {
        get => _isScoped ? _fallbackToDynamic : FallbackToDynamicState.Value ?? true;
        set { if (_isScoped) _fallbackToDynamic = value; else FallbackToDynamicState.Value = value; }
    }

    /// <summary>
    /// 最小置信度阈值：低于此值的推断将被拒绝（默认：0.5）
    /// </summary>
    public double MinimumConfidence
    {
        get => _isScoped ? _minimumConfidence : MinimumConfidenceState.Value ?? 0.5;
        set { if (_isScoped) _minimumConfidence = value; else MinimumConfidenceState.Value = value; }
    }

    /// <summary>
    /// 是否输出推断过程的调试信息（默认：false）
    /// </summary>
    public bool DebugOutput
    {
        get => _isScoped ? _debugOutput : DebugOutputState.Value ?? false;
        set { if (_isScoped) _debugOutput = value; else DebugOutputState.Value = value; }
    }
}
