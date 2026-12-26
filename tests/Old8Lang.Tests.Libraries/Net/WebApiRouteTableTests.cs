using Old8Lang.NetLib;

namespace Old8Lang.Tests.Libraries.Net;

/// <summary>
/// 路由表与查询字符串：优先级、编码、冲突和非法写法（不访问网络）
/// </summary>
public class WebApiRouteTableTests
{
    [Theory]
    [InlineData("/users/me", "fixed")]
    [InlineData("/users/42", "parameter:id=42")]
    [InlineData("/users/42/posts", "posts:id=42")]
    [InlineData("/users/me/posts", "posts:id=me")]
    [InlineData("/users/me/7", "both:a=users,b=me,c=7")]
    public void Match_PrefersFixedSegments_RegardlessOfRegistrationOrder(string path, string expected)
    {
        (string Path, string Name)[] routes =
        [
            ("/users/{id}", "parameter"),
            ("/users/me", "fixed"),
            ("/users/{id}/posts", "posts"),
            ("/{a}/{b}/{c}", "both")
        ];

        foreach (var ordered in new[] { routes, [.. routes.Reverse()] })
        {
            var table = new WebApiRouteTable();
            foreach (var route in ordered)
            {
                Add(table, "GET", route.Path, route.Name);
            }

            Assert.Equal(expected, Describe(table.Match("GET", path)));
        }
    }

    [Theory]
    [InlineData("/a b", "/a%20b", "hit")]
    [InlineData("/a%20b", "/a%20b", "hit")]
    [InlineData("/中文", "/%E4%B8%AD%E6%96%87", "hit")]
    [InlineData("/x/{v}", "/x/a%2Fb", "hit:v=a/b")]
    [InlineData("/x/{v}", "/x/%E4%B8%AD%20c", "hit:v=中 c")]
    [InlineData("/x/{v}", "/x/a/b", "404")]
    [InlineData("/x/{v}", "/x/", "404")]
    [InlineData("/x/{v}", "/x", "404")]
    [InlineData("/x/{v}/", "/x/1", "404")]
    [InlineData("/x/{v}/", "/x/1/", "hit:v=1")]
    [InlineData("/Case", "/case", "404")]
    [InlineData("/", "/", "hit")]
    [InlineData("relative", "/relative", "hit")]
    [InlineData("/%7Bid%7D", "/%7Bid%7D", "hit")]
    [InlineData("/%7Bid%7D", "/other", "404")]
    public void Match_DecodesEachSegment(string route, string path, string expected)
    {
        var table = new WebApiRouteTable();
        Add(table, "GET", route, "hit");

        Assert.Equal(expected, Describe(table.Match("GET", path)));
    }

    [Fact]
    public void Match_UsesAnyMatchingPathForMethod_AndListsAllAllowedMethods()
    {
        var table = new WebApiRouteTable();
        Add(table, "GET", "/users/me", "me");
        Add(table, "DELETE", "/users/{id}", "delete");
        Add(table, "PUT", "/users/{userId}", "put");

        Assert.Equal("delete:id=me", Describe(table.Match("DELETE", "/users/me")));
        Assert.Equal("put:userId=9", Describe(table.Match("PUT", "/users/9")));
        Assert.Equal("405:DELETE,GET,PUT", Describe(table.Match("POST", "/users/me")));
        Assert.Equal("405:DELETE,PUT", Describe(table.Match("POST", "/users/9")));
        Assert.Equal("404", Describe(table.Match("GET", "/none")));
    }

    [Theory]
    [InlineData("/users/{id}", "/users/{name}")]
    [InlineData("/a b", "/a%20b")]
    [InlineData("/same", "same")]
    public void Add_SamePath_IsRejected(string first, string second)
    {
        var table = new WebApiRouteTable();
        Add(table, "GET", first, "first");

        var error = Assert.Throws<InvalidOperationException>(() => Add(table, "get", second, "second"));
        Assert.Contains("已注册", error.Message);
        Assert.StartsWith("first", Describe(table.Match("GET", first.Replace("{id}", "1").Replace(" ", "%20"))));
    }

    [Theory]
    [InlineData("GET", "/user-{id}")]
    [InlineData("GET", "/a/{}")]
    [InlineData("GET", "/a/{id")]
    [InlineData("GET", "/a/id}")]
    [InlineData("GET", "/a/{1a}")]
    [InlineData("GET", "/a/{a-b}")]
    [InlineData("GET", "/a/{{a}}")]
    [InlineData("GET", "/{a}/{a}")]
    [InlineData("GET", " ")]
    [InlineData("OPTIONS", "/a")]
    [InlineData("", "/a")]
    public void Add_InvalidRoute_IsRejectedWithoutLeavingResidue(string method, string path)
    {
        var table = new WebApiRouteTable();

        Assert.Throws<ArgumentException>(() => Add(table, method, path, "bad"));
        Assert.Equal("404", Describe(table.Match("GET", "/a")));
        Assert.Equal("404", Describe(table.Match("GET", "/a/b")));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("?", "")]
    [InlineData("?a=1&a=2&b=x+y%2B", "a=1;b=x y+")]
    [InlineData("?flag&empty=&eq=a=b", "empty=;eq=a=b;flag=")]
    [InlineData("?A=1&a=2", "A=1;a=2")]
    [InlineData("?%E5%90%8D=%E5%80%BC&&bad=%zz", "bad=%zz;名=值")]
    public void QueryString_Parse(string? query, string expected)
    {
        var actual = WebApiQueryString.Parse(query)
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={pair.Value}");

        Assert.Equal(expected, string.Join(';', actual));
    }

    private static void Add(WebApiRouteTable table, string method, string path, string name) =>
        table.Add(method, path, _ => WebApiResponseSnapshot.PlainText(name));

    private static string Describe(WebApiRouteMatch match)
    {
        if (match.Handler is null)
        {
            return match.AllowedMethods.Count == 0 ? "404" : "405:" + string.Join(',', match.AllowedMethods);
        }

        var request = new WebApiRequestSnapshot("GET", "/", "", "", new Dictionary<string, string>());
        var name = System.Text.Encoding.UTF8.GetString(match.Handler(request).BodyBytes);
        return match.Parameters.Count == 0
            ? name
            : name + ":" + string.Join(',', match.Parameters.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));
    }
}
