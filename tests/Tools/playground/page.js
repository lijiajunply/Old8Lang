// 通过真实页面（iframe）验证编辑器、示例、错误标注与分享。
import { decodeShare, encodeShare } from "/share.js";

export async function testPage({ test, check, equal, sleep }) {
  async function waitFor(condition, label) {
    for (let i = 0; i < 400; i++) {
      const value = condition();
      if (value) return value;
      await sleep(25);
    }
    throw new Error(`等待超时: ${label}`);
  }

  class Page {
    /** mark 是要等待的启动结果：started 或 startupFailed。 */
    static async open(hash = "", mark = "started", duringLoad = null) {
      const page = new Page();
      page.frame = document.createElement("iframe");
      page.frame.style.cssText = "width:1200px;height:900px";
      page.frame.src = `/index.html${hash}`;
      document.body.append(page.frame);
      if (duringLoad) await duringLoad(page);
      await page.reached(mark);
      return page;
    }

    reached(mark) { return waitFor(() => this.document?.documentElement?.dataset[mark], `页面状态 ${mark}`); }

    /** 像用户一样粘贴到编辑器，触发真实的编辑事件。 */
    paste(text) {
      const { ClipboardEvent, DataTransfer } = this.frame.contentWindow;
      const clipboardData = new DataTransfer();
      clipboardData.setData("text/plain", text);
      const event = new ClipboardEvent("paste", { clipboardData, bubbles: true, cancelable: true });
      // Firefox 不保留合成粘贴事件的外部 DataTransfer，显式提供测试数据。
      if (event.clipboardData?.getData("text/plain") !== text)
        Object.defineProperty(event, "clipboardData", { value: clipboardData });
      this.document.querySelector(".cm-content").dispatchEvent(event);
    }

    choose(index) {
      this.$("examples").value = String(index);
      this.$("examples").dispatchEvent(new Event("change"));
    }

    get document() { return this.frame.contentDocument; }
    get text() { return [...this.document.querySelectorAll(".cm-line")].map((line) => line.textContent).join("\n"); }
    get output() { return this.$("output").textContent; }
    get status() { return this.$("status").textContent; }
    $(id) { return this.document.getElementById(id); }

    ready() { return waitFor(() => this.$("run").textContent === "运行" && !this.$("run").disabled, "页面就绪"); }

    async run() {
      await this.ready();
      this.$("run").click();
      await this.ready();
      // 输出在下一帧写入页面。
      await sleep(50);
    }

    close() { this.frame.remove(); }
  }

  const page = await Page.open();

  await test("页面：载入首个示例但不自动运行", async () => {
    await page.ready();
    check(page.text.includes("你好"), `编辑器内容: ${page.text.slice(0, 80)}`);
    await sleep(300);
    equal([page.output, page.status], ["", "就绪"], "输出与状态");
  });

  await test("页面：关键字高亮", async () => {
    const select = page.$("examples");
    select.value = "4";
    select.dispatchEvent(new Event("change"));
    await waitFor(() => page.text.includes("union Shape"), "示例载入");
    const style = (word) => {
      const token = [...page.document.querySelectorAll(".cm-line span")].find((span) => span.textContent === word);
      check(token, `没有为 ${word} 着色`);
      return page.frame.contentWindow.getComputedStyle(token).color;
    };
    equal(style("union"), style("record"), "上下文关键字与保留关键字同色");
    check(style("record") !== style("Shape"), "关键字与类型名颜色相同");
  });

  const examples = await (await fetch("/__test__/examples.json")).json();
  for (const [index, { file, stdout, gui }] of examples.entries()) {
    await test(`页面：示例 ${file}`, async () => {
      const source = await (await fetch(`/examples/${file}`)).text();
      const select = page.$("examples");
      select.value = String(index);
      select.dispatchEvent(new Event("change"));
      await waitFor(() => page.text === source, "示例载入");
      if (gui) {
        await page.ready();
        page.$("run").click();
        await waitFor(() => !page.$("gui-preview").hidden &&
          page.document.querySelector("#gui-root .o8-window"), "GUI 预览挂载");
        equal(page.output, "", "交互前输出");
        page.document.querySelector("#gui-root .o8-window-close").click();
        await page.ready();
        await sleep(50);
      } else {
        await page.run();
      }
      equal(page.output, stdout, "输出");
      check(page.status.startsWith("运行完成"), page.status);
    });
  }

  await test("页面：GUI 预览交互、异步按钮与关闭后续语句", async () => {
    const source = [
      'import "Gui"',
      'count <- Gui.State(0)',
      'async func Slow() {',
      '    await Task.Delay(150)',
      '    count.Set(count.Get() + 10)',
      '    PrintLine("slow-done")',
      '}',
      'func Body() {',
      '    return Gui.VStack([',
      '        Gui.Text("计数=" + count.Get().ToStr()),',
      '        Gui.Button("加一", () -> { count.Set(count.Get() + 1); PrintLine("clicked") }),',
      '        Gui.Button("异步", Slow)',
      '    ])',
      '}',
      'Gui.Run("交互测试", Body)',
      'PrintLine("after-gui=" + count.Get().ToStr())',
    ].join("\n");
    page.frame.contentWindow.history.replaceState(null, "", "/index.html");
    page.frame.contentWindow.location.hash = await encodeShare(source);
    await waitFor(() => page.text === source, "代码载入");
    await page.ready();
    page.$("run").click();
    await waitFor(() => !page.$("gui-preview").hidden &&
      page.document.querySelector("#gui-root .o8-window"), "GUI 预览挂载");
    await waitFor(() => page.document.querySelector("#gui-root .o8-text")?.textContent === "计数=0", "首帧文本");
    equal([page.$("run").textContent, page.output], ["停止", ""], "交互态按钮与输出");
    check(page.status.includes("预览"), page.status);

    const clickButton = (label) => {
      const button = [...page.document.querySelectorAll("#gui-root .o8-btn")]
        .find((item) => item.textContent === label);
      check(button, `找不到按钮 ${label}`);
      button.click();
    };
    clickButton("加一");
    await waitFor(() => [...page.document.querySelectorAll("#gui-root .o8-text")]
      .some((item) => item.textContent === "计数=1"), "同步按钮刷新");
    await waitFor(() => page.output === "clicked\n", "回调输出");
    equal(page.document.querySelector("#gui-root .o8-btn").disabled, false, "按钮不得禁用");

    clickButton("异步");
    await waitFor(() => [...page.document.querySelectorAll("#gui-root .o8-btn")]
      .some((item) => item.textContent === "异步" && item.classList.contains("o8-busy")), "异步按钮忙碌态");
    await waitFor(() => [...page.document.querySelectorAll("#gui-root .o8-text")]
      .some((item) => item.textContent === "计数=11") && page.output.includes("slow-done\n"), "异步按钮完成");
    await waitFor(() => ![...page.document.querySelectorAll("#gui-root .o8-btn")]
      .some((item) => item.textContent === "异步" && item.classList.contains("o8-busy")), "忙碌态清除");

    page.document.querySelector("#gui-root .o8-window-close").click();
    await page.ready();
    await waitFor(() => page.output.includes("after-gui=11\n"), "关闭后续语句");
    await sleep(50);
    equal(page.$("gui-preview").hidden, true, "结束后收起预览");
    check(page.status.startsWith("运行完成"), page.status);
  });

  await test("页面：GUI 交互态停止与恢复", async () => {
    const source = [
      'import "Gui"',
      'func Body() {',
      '    return Gui.Text("等待关闭")',
      '}',
      'Gui.Run("停止测试", Body)',
      'PrintLine("不应输出")',
    ].join("\n");
    page.frame.contentWindow.history.replaceState(null, "", "/index.html");
    page.frame.contentWindow.location.hash = await encodeShare(source);
    await waitFor(() => page.text === source, "代码载入");
    await page.ready();
    page.$("run").click();
    await waitFor(() => !page.$("gui-preview").hidden &&
      page.document.querySelector("#gui-root .o8-window"), "GUI 预览挂载");
    equal(page.$("run").textContent, "停止", "交互态按钮");
    page.$("run").click();
    await page.ready();
    await sleep(50);
    equal([page.output, page.status], ["", "已停止"], "停止后");
    equal(page.$("gui-preview").hidden, true, "停止后收起预览");

    const next = 'PrintLine("恢复")';
    page.frame.contentWindow.history.replaceState(null, "", "/index.html");
    page.frame.contentWindow.location.hash = await encodeShare(next);
    await waitFor(() => page.text === next, "恢复代码载入");
    await page.run();
    equal(page.output, "恢复\n", "停止后可再次运行");
  });

  await test("页面：GUI 全控件、多窗口与异步按钮", async () => {
    const source = [
      'import "Gui"',
      'count <- Gui.State(0)',
      'name <- Gui.State("")',
      'agreed <- Gui.State(false)',
      'pick <- Gui.State("a")',
      'level <- Gui.State(0.5)',
      'async func Slow() {',
      '    await Task.Delay(200)',
      '    count.Set(count.Get() + 1)',
      '    PrintLine("slow")',
      '}',
      'func ChildBody() {',
      '    return Gui.VStack([Gui.Text("子窗口:" + count.Get().ToStr())]).Padding(6)',
      '}',
      'func Body() {',
      '    return Gui.VStack([',
      '        Gui.Text("计数=" + count.Get().ToStr()).FontSize(18),',
      '        Gui.Button("加一", () -> { count.Set(count.Get() + 1) }),',
      '        Gui.Button("异步", Slow),',
      '        Gui.Button("开窗", () -> { Gui.OpenWindow("子窗口", ChildBody) }),',
      '        Gui.HStack([Gui.Text("横栈"), Gui.Text("内容")]).Spacing(8),',
      '        Gui.VStack([Gui.Text("内边距")]).Padding(10),',
      '        Gui.TextField("名字", name.Bind()),',
      '        Gui.Checkbox("同意", agreed.Bind()),',
      '        Gui.Select(["a", "b"], pick.Bind()),',
      '        Gui.Slider(0.0, 1.0, level.Bind()),',
      '        Gui.Scroll(Gui.VStack([Gui.Text("滚动")])),',
      '        Gui.Table(["列一", "列二"], [{"列一": "1", "列二": "2"}]),',
      '        Gui.Text("状态:" + name.Get() + "/" + agreed.Get().ToStr() + "/" + pick.Get() + "/" + level.Get().ToStr())',
      '    ]).Spacing(6)',
      '}',
      'Gui.Run("全控件", Body)',
      'PrintLine("after=" + count.Get().ToStr() + "," + name.Get() + "," + agreed.Get().ToStr() + "," + pick.Get() + "," + level.Get().ToStr())',
    ].join("\n");
    page.frame.contentWindow.history.replaceState(null, "", "/index.html");
    page.frame.contentWindow.location.hash = await encodeShare(source);
    await waitFor(() => page.text === source, "代码载入");
    await page.ready();
    page.$("run").click();
    await waitFor(() => !page.$("gui-preview").hidden &&
      page.document.querySelector("#gui-root .o8-window"), "GUI 预览挂载");

    const root = () => page.document.querySelector("#gui-root");
    const counts = () => ({
      text: root().querySelectorAll(".o8-text").length,
      buttons: root().querySelectorAll("button.o8-btn").length,
      hstack: root().querySelectorAll(".o8-hstack").length,
      pad: root().querySelectorAll(".o8-pad").length,
      textField: root().querySelectorAll("input.o8-input").length,
      checkbox: root().querySelectorAll(".o8-check input").length,
      select: root().querySelectorAll("select.o8-select").length,
      slider: root().querySelectorAll('input.o8-slider[step="any"]').length,
      scroll: root().querySelectorAll(".o8-scroll").length,
      table: root().querySelectorAll(".o8-table-wrap .o8-table").length,
    });
    const initial = counts();
    check(initial.text >= 4 && initial.buttons >= 3 && initial.hstack === 1 && initial.pad === 1 &&
      initial.textField === 1 && initial.checkbox === 1 && initial.select === 1 &&
      initial.slider === 1 && initial.scroll === 1 && initial.table === 1, JSON.stringify(initial));

    const clickButton = (label, scope = root()) => {
      const button = [...scope.querySelectorAll(".o8-btn")].find((item) => item.textContent === label);
      check(button, `找不到按钮 ${label}`);
      button.click();
    };
    const hasText = (expected) => [...root().querySelectorAll(".o8-text")]
      .some((item) => item.textContent === expected);

    clickButton("加一");
    await waitFor(() => hasText("计数=1"), "同步按钮刷新");
    clickButton("异步");
    await waitFor(() => [...root().querySelectorAll(".o8-btn")]
      .some((item) => item.textContent === "异步" && item.classList.contains("o8-busy")), "异步按钮忙碌态");
    await waitFor(() => hasText("计数=2") && page.output.includes("slow\n") &&
      ![...root().querySelectorAll(".o8-btn")]
        .some((item) => item.textContent === "异步" && item.classList.contains("o8-busy")), "异步按钮完成");

    const field = root().querySelector("input.o8-input");
    field.focus();
    field.value = "小明";
    field.dispatchEvent(new page.frame.contentWindow.Event("input", { bubbles: true }));
    await waitFor(() => hasText("状态:小明/false/a/0.5"), "TextField 写回");

    root().querySelector(".o8-check input").click();
    await waitFor(() => hasText("状态:小明/true/a/0.5"), "Checkbox 写回");

    const select = root().querySelector("select.o8-select");
    select.value = "b";
    select.dispatchEvent(new page.frame.contentWindow.Event("change", { bubbles: true }));
    await waitFor(() => hasText("状态:小明/true/b/0.5"), "Select 写回");

    const slider = root().querySelector("input.o8-slider");
    slider.value = "0.25";
    slider.dispatchEvent(new page.frame.contentWindow.Event("input", { bubbles: true }));
    await waitFor(() => hasText("状态:小明/true/b/0.25"), "Slider 写回");

    clickButton("开窗");
    await waitFor(() => root().querySelectorAll(".o8-window").length === 2, "子窗口挂载");
    [...root().querySelectorAll(".o8-window-tab")].find((tab) => tab.textContent === "子窗口").click();
    await waitFor(() => root().querySelector(".o8-window-active").textContent.includes("子窗口:2"), "子窗口内容");
    [...root().querySelectorAll(".o8-window-tab")].find((tab) => tab.textContent === "全控件").click();
    await waitFor(() => root().querySelector(".o8-window-active").textContent.includes("计数=2") &&
      root().querySelector(".o8-window-active .o8-window-title").textContent === "全控件", "切回主窗口");
    [...root().querySelectorAll(".o8-window-tab")].find((tab) => tab.textContent === "子窗口").click();
    await waitFor(() => root().querySelector(".o8-window-active").textContent.includes("子窗口:2") &&
      root().querySelector(".o8-window-active .o8-window-title").textContent === "子窗口", "切回子窗口");
    root().querySelector(".o8-window-active .o8-window-close").click();
    await waitFor(() => root().querySelectorAll(".o8-window").length === 1, "子窗口关闭");

    root().querySelector(".o8-window-close").click();
    await page.ready();
    await waitFor(() => page.output.includes("after=2,小明,true,b,0.25\n"), "关闭后续输出");
    equal(page.$("gui-preview").hidden, true, "结束后收起预览");
    check(page.status.startsWith("运行完成"), page.status);
  });

  await test("页面：GUI 回调死循环停止后 1 秒兜底重建", async () => {
    const source = [
      'import "Gui"',
      'func Body() {',
      '    return Gui.VStack([',
      '        Gui.Text("卡住测试"),',
      '        Gui.Button("卡住", () -> { while true { x <- 1 } })',
      '    ])',
      '}',
      'Gui.Run("卡住", Body)',
      'PrintLine("不应输出")',
    ].join("\n");
    page.frame.contentWindow.history.replaceState(null, "", "/index.html");
    page.frame.contentWindow.location.hash = await encodeShare(source);
    await waitFor(() => page.text === source, "代码载入");
    await page.ready();
    page.$("run").click();
    await waitFor(() => !page.$("gui-preview").hidden &&
      page.document.querySelector("#gui-root .o8-window"), "GUI 预览挂载");
    const stuck = [...page.document.querySelectorAll("#gui-root .o8-btn")]
      .find((item) => item.textContent === "卡住");
    check(stuck, "找不到卡住按钮");
    stuck.click();
    await sleep(100);
    page.$("run").click();
    await page.ready();
    await sleep(50);
    equal([page.output, page.status], ["", "已停止"], "兜底停止后");
    const next = 'PrintLine("恢复")';
    page.frame.contentWindow.history.replaceState(null, "", "/index.html");
    page.frame.contentWindow.location.hash = await encodeShare(next);
    await waitFor(() => page.text === next, "恢复代码载入");
    await page.run();
    equal(page.output, "恢复\n", "兜底重建后可再次运行");
  });

  await test("页面：错误标注与说明", async () => {
    page.frame.contentWindow.location.hash = await encodeShare('PrintLine("before")\nx <- [1][5]');
    await waitFor(() => page.text.includes("before"), "代码载入");
    await page.run();
    equal(page.output, "before\n", "输出");
    const entry = page.document.querySelector("#diagnostics li").textContent;
    check(entry.includes("第 2 行") && entry.includes("INDEX_ERROR"), entry);
    const mark = page.document.querySelector(".cm-lintRange-error");
    check(mark?.closest(".cm-line").textContent === "x <- [1][5]", "错误没有标注在第 2 行");
    check(page.status.startsWith("运行出错"), page.status);
  });

  await test("页面：停止按钮与结束原因", async () => {
    page.frame.contentWindow.location.hash = await encodeShare('PrintLine("go")\nwhile true { x <- 1 }');
    await waitFor(() => page.text.includes("while true"), "代码载入");
    await page.ready();
    page.$("run").click();
    await waitFor(() => page.output === "go\n", "首行输出");
    equal(page.$("run").textContent, "停止", "按钮");
    page.$("run").click();
    await page.ready();
    equal([page.output, page.status], ["go\n", "已停止"], "停止后");
  });

  // 与上一个用例的代码不同，才能靠内容判断是否已经载入。
  const endless = 'PrintLine("go")\nwhile true { busy <- 1 }';
  const exampleSource = async (index) => (await fetch(`/examples/${examples[index].file}`)).text();

  /** 载入死循环代码并运行到出现首行输出。 */
  async function startEndless() {
    // 地址相同时不会触发 hashchange，先清掉上一次的。
    page.frame.contentWindow.history.replaceState(null, "", "/index.html");
    page.frame.contentWindow.location.hash = await encodeShare(endless);
    await waitFor(() => page.text === endless, "代码载入");
    await page.ready();
    page.$("run").click();
    await waitFor(() => page.output === "go\n", "首行输出");
  }

  for (const [name, replace, expected] of [
    ["示例", async () => page.choose(0), () => exampleSource(0)],
    ["分享链接", async () => { page.frame.contentWindow.location.hash = await encodeShare("PrintLine(7)"); }, async () => "PrintLine(7)"],
  ]) {
    await test(`页面：运行中载入${name}，旧运行不影响新代码`, async () => {
      const source = await expected();
      await startEndless();
      await replace();
      await waitFor(() => page.text === source, "新代码载入");
      equal(page.output, "", "载入后的输出");
      await page.ready();
      await sleep(300);
      equal([page.output, page.status], ["", "就绪"], "旧运行的输出与结论");
      equal(page.$("diagnostics").childElementCount, 0, "旧运行的错误");
      await page.run();
      check(page.output !== "" && !page.output.includes("go"), page.output);
      check(page.status.startsWith("运行完成"), page.status);
    });
  }

  await test("页面：运行中修改代码，旧错误不标注到新代码上", async () => {
    page.frame.contentWindow.location.hash = await encodeShare('PrintLine("snapshot")\nx <- [1][5]');
    await waitFor(() => page.text.includes("snapshot"), "代码载入");
    await page.ready();
    page.$("run").click();
    page.paste("// 新增\n// 两行\n");
    check(page.text.includes("// 新增"), "粘贴没有生效");
    await page.ready();
    await sleep(50);
    equal(page.output, "snapshot\n", "输出来自运行时的代码");
    equal(page.document.querySelector(".cm-lintRange-error, .cm-lint-marker"), null, "编辑器中的错误标注");
    const entry = page.document.querySelector("#diagnostics button");
    check(entry.textContent.includes("INDEX_ERROR") && entry.disabled, "旧错误应保留说明但不可定位");
    check(page.status.startsWith("运行出错") && page.status.includes("代码已修改"), page.status);
  });

  await test("页面：连续选择示例时以最后一次为准", async () => {
    const view = page.frame.contentWindow;
    const [original, last] = [view.fetch, await exampleSource(1)];
    view.fetch = async (url, ...rest) => {
      if (String(url).endsWith(examples[0].file)) await sleep(300);
      return original.call(view, url, ...rest);
    };
    try {
      page.choose(0);
      page.choose(1);
      await waitFor(() => page.text === last, "示例载入");
      await sleep(600);
      equal([page.text, page.$("examples").value], [last, "1"], "较慢的旧请求不应覆盖");
    } finally {
      view.fetch = original;
    }
  });

  for (const file of ["main.js", "editor.js", "session.js", "share.js"]) {
    await test(`页面：${file} 加载失败时提示并可重试`, async () => {
      const source = 'PrintLine("restored")';
      let broken;
      await fetch(`/__test__/fail?pattern=/${file}`);
      try {
        broken = await Page.open(await encodeShare(source), "startupFailed");
      } finally {
        await fetch("/__test__/fail?pattern=");
      }
      const alert = broken.$("startup-error");
      check(!alert.hidden && alert.textContent.includes("加载失败"), `提示: ${alert.textContent}`);
      check(!broken.status.includes("正在加载"), broken.status);
      equal(broken.$("run").disabled, true, "运行按钮禁用");
      broken.$("reload").click();
      await broken.reached("started");
      equal(broken.$("startup-error").hidden, true, "重试后提示消失");
      equal(broken.text, source, "重试后保留分享的代码");
      await broken.run();
      equal(broken.output, "restored\n", "重试后可运行");
      broken.close();
    });
  }

  await test("页面：加载失败可重试", async () => {
    let broken;
    try {
      await fetch("/__test__/fail?pattern=dotnet.js");
      broken = await Page.open();
      await waitFor(() => !broken.$("retry").hidden, "重试按钮");
      check(broken.status.startsWith("运行环境加载失败"), broken.status);
      await fetch("/__test__/fail?pattern=");
      broken.$("retry").click();
      await broken.run();
      check(broken.output.startsWith("你好"), broken.output);
    } finally {
      await fetch("/__test__/fail?pattern=");
      broken?.close();
    }
  });

  for (const [scenario, expected] of [
    ["503", "示例目录加载失败（503）"],
    ["malformed", "示例目录格式无效"],
    ["object", "示例目录格式无效"],
    ["invalid-entry", "示例目录第 1 项无效"],
    ["empty", "示例目录为空"],
  ]) {
    await test(`页面：示例目录 ${scenario} 失败不阻塞核心运行`, async () => {
      let opened;
      try {
        await fetch(`/__test__/index-scenario?value=${scenario}`);
        opened = await Page.open();
        await opened.ready();
        check(opened.$("notice").textContent.includes(expected), `提示: ${opened.$("notice").textContent}`);
        equal(opened.$("notice").hidden, false, "提示可见");
        equal(opened.text, "", "失败时没有载入示例");
        opened.paste('PrintLine("core-ok")');
        await opened.run();
        equal(opened.output, "core-ok\n", "核心运行仍可用");
      } finally {
        await fetch("/__test__/index-scenario?value=");
        opened?.close();
      }
    });
  }

  await test("页面：示例目录慢加载期间错误不永久禁用运行", async () => {
    let opened;
    try {
      await fetch("/__test__/index-scenario?value=slow");
      opened = await Page.open("", "started", async (page) => {
        await waitFor(() => page.document?.documentElement?.dataset.moduleLoaded === "true", "模块开始执行");
        await sleep(100);
        const view = page.frame.contentWindow;
        view.dispatchEvent(new view.ErrorEvent("error", { error: new Error("slow-load-error") }));
      });
      await opened.ready();
      equal(opened.document.documentElement.dataset.startupFailed, undefined, "不应标记启动失败");
      equal(opened.$("startup-error").hidden, true, "不显示启动失败");
      check(opened.text.includes("你好"), `应加载首个示例: ${opened.text.slice(0, 80)}`);
      opened.frame.contentWindow.location.hash = await encodeShare('PrintLine("slow-ok")');
      await waitFor(() => opened.text === 'PrintLine("slow-ok")', "分享代码载入");
      await opened.run();
      equal(opened.output, "slow-ok\n", "慢加载后核心运行");
    } finally {
      await fetch("/__test__/index-scenario?value=");
      opened?.close();
    }
  });

  await test("页面：示例读取失败提示原因且可恢复", async () => {
    let opened;
    try {
      await fetch("/__test__/fail?pattern=hello.old8");
      opened = await Page.open();
      await opened.ready();
      check(opened.$("notice").textContent.includes("示例加载失败（503）"), `提示: ${opened.$("notice").textContent}`);
      equal(opened.$("notice").hidden, false, "提示可见");
      opened.paste('PrintLine("still-ok")');
      await opened.run();
      equal(opened.output, "still-ok\n", "示例失败时核心运行仍可用");
      await fetch("/__test__/fail?pattern=");
      opened.choose(0);
      await waitFor(() => opened.text.includes("你好"), "示例重新载入");
      equal(opened.$("notice").hidden, true, "恢复后提示消失");
      await opened.run();
      check(opened.output.startsWith("你好"), opened.output);
    } finally {
      await fetch("/__test__/fail?pattern=");
      opened?.close();
    }
  });

  const tricky = '// 中文、"引号"与\n\nPrintLine("<img src=x onerror=alert(1)>")\nPrintLine(\'"\')\n\tPrintLine("😀")';
  await test("分享：按钮生成的链接可还原，且不自动运行、不解析 HTML", async () => {
    page.frame.contentWindow.location.hash = await encodeShare(tricky);
    await waitFor(() => page.text === tricky, "代码载入");
    page.frame.contentWindow.history.replaceState(null, "", "/index.html");
    page.$("share").click();
    await waitFor(() => page.status.startsWith("分享链接已"), "分享完成");
    const opened = await Page.open(page.frame.contentWindow.location.hash);
    equal(opened.text, tricky, "还原的代码");
    await opened.ready();
    await sleep(300);
    equal(opened.output, "", "不自动运行");
    await opened.run();
    equal(opened.output, '<img src=x onerror=alert(1)>\n"\n😀\n', "输出");
    equal(opened.$("output").childElementCount, 0, "输出中的元素数");
    opened.close();
  });

  const failureOf = async (action) => {
    try {
      await action();
      return "未报错";
    } catch (error) {
      return error.message;
    }
  };

  /** 绕过 encodeShare 的长度检查，构造恶意链接。 */
  async function forgeShare(source) {
    const stream = new Blob([source]).stream().pipeThrough(new CompressionStream("deflate-raw"));
    const bytes = new Uint8Array(await new Response(stream).arrayBuffer());
    const binary = Array.from(bytes, (byte) => String.fromCharCode(byte)).join("");
    return "#v1=" + btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replaceAll("=", "");
  }

  await test("分享：生成前按 UTF-8 字节限制 100 KB", async () => {
    const limit = 100 * 1024;
    const largest = "中".repeat(Math.floor(limit / 3)) + "a".repeat(limit % 3);
    equal(await decodeShare(await encodeShare(largest)) === largest, true, "恰好 100 KB 可还原");
    equal(await failureOf(() => encodeShare(`${largest}a`)), "分享的代码超过 100 KB 上限", "超出 1 字节");
  });

  await test("分享：代码超限时不改地址、不复制", async () => {
    const opened = await Page.open(await encodeShare("PrintLine(1)"));
    const view = opened.frame.contentWindow;
    const copied = [];
    Object.defineProperty(view.navigator, "clipboard", {
      configurable: true, value: { writeText: async (text) => { copied.push(text); } },
    });
    const before = view.location.href;
    await opened.ready();
    opened.$("share").click();
    await waitFor(() => opened.status === "分享链接已复制", "正常分享");
    equal(copied, [before], "正常分享复制的链接");

    opened.paste("中".repeat(40_000));
    opened.$("share").click();
    await waitFor(() => !opened.$("notice").hidden, "超限提示");
    equal(opened.$("notice").textContent, "分享的代码超过 100 KB 上限", "提示");
    equal([copied.length, view.location.href], [1, before], "复制次数与地址");
    check(!opened.status.includes("已复制"), opened.status);
    opened.close();
  });

  await test("分享：损坏、过大和未知版本的链接给出提示", async () => {
    const valid = await encodeShare("PrintLine(1)");
    const failure = (hash) => failureOf(() => decodeShare(hash));
    equal(await failure(valid.slice(0, -4)), "分享链接不完整或已损坏", "截断");
    equal(await failure("#v1=***"), "分享链接不完整或已损坏", "非法字符");
    equal(await failure("#v2=abc"), "不支持的分享链接版本", "未知版本");
    equal(await decodeShare(await forgeShare("PrintLine(1)")), "PrintLine(1)", "构造的链接格式有效");
    equal(await failure(await forgeShare("a".repeat(5_000_000))), "分享的代码超过 100 KB 上限", "过大");
    equal(await decodeShare("#section"), null, "普通锚点");
    const opened = await Page.open("#v1=***");
    equal(opened.$("notice").textContent, "分享链接不完整或已损坏", "页面提示");
    opened.close();
  });

  page.close();
}
