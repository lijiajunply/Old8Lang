using Old8Lang.TypeSystem;

namespace Old8Lang.Tests.Runtime.TypeSystem;

/// <summary>
/// 逻辑类型（联合、可空、void、any）与 CLR 类型下沉的单元测试。
/// </summary>
public class LogicalTypeTests
{
    [Fact]
    public void FindLogicalCommonType_IntAndString_ReturnsUnion()
    {
        var result = TypeUnifier.FindLogicalCommonType(
            [new PrimitiveTypeInfo("int"), new PrimitiveTypeInfo("string")]);

        var union = Assert.IsType<UnionTypeInfo>(result);
        Assert.Equal("int | string", union.Name);
        Assert.Equal(2, union.Members.Count);
    }

    [Fact]
    public void FindLogicalCommonType_NumericTypes_ArePromotedNotUnioned()
    {
        var result = TypeUnifier.FindLogicalCommonType(
            [new PrimitiveTypeInfo("int"), new PrimitiveTypeInfo("double")]);

        Assert.Equal("double", result.Name);
        Assert.IsNotType<UnionTypeInfo>(result);
    }

    [Fact]
    public void FindLogicalCommonType_SameType_FoldsToSingleType()
    {
        var result = TypeUnifier.FindLogicalCommonType(
            [new PrimitiveTypeInfo("int"), new PrimitiveTypeInfo("int")]);

        Assert.Equal("int", result.Name);
        Assert.IsNotType<UnionTypeInfo>(result);
    }

    [Fact]
    public void FindLogicalCommonType_VoidAndValue_BecomesAny()
    {
        var result = TypeUnifier.FindLogicalCommonType(
            [VoidTypeInfo.Instance, new PrimitiveTypeInfo("int")]);

        Assert.IsType<AnyTypeInfo>(result);
    }

    [Fact]
    public void FindLogicalCommonType_ValueAndNull_BecomesNullable()
    {
        var result = TypeUnifier.FindLogicalCommonType(
            [new PrimitiveTypeInfo("int"), NullTypeInfo.Instance]);

        var nullable = Assert.IsType<NullableTypeInfo>(result);
        Assert.Equal("int", nullable.UnderlyingType.Name);
        Assert.True(nullable.IsCompatibleWith(NullTypeInfo.Instance));
    }

    [Fact]
    public void UnionTypeInfo_Without_RemovesMember()
    {
        var union = (UnionTypeInfo)UnionTypeInfo.Create(
            [new PrimitiveTypeInfo("int"), new PrimitiveTypeInfo("string")]);

        var remaining = union.Without("int");

        Assert.Equal("string", remaining.Name);
    }

    [Fact]
    public void ClrTypeLowering_UnionAndNullable_LowerToObject()
    {
        ITypeInfo union = UnionTypeInfo.Create([new PrimitiveTypeInfo("int"), new PrimitiveTypeInfo("string")]);
        ITypeInfo nullable = new NullableTypeInfo(new PrimitiveTypeInfo("int"));

        Assert.Equal(typeof(object), ClrTypeLowering.ToClrType(union));
        Assert.Equal(typeof(object), ClrTypeLowering.ToClrType(nullable));
        Assert.Equal(typeof(void), ClrTypeLowering.ToClrType(VoidTypeInfo.Instance));
    }

    [Fact]
    public void ClrTypeLowering_ListOfInt_KeepsPhysicalContainer()
    {
        var list = new GenericTypeInfo("list", ["T"])
            .Instantiate(new Dictionary<string, ITypeInfo> { ["T"] = new PrimitiveTypeInfo("int") });

        Assert.Equal(typeof(List<object>), ClrTypeLowering.ToClrType(list));
    }
}
