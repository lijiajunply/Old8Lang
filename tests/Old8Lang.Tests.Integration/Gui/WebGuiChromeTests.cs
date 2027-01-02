using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.Gui;

[Collection("Sequential")]
public class WebGuiChromeTests
{
    private const string BrowserScript = """
        import "Gui"

        count <- Gui.State(0)
        name <- Gui.State("")
        agreed <- Gui.State(false)
        pick <- Gui.State("未选")
        level <- Gui.State(0.5)

        async func Slow() {
            await Task.Delay(250)
            count.Set(count.Get() + 1)
        }

        func ChildBody() {
            return Gui.VStack([Gui.Text("子窗口:" + count.Get().ToStr())]).Padding(6)
        }

        func Body() {
            return Gui.VStack([
                Gui.Text("计数=" + count.Get().ToStr()).FontSize(18),
                Gui.Button("加一", () -> { count.Set(count.Get() + 1) }),
                Gui.Button("异步", Slow),
                Gui.Button("开窗", () -> { Gui.OpenWindow("子窗口", ChildBody) }),
                Gui.HStack([Gui.Text("横栈"), Gui.Text("内容")]).Spacing(8),
                Gui.VStack([Gui.Text("内边距")]).Padding(10),
                Gui.TextField("名字", name.Bind()),
                Gui.Checkbox("同意", agreed.Bind()),
                Gui.Select(["a", "b c"], pick.Bind()),
                Gui.Slider(0.0, 1.0, level.Bind()),
                Gui.Scroll(Gui.VStack([Gui.Text("滚动")])),
                Gui.Table(["列一", "列二"], [{"列一": "1", "列二": "2"}]),
                Gui.Text("状态:" + name.Get() + "/" + agreed.Get().ToStr() + "/" + pick.Get() + "/" + level.Get().ToStr())
            ]).Spacing(6)
        }

        Gui.Run("浏览器端到端", Body)
        PrintLine("after=" + count.Get().ToStr() + "," + name.Get() + "," + agreed.Get().ToStr() + "," + pick.Get() + "," + level.Get().ToStr())
        """;

