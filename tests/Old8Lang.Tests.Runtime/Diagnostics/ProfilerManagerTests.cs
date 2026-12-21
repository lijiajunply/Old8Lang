using Old8Lang.Profiler;

namespace Old8Lang.Tests.Runtime.Diagnostics;

/// <summary>
/// ProfilerManager 测试
/// </summary>
[Trait("Category", "Performance")]
public class ProfilerManagerTests
{
    private readonly ProfilerManager _profiler = new();

    [Fact]
    public void StartProfiling_ShouldCreateSession()
    {
        // Act
        var sessionId = _profiler.StartProfiling("test-session", "test.old8", "解释模式");

        // Assert
        Assert.NotEqual(Guid.Empty, sessionId);
        Assert.Equal(true, _profiler.IsProfiling);
        Assert.NotNull(_profiler.CurrentSession); Assert.NotSame(null, _profiler.CurrentSession);
        Assert.Equal("test-session", _profiler.CurrentSession.Name);
        Assert.Equal("test.old8", _profiler.CurrentSession.SourceFilePath);
        Assert.Equal("解释模式", _profiler.CurrentSession.ExecutionMode);
    }

    [Fact]
    public void StartProfiling_WhenAlreadyProfiling_ShouldThrowException()
    {
        // Arrange
        _profiler.StartProfiling("test", "test.old8");

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => _profiler.StartProfiling("test2", "test2.old8"));
    }

    [Fact]
    public void StopProfiling_ShouldReturnSummary()
    {
        // Arrange
        _profiler.StartProfiling("test-session", "test.old8", "解释模式");
        _profiler.RecordCustomData("test", 100.0);
        
        // Act
        var summary = _profiler.StopProfiling();

        // Assert
        Assert.NotNull(summary); Assert.NotSame(null, summary);
        Assert.Equal("test-session", summary.Session.Name);
        Assert.Equal(true, summary.OverallScore > 0);
        Assert.Equal(false, _profiler.IsProfiling);
        Assert.Null(_profiler.CurrentSession);
    }

    [Fact]
    public void StopProfiling_WhenNotProfiling_ShouldThrowException()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => _profiler.StopProfiling());
    }

    [Fact]
    public void RecordFunctionStartAndEnd_ShouldTrackExecution()
    {
        // Arrange
        _profiler.StartProfiling("test", "test.old8", "解释模式");
        
        // Act
        _profiler.RecordFunctionStart("testFunction", "test.old8", 10);
        _profiler.RecordFunctionEnd("testFunction", "test.old8", 10);
        
        var summary = _profiler.StopProfiling();

        // Assert
        Assert.Equal(true, summary.Session.FunctionStats.ContainsKey("testFunction"));
        var stats = summary.Session.FunctionStats["testFunction"];
        Assert.Equal(1, stats.CallCount);
        Assert.Equal(true, stats.TotalExecutionTimeMs > 0);
    }

    [Fact]
    public void GetSessionStatus_ShouldReturnCorrectInfo()
    {
        // Arrange
        _profiler.StartProfiling("test", "test.old8", "解释模式");
        
        // Act
        var status = _profiler.GetSessionStatus();

        // Assert
        Assert.Equal(true, (bool)status["isProfiling"]);
        Assert.Equal(true, (bool)status["hasSession"]);
        Assert.NotNull(status["sessionId"]); Assert.NotSame(null, status["sessionId"]);
        Assert.NotNull(status["sessionName"]); Assert.NotSame(null, status["sessionName"]);
        Assert.NotNull(status["durationMs"]); Assert.NotSame(null, status["durationMs"]);
    }

    [Fact]
    public void GetSessionStatus_WhenNotProfiling_ShouldReturnCorrectInfo()
    {
        // Act
        var status = _profiler.GetSessionStatus();

        // Assert
        Assert.Equal(false, (bool)status["isProfiling"]);
        Assert.Equal(false, (bool)status["hasSession"]);
    }

    [Fact]
    public void ClearSession_ShouldResetState()
    {
        // Arrange
        _profiler.StartProfiling("test", "test.old8", "解释模式");
        Assert.Equal(true, _profiler.IsProfiling);
        
        // Act
        _profiler.ClearSession();

        // Assert
        Assert.Equal(false, _profiler.IsProfiling);
        Assert.Null(_profiler.CurrentSession);
    }
}