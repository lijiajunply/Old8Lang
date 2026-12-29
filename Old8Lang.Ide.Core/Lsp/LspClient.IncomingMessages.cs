using System.Diagnostics;
using System.Text.Json;

namespace Old8Lang.Ide.Core.Lsp;

/// <summary>语言服务器发来的响应、通知与请求。</summary>
public sealed partial class LspClient
{
    private void HandleIncomingMessage(JsonElement root)
    {
        if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number &&
            !root.TryGetProperty("method", out _))
        {
            var id = idEl.GetInt32();
            if (_pending.TryRemove(id, out var tcs))
            {
                if (root.TryGetProperty("error", out var err))
                {
                    var msg = err.TryGetProperty("message", out var m) ? m.GetString() : err.GetRawText();
                    tcs.TrySetException(new InvalidOperationException($"LSP Error: {msg}"));
                }
                else if (root.TryGetProperty("result", out var res))
                {
                    tcs.TrySetResult(res.Clone());
                }
                else
                {
                    tcs.TrySetResult(default);
                }
            }

            return;
        }

        if (root.TryGetProperty("method", out var methodEl))
        {
            var method = methodEl.GetString();
            if (TraceEnabled) TraceMessage?.Invoke($"[LSP <-] {method}");

            if (root.TryGetProperty("id", out var serverRequestId) &&
                serverRequestId.ValueKind == JsonValueKind.Number &&
                _process is { HasExited: false } process)
            {
                _ = RespondToServerRequestAsync(process, serverRequestId.GetInt32(), method);
                return;
            }

            if (method == "textDocument/publishDiagnostics" && root.TryGetProperty("params", out var p))
            {
                var diagParams = p.Deserialize<LspPublishDiagnosticsParams>(JsonOptions);
                if (diagParams is not null)
                {
                    DiagnosticsReceived?.Invoke(diagParams with { Uri = DocumentPathConverter.NormalizeServerUri(diagParams.Uri) });
                }
            }
            else if (method == "old8lang/inspectProject/progress" && root.TryGetProperty("params", out var progressParams))
            {
                var progress = progressParams.Deserialize<LspProjectInspectionProgress>(JsonOptions);
                if (progress is not null)
                {
                    ProjectInspectionProgressReceived?.Invoke(progress);
                }
            }
            else if (method == "window/logMessage" && root.TryGetProperty("params", out var lp) &&
                     lp.TryGetProperty("message", out var lm))
            {
                TraceMessage?.Invoke($"[LSP log] {lm.GetString()}");
            }
        }
    }

    /// <summary>回应服务器发起的请求；语义令牌刷新请求随后通知编辑器重新获取装饰。</summary>
    private async Task RespondToServerRequestAsync(Process process, int id, string? method)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id,
                result = (object?)null
            }, JsonOptions);
            await WriteMessageAsync(process.StandardInput.BaseStream, payload, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return;
        }

        if (method == "workspace/semanticTokens/refresh")
        {
            SemanticTokensRefreshRequested?.Invoke();
        }
    }
}
