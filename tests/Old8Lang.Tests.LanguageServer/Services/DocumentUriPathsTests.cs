using Old8Lang.LanguageServer.Services;

namespace Old8Lang.Tests.LanguageServer.Services;

public class DocumentUriPathsTests
{
    [Theory]
    [InlineData("file:///C:/work/a.old8")]
    [InlineData("file:///c:/work/a.old8")]
    [InlineData("file:///c%3A/work/a.old8")]
    [InlineData("file:///C%3a/work/a.old8")]
    public void Canonicalize_UnifiesDriveSpellings(string uri)
    {
        Assert.Equal("file:///c:/work/a.old8", DocumentUriPaths.Canonicalize(uri, isWindows: true));
        Assert.Equal(uri, DocumentUriPaths.Canonicalize(uri, isWindows: false));
    }

    [Theory]
    [InlineData("file:///C:/work/A.old8", "file:///c:/work/a.old8")]
    [InlineData("file:///C:/work/a.old8", "file:///d:/work/a.old8")]
    public void Canonicalize_KeepsDifferentFilesApart(string left, string right) =>
        Assert.NotEqual(
            DocumentUriPaths.Canonicalize(left, isWindows: true),
            DocumentUriPaths.Canonicalize(right, isWindows: true));

    [Theory]
    [InlineData("file:///test.old8")]
    [InlineData("file:///home/a%20b/x.old8")]
    [InlineData("file://server/share/a.old8")]
    [InlineData("untitled:Untitled-1")]
    public void Canonicalize_LeavesUrisWithoutDriveUnchanged(string uri) =>
        Assert.Equal(uri, DocumentUriPaths.Canonicalize(uri, isWindows: true));

    [Theory]
    [InlineData("c:\\Users\\Mixed", "C:\\Users\\Mixed")]
    [InlineData("C:\\Users", "C:\\Users")]
    [InlineData("\\\\server\\share", "\\\\server\\share")]
    [InlineData("/c/users", "/c/users")]
    [InlineData("", "")]
    public void NormalizeDrive_OnlyChangesDriveLetter(string path, string expected)
    {
        Assert.Equal(expected, DocumentUriPaths.NormalizeDrive(path, isWindows: true));
        Assert.Equal(path, DocumentUriPaths.NormalizeDrive(path, isWindows: false));
    }
}