    [Fact]
    public async Task HeadlessChrome_InteractsWithAllControlsAsyncBusyMultiWindowAndClose()
    {
        var directory = Directory.CreateTempSubdirectory("o8-webgui-chrome-");
        using var process = StartApp(directory.FullName, BrowserScript, out var port);
        try
        {
            var url = await ReadUrlAsync(process, port).WaitAsync(TimeSpan.FromSeconds(20));
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            await using var chrome = await ChromeHeadlessSession.StartAsync();
            await chrome.NavigateAsync(url);

            var timeout = TimeSpan.FromSeconds(15);
            await chrome.WaitUntilAsync(
                "document.querySelector('#o8-root [data-window-id=\"w1\"]:not([hidden]) .o8-vstack') !== null",
                timeout, "首帧内容挂载");

            var structure = await chrome.EvaluateStringAsync("""
                JSON.stringify({
                    texts: document.querySelectorAll('.o8-text').length,
                    buttons: document.querySelectorAll('button.o8-btn').length,
                    hstack: document.querySelectorAll('.o8-hstack').length,
                    pad: document.querySelectorAll('.o8-pad').length,
                    textField: document.querySelectorAll('input.o8-input').length,
                    checkbox: document.querySelectorAll('.o8-check input').length,
                    select: document.querySelectorAll('select.o8-select').length,
                    selectOptions: [...document.querySelector('select.o8-select').options].map(o => o.value).join('|'),
                    selectValue: document.querySelector('select.o8-select').value,
                    selectIndex: document.querySelector('select.o8-select').selectedIndex,
                    slider: document.querySelectorAll('input.o8-slider[step="any"]').length,
                    scroll: document.querySelectorAll('.o8-scroll').length,
                    table: document.querySelectorAll('.o8-table-wrap .o8-table').length,
                    scrollMaxHeight: getComputedStyle(document.querySelector('.o8-scroll')).maxHeight,
                    textWhiteSpace: getComputedStyle(document.querySelector('.o8-text')).whiteSpace,
                    chrome: document.querySelectorAll('.o8-window, .o8-window-active, .o8-window-body, .o8-window-tabs, .o8-window-tab, .o8-window-header, .o8-window-title, .o8-window-close').length,
                    layers: document.querySelectorAll('#o8-root > div[data-window-id]').length,
                    layerBorder: getComputedStyle(document.querySelector('#o8-root > div[data-window-id]')).borderTopStyle,
                    layerPadding: getComputedStyle(document.querySelector('#o8-root > div[data-window-id]')).paddingTop
                })
                """);
            Assert.Contains("\"texts\":", structure);
            using (var parsed = System.Text.Json.JsonDocument.Parse(structure))
            {
                var root = parsed.RootElement;
                Assert.True(root.GetProperty("texts").GetInt32() >= 4);
                Assert.True(root.GetProperty("buttons").GetInt32() >= 3);
                Assert.Equal(1, root.GetProperty("hstack").GetInt32());
                Assert.Equal(1, root.GetProperty("pad").GetInt32());
                Assert.Equal(1, root.GetProperty("textField").GetInt32());
                Assert.Equal(1, root.GetProperty("checkbox").GetInt32());
                Assert.Equal(1, root.GetProperty("select").GetInt32());
                Assert.Equal("a|b c", root.GetProperty("selectOptions").GetString());
                Assert.Equal("", root.GetProperty("selectValue").GetString());
                Assert.Equal(-1, root.GetProperty("selectIndex").GetInt32());
                Assert.Equal(1, root.GetProperty("slider").GetInt32());
                Assert.Equal(1, root.GetProperty("scroll").GetInt32());
                Assert.Equal(1, root.GetProperty("table").GetInt32());
                Assert.Equal("320px", root.GetProperty("scrollMaxHeight").GetString());
                Assert.Equal("pre-wrap", root.GetProperty("textWhiteSpace").GetString());
                Assert.Equal(0, root.GetProperty("chrome").GetInt32());
                Assert.Equal(1, root.GetProperty("layers").GetInt32());
                Assert.Equal("none", root.GetProperty("layerBorder").GetString());
                Assert.Equal("0px", root.GetProperty("layerPadding").GetString());
            }

            // 同步按钮点击与文本刷新，按钮不得被禁用。
            await chrome.ClickButtonByTextAsync("加一");
            await chrome.WaitUntilAsync(
                "[...document.querySelectorAll('.o8-text')].some(e => e.textContent === '计数=1')",
                timeout, "同步按钮刷新");
            Assert.Equal("false|false", await chrome.EvaluateStringAsync("""
                (() => { const b = [...document.querySelectorAll('button.o8-btn')].find(x => x.textContent === '加一'); return b.disabled + '|' + b.hasAttribute('disabled'); })()
                """));

            // TextField input 事件写回状态并刷新。
            await chrome.EvaluateStringAsync("""
                (() => { const el = document.querySelector('input.o8-input'); el.focus(); el.value = '小明'; el.dispatchEvent(new Event('input', { bubbles: true })); return 'ok'; })()
                """);
            await chrome.WaitUntilAsync(
                "[...document.querySelectorAll('.o8-text')].some(e => e.textContent === '状态:小明/false/未选/0.5')",
                timeout, "TextField 写回");

            // 输入法组合期间不写回；强制刷新到达的外部值挂到 pendingValue，不覆盖用户正在输入的内容。
            await chrome.EvaluateStringAsync("""
                (() => {
                    const el = document.querySelector('input.o8-input');
                    el.focus();
                    el.dispatchEvent(new CompositionEvent('compositionstart', { bubbles: true }));
                    el.value = 'xm';
                    el.dispatchEvent(new Event('input', { bubbles: true }));
                    return 'ok';
                })()
                """);
            await chrome.ClickButtonByTextAsync("加一");
            await chrome.WaitUntilAsync(
                "[...document.querySelectorAll('.o8-text')].some(e => e.textContent === '计数=2') && document.querySelector('input.o8-input').dataset.pendingValue === '小明'",
                timeout, "组合期间保留输入");
            Assert.Equal("1|xm|小明", await chrome.EvaluateStringAsync("""
                (() => { const el = document.querySelector('input.o8-input'); return el.dataset.composing + '|' + el.value + '|' + el.dataset.pendingValue; })()
                """));
            Assert.Equal("ok|", await chrome.EvaluateStringAsync("""
                (() => {
                    const el = document.querySelector('input.o8-input');
                    el.value = '小明';
                    el.dispatchEvent(new CompositionEvent('compositionend', { bubbles: true }));
                    return 'ok|' + (el.dataset.composing ?? '') + (el.dataset.pendingValue ?? '');
                })()
                """));

            // 聚焦时的外部刷新只记录 pendingValue，失焦后恢复服务端值。
            await chrome.EvaluateStringAsync("""
                (() => { document.querySelector('input.o8-input').value = '草稿'; return 'ok'; })()
                """);
            await chrome.EvaluateStringAsync("document.querySelector('.o8-check input').click()");
            await chrome.WaitUntilAsync(
                "[...document.querySelectorAll('.o8-text')].some(e => e.textContent === '状态:小明/true/未选/0.5') && document.querySelector('input.o8-input').dataset.pendingValue === '小明'",
                timeout, "Checkbox 写回与聚焦保留");
            Assert.Equal("草稿", await chrome.EvaluateStringAsync("document.querySelector('input.o8-input').value"));
            Assert.Equal("小明|", await chrome.EvaluateStringAsync("""
                (() => {
                    const el = document.querySelector('input.o8-input');
                    el.dispatchEvent(new Event('blur', { bubbles: true }));
                    return el.value + '|' + (el.dataset.pendingValue ?? '');
                })()
                """));

            await chrome.EvaluateStringAsync("""
                (() => { const el = document.querySelector('select.o8-select'); el.value = 'b c'; el.dispatchEvent(new Event('change', { bubbles: true })); return 'ok'; })()
                """);
            await chrome.WaitUntilAsync(
                "[...document.querySelectorAll('.o8-text')].some(e => e.textContent === '状态:小明/true/b c/0.5')",
                timeout, "Select 写回");

            await chrome.EvaluateStringAsync("""
                (() => { const el = document.querySelector('input.o8-slider'); el.value = '0.25'; el.dispatchEvent(new Event('input', { bubbles: true })); return 'ok'; })()
                """);
            await chrome.WaitUntilAsync(
                "[...document.querySelectorAll('.o8-text')].some(e => e.textContent === '状态:小明/true/b c/0.25')",
                timeout, "Slider 写回");

            // 异步按钮：服务端 busy 回执驱动忙碌态，完成后恢复。
            await chrome.ClickButtonByTextAsync("异步");
            await chrome.WaitUntilAsync(
                "[...document.querySelectorAll('button.o8-btn')].some(x => x.textContent === '异步' && x.classList.contains('o8-busy'))",
                timeout, "异步按钮忙碌态");
            await chrome.WaitUntilAsync(
                "[...document.querySelectorAll('.o8-text')].some(e => e.textContent === '计数=3') && [...document.querySelectorAll('button.o8-btn')].every(x => x.textContent !== '异步' || !x.classList.contains('o8-busy'))",
                timeout, "异步按钮完成态");

            // Web 单窗口：打开子窗口只替换当前显示内容，不生成窗口容器、标签栏、标题栏和关闭按钮。
            await chrome.ClickButtonByTextAsync("开窗");
            await chrome.WaitUntilAsync(
                "document.querySelectorAll('#o8-root > div[data-window-id]').length === 2 && document.querySelector('#o8-root [data-window-id=\"w2\"]:not([hidden])').textContent.includes('子窗口:3')",
                timeout, "子窗口内容");
            Assert.Equal("true|false|none|block|0|none|0px", await chrome.EvaluateStringAsync("""
                (() => {
                    const main = document.querySelector('#o8-root [data-window-id="w1"]');
                    const child = document.querySelector('#o8-root [data-window-id="w2"]');
                    return main.hidden + '|' + child.hidden + '|' +
                        getComputedStyle(main).display + '|' + getComputedStyle(child).display + '|' +
                        document.querySelectorAll('.o8-window, .o8-window-active, .o8-window-body, .o8-window-tabs, .o8-window-tab, .o8-window-header, .o8-window-title, .o8-window-close').length + '|' +
                        getComputedStyle(child).borderTopStyle + '|' + getComputedStyle(child).paddingTop;
                })()
                """));

            // 关闭浏览器页面断开 WebSocket 后，会话正常结束并继续执行 Gui.Run 之后的语句。
            await chrome.NavigateAsync("about:blank");
            Assert.True(process.WaitForExit(20_000), "Chrome 关闭页面后 CLI 进程未退出");
            var stdout = await stdoutTask;
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("after=3,小明,true,b c,0.25", stdout);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            directory.Delete(recursive: true);
        }
    }

    private static Process StartApp(string workingDirectory, string scriptText, out int port)
    {
        var script = Path.Combine(workingDirectory, "browser.old8");
        File.WriteAllText(script, scriptText);
        port = GetFreePort();
        var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }
        };
        process.StartInfo.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
        process.StartInfo.ArgumentList.Add("--gui");
        process.StartInfo.ArgumentList.Add("web");
        process.StartInfo.ArgumentList.Add("--gui-port");
        process.StartInfo.ArgumentList.Add(port.ToString());
        process.StartInfo.ArgumentList.Add("--no-open");
        process.StartInfo.ArgumentList.Add("-f");
        process.StartInfo.ArgumentList.Add(script);
        process.Start();
        return process;
    }

    private static async Task<string> ReadUrlAsync(Process process, int port)
    {
        while (true)
        {
            var line = await process.StandardError.ReadLineAsync();
            if (line is null)
            {
                throw new InvalidOperationException("进程在输出 Web GUI URL 之前退出");
            }

            if (line.Contains($"127.0.0.1:{port}/?token=", StringComparison.Ordinal))
            {
                return line.Trim();
            }
        }
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
