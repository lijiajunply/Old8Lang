using Old8Lang.Bytecode.Debugger;

namespace Old8Lang.Tests.Backends.VirtualMachine.Debugger;

public class PathMapperTests
{
    [Fact]
    public void EmptyMapper_ReturnsInputUnchanged()
    {
        Assert.Equal("/a/b/c.old8", PathMapper.Empty.MapClientToServer("/a/b/c.old8"));
        Assert.Equal("/a/b/c.old8", PathMapper.Empty.MapServerToClient("/a/b/c.old8"));
        Assert.Equal(true, PathMapper.Empty.IsEmpty);
    }

    [Fact]
    public void MapsBothDirections_AndPicksLongestPrefix()
    {
        var mapper = new PathMapper(
        [
            ("/client", "/server"),
            ("/client/special", "/server/special")
        ]);

        Assert.Equal("/server/special/prog.old8", mapper.MapClientToServer("/client/special/prog.old8"));
        Assert.Equal("/server/prog.old8", mapper.MapClientToServer("/client/prog.old8"));
        Assert.Equal("/client/x/y.old8", mapper.MapServerToClient("/server/x/y.old8"));
        Assert.Equal("/client/special/prog.old8", mapper.MapServerToClient("/server/special/prog.old8"));
    }

    [Fact]
    public void DoesNotMatchSiblingWithSharedPrefix()
    {
        var mapper = new PathMapper([("/client", "/server")]);
        Assert.Equal("/client2/a.old8", mapper.MapClientToServer("/client2/a.old8"));
    }

    [Fact]
    public void IgnoresEmptyMappings()
    {
        var mapper = new PathMapper([("", "/server"), ("/client", "")]);
        Assert.Equal(true, mapper.IsEmpty);
    }
}
