
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 反射 API IsInstanceOf / HasMember 的三模式语义回归（Todo 1701 / 1706）。
/// 契约：IsInstanceOf 为类名精确匹配（不沿继承链判断）；HasMember 覆盖实例与静态成员。
/// </summary>
public class ReflectionSemanticsCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        MigratedConformanceBridge.VerifyAllModes(code);
    }

    [Fact]
    public void IsInstanceOf_UsesExactClassName_AcrossAllModes()
    {
        RunAllThreeModes("""
            class Animal {
                public name <- "animal"
            }

            class Dog extends Animal {
                public breed <- "dog"
            }

            d <- Dog()
            Assert.False(IsInstanceOf(d, "Animal"))
            Assert.True(IsInstanceOf(d, "Dog"))
            Assert.False(IsInstanceOf(d, "Cat"))
            """);
    }

    [Fact]
    public void HasMember_IncludesInstanceAndStaticMembers_AcrossAllModes()
    {
        RunAllThreeModes("""
            class Counter {
                static count <- 0
                public label <- "counter"

                static func increment() -> int {
                    count <- count + 1
                    return count
                }

                public func bump() -> int {
                    return count
                }
            }

            c <- Counter()
            Assert.True(HasMember(c, "label"))
            Assert.True(HasMember(c, "bump"))
            Assert.True(HasMember(c, "count"))
            Assert.True(HasMember(c, "increment"))
            Assert.False(HasMember(c, "nope"))
            """);
    }
}
