using Old8Lang.Ide.Core;

namespace Old8Lang.Tests.Integration.Ide;

public class ToolPathsResolverSidecarTests
{
    [Fact]
    public void ToolPathsResolver_IsolatedBundledToolsSubdirectory_IsPreferred()
    {
        var temp = Path.Combine(Path.GetTempPath(), "old8lang-tool-isolated-" + Guid.NewGuid().ToString("N"));
        var isolatedLspDir = Path.Combine(temp, "tools", "Old8Lang.LanguageServer");
        var isolatedWorkerDir = Path.Combine(temp, "tools", "Old8Lang.Tooling.Worker");
        Directory.CreateDirectory(isolatedLspDir);
        Directory.CreateDirectory(isolatedWorkerDir);
        try
        {
            var isolatedLsp = Path.Combine(isolatedLspDir, "Old8Lang.LanguageServer.dll");
            var isolatedWorker = Path.Combine(isolatedWorkerDir, "Old8Lang.Tooling.Worker.dll");
            File.WriteAllText(isolatedLsp, "isolated lsp");
            File.WriteAllText(isolatedWorker, "isolated worker");
            File.WriteAllText(Path.Combine(temp, "Old8Lang.LanguageServer.dll"), "flat lsp");

            var resolver = new ToolPathsResolver
            {
                BundledDirectoryOverride = temp,
                PathSearchOverride = "",
                RepositoryRootOverride = temp
            };

            var lsp = resolver.ResolveLsp(temp);
            Assert.True(lsp.IsAvailable);
            Assert.Equal(IdeToolSource.Bundled, lsp.Source);
            Assert.Equal(isolatedLsp, lsp.ResolvedPath);

            var worker = resolver.ResolveWorker(temp);
            Assert.True(worker.IsAvailable);
            Assert.Equal(IdeToolSource.Bundled, worker.Source);
            Assert.Equal(isolatedWorker, worker.ResolvedPath);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }
}
