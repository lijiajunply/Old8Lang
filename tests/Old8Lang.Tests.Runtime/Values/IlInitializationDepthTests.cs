using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Tests.Runtime.Values;

/// <summary>初始化深度的两种来源：没有覆盖属性的类用弱表登记，声明了 init 访问器的类用自己的字段，守卫行为必须相同。</summary>
public class IlInitializationDepthTests
{
    private class DetachedInstance : IlClassInstance
    {
        public override string ClassName => "Detached";

        public override bool TryGetField(string name, out object? value)
        {
            value = null;
            return false;
        }

        public override bool TrySetField(string name, object? value) => false;

        protected override bool TryInvokeMethod(string name, IlCallArguments call, out object? result)
        {
            result = null;
            return false;
        }

        public IlClassInstance Clone() => CloneInstance();
    }

    private sealed class StoredInstance : DetachedInstance
    {
        protected override int StoredInitializationDepth { get; set; }
    }

    private static DetachedInstance Create(bool stored) => stored ? new StoredInstance() : new DetachedInstance();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Guard_NestsAndRejectsWritesAfterTheOutermostEnd(bool stored)
    {
        var instance = Create(stored);
        Assert.False(PropertyInitGuard.IsInitializing(instance));

        PropertyInitGuard.Begin(instance);
        PropertyInitGuard.Begin(instance);
        PropertyInitGuard.End(instance);
        Assert.True(PropertyInitGuard.IsInitializing(instance));
        PropertyInitGuard.EnsureInitializing(instance, "id");

        PropertyInitGuard.End(instance);
        PropertyInitGuard.End(instance);
        Assert.False(PropertyInitGuard.IsInitializing(instance));
        Assert.Throws<InvalidOperationError>(() => PropertyInitGuard.EnsureInitializing(instance, "id"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Clone_AndOtherInstances_DoNotShareInitializationState(bool stored)
    {
        var instance = Create(stored);
        PropertyInitGuard.Begin(instance);

        Assert.False(PropertyInitGuard.IsInitializing(instance.Clone()));
        Assert.False(PropertyInitGuard.IsInitializing(Create(stored)));
        Assert.True(PropertyInitGuard.IsInitializing(instance));
    }
}
