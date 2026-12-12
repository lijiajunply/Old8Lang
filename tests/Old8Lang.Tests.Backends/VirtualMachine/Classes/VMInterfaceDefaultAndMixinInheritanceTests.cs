using Old8Lang.Bytecode;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.VirtualMachine.Classes;

/// <summary>
/// 虚拟机模式：接口默认方法回退与 Mixin（含父 Mixin）成员合并的回归测试。
/// </summary>
/// <remarks>
/// 两个缺陷都表现为「解释器/IL 能跑、VM 报错」：
/// 1. `class C implements I {}` 未显式实现 `I` 的默认方法时，VM 报 METHOD_NOT_FOUND_ERROR；
/// 2. `mixin B extends A` 的父 Mixin 字段与方法没有进入类实例，VM 报 FIELD_NOT_DECLARED/METHOD_NOT_FOUND。
/// </remarks>
[Collection("Sequential")]
public class VMInterfaceDefaultAndMixinInheritanceTests
{
    private static VM ExecuteVMCode(string code)
    {
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();
        return vm;
    }

    [Fact]
    public void InterfaceDefaultMethod_NotImplementedByClass_FallsBackToDefault()
    {
        var vm = ExecuteVMCode("""
            interface IResettable {
                func describe() -> string {
                    return "default"
                }
            }

            class Plain implements IResettable {
            }

            result <- Plain().describe()
            """);

        Assert.Equal("default", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void InterfaceDefaultMethod_ExplicitImplementation_Wins()
    {
        var vm = ExecuteVMCode("""
            interface IResettable {
                func describe() -> string {
                    return "default"
                }
            }

            class Widget implements IResettable {
                name <- "w"

                func describe() -> string {
                    return "Widget:" + name
                }
            }

            result <- Widget().describe()
            """);

        Assert.Equal("Widget:w", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void InterfaceDefaultMethod_FromParentInterface_IsInherited()
    {
        var vm = ExecuteVMCode("""
            interface IBase {
                func describe() -> string {
                    return "base-default"
                }
            }

            interface IDerived extends IBase {
                func tag() -> string {
                    return "derived-default"
                }
            }

            class Plain implements IDerived {
            }

            plain <- Plain()
            result <- plain.describe() + "," + plain.tag()
            """);

        Assert.Equal("base-default,derived-default", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void InterfaceDefaultMethod_ReadsImplementingClassField()
    {
        var vm = ExecuteVMCode("""
            interface INamed {
                func label() -> string {
                    return "name=" + name
                }
            }

            class User implements INamed {
                name <- "ada"
            }

            result <- User().label()
            """);

        Assert.Equal("name=ada", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void InterfaceDefaultMethod_InheritedBySubclass_IsAvailable()
    {
        var vm = ExecuteVMCode("""
            interface IResettable {
                func describe() -> string {
                    return "default"
                }
            }

            class Base implements IResettable {
            }

            class Derived extends Base {
            }

            result <- Derived().describe()
            """);

        Assert.Equal("default", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void SingleMixin_FieldAndMethod_AreAvailable()
    {
        var vm = ExecuteVMCode("""
            mixin Tagged {
                tag <- "base"

                func describe() -> string {
                    return "tag:" + tag
                }
            }

            class Item with Tagged {
                id <- 7
            }

            item <- Item()
            result <- item.describe() + "|" + item.tag + "|" + item.id.ToStr()
            """);

        Assert.Equal("tag:base|base|7", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void ParentMixin_FieldAndMethod_AreMergedIntoClass()
    {
        var vm = ExecuteVMCode("""
            mixin Tagged {
                tag <- "base"

                func describe() -> string {
                    return "tag:" + tag
                }
            }

            mixin Counted extends Tagged {
                count <- 0

                func countDescribe() -> string {
                    return "count:" + count.ToStr()
                }
            }

            class Item with Counted {
                id <- 7
            }

            item <- Item()
            result <- item.describe() + "|" + item.countDescribe() + "|" + item.tag + "/" + item.count.ToStr()
            """);

        Assert.Equal("tag:base|count:0|base/0", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void ParentMixin_FieldReadableFromChildMixinMethod()
    {
        var vm = ExecuteVMCode("""
            mixin Tagged {
                tag <- "base"
            }

            mixin Labeled extends Tagged {
                func label() -> string {
                    return "label:" + tag
                }
            }

            class Item with Labeled {
            }

            result <- Item().label()
            """);

        Assert.Equal("label:base", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void ClassOwnMember_TakesPriorityOverMixinAndInterfaceDefault()
    {
        var vm = ExecuteVMCode("""
            interface IResettable {
                func describe() -> string {
                    return "interface"
                }
            }

            mixin Tagged {
                func describe() -> string {
                    return "mixin"
                }
            }

            class Item implements IResettable with Tagged {
                func describe() -> string {
                    return "class"
                }
            }

            result <- Item().describe()
            """);

        Assert.Equal("class", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void InterfaceDefaultMethod_SurvivesBytecodeRoundTrip()
    {
        var original = CompileHelper.CompileToBytecode("""
            interface IResettable {
                func describe() -> string {
                    return "default"
                }
            }

            class Plain implements IResettable {
            }

            result <- Plain().describe()
            PrintLine(result)
            """);
        var path = Path.Combine(Path.GetTempPath(), $"old8lang-iface-default-{Guid.NewGuid():N}.o8c");

        try
        {
            original.SaveToFile(path);
            var loaded = BytecodeFile.LoadFromFile(path);

            var originalOut = Console.Out;
            using var stringWriter = new StringWriter();
            Console.SetOut(stringWriter);
            try
            {
                new VM(loaded).Execute();
            }
            finally
            {
                Console.SetOut(originalOut);
            }

            Assert.Equal("default", stringWriter.ToString().Trim());
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
