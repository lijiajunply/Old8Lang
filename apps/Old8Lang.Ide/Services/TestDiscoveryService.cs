using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Models;

namespace Old8Lang.Ide.Services;

/// <summary>通过语言服务静态发现测试入口文件中的 TestRunner 用例并转换为测试面板行模型。</summary>
public sealed record TestDiscoveryOutcome(IReadOnlyList<TestCaseRowViewModel> Cases, string? Error);

public sealed class TestDiscoveryService(LspClient lspClient)
{
    public async Task<TestDiscoveryOutcome> DiscoverAsync(string entryFilePath)
    {
        try
        {
            var discovery = await lspClient.DiscoverTestsAsync(entryFilePath);
            if (discovery is null)
            {
                return new TestDiscoveryOutcome([], "测试: 未能获取静态发现结果");
            }

            var rows = discovery.Cases.Select(item => new TestCaseRowViewModel
            {
                CaseId = item.Id,
                Suite = item.Suite,
                Name = item.Name,
                FilePath = entryFilePath,
                Line = item.Line + 1,
                Column = item.Column,
                Status = "未运行"
            }).ToList();
            return new TestDiscoveryOutcome(rows, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            return new TestDiscoveryOutcome([], $"测试发现失败：{ex.Message}");
        }
    }
}
