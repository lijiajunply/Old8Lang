// 在真实浏览器中驱动发布产物里的 session.js，把每项结果发回 playground_browser_test.py。
import { Ending, PlaygroundSession, State } from "/session.js";
import { testPage } from "./page.js";

const results = [];

function check(condition, message) {
  if (!condition) throw new Error(message);
}

function equal(actual, expected, label) {
  const [a, e] = [JSON.stringify(actual), JSON.stringify(expected)];
  check(a === e, `${label}: 期望 ${e?.slice(0, 300)}，实际 ${a?.slice(0, 300)}`);
}

/** 把回调式的会话包装成可等待的形式。 */
class Driver {
  output = "";
  chunks = 0;
  #states = [];
  #waiters = [];
  #end = null;

  constructor(limits) {
    this.session = new PlaygroundSession({
      onState: (state, detail) => {
        this.#states.push({ state, detail });
        this.#waiters = this.#waiters.filter(({ wanted, resolve }) => !(wanted === state && (resolve(detail ?? ""), true)));
      },
      onOutput: (text) => { this.output += text; this.chunks++; this.onOutput?.(); },
      onEnd: (ending) => this.#end?.(ending),
    }, { limits });
  }

  until(wanted) {
    return this.session.state === wanted
      ? Promise.resolve("")
      : new Promise((resolve) => this.#waiters.push({ wanted, resolve }));
  }

  /** 等到就绪后运行，返回结束方式。 */
  async run(source, input) {
    await this.until(State.ready);
    this.output = "";
    this.chunks = 0;
    return new Promise((resolve) => {
      this.#end = resolve;
      check(this.session.run(source, input), "会话拒绝运行");
    });
  }
}

const sleep = (milliseconds) => new Promise((resolve) => setTimeout(resolve, milliseconds));

class FakeWorker {
  static instances = [];
  constructor(url, options) {
    this.url = url;
    this.options = options;
    this.terminated = false;
    this.posted = [];
    this.onmessage = null;
    this.onerror = null;
    FakeWorker.instances.push(this);
  }
  postMessage(message) { this.posted.push(message); }
  terminate() { this.terminated = true; }
  send(data) { this.onmessage?.({ data }); }
  fail(message = "fake error") { this.onerror?.({ message, preventDefault() {} }); }
}

async function withFakeWorker(body) {
  const original = globalThis.Worker;
  FakeWorker.instances = [];
  globalThis.Worker = FakeWorker;
  try {
    await body(FakeWorker);
  } finally {
    globalThis.Worker = original;
  }
}

function waitState(session, wanted) {
  return new Promise((resolve) => {
    const started = performance.now();
    const poll = () => {
      if (session.state === wanted) resolve();
      else if (performance.now() - started > 2000) resolve();
      else setTimeout(poll, 5);
    };
    poll();
  });
}

async function test(name, body) {
  const started = performance.now();
  let error = null;
  let note;
  try {
    note = await body();
  } catch (failure) {
    error = [failure?.message, failure?.stack ?? failure].join("\n");
  }
  results.push({ name, error, note, milliseconds: Math.round(performance.now() - started) });
}

const main = new Driver();

await test("启动", async () => {
  await main.until(State.ready);
});

const corpus = await (await fetch("/__test__/corpus.json")).json();
for (const { file, source, stdout, rejected } of corpus) {
  await test(`语料 ${file}`, async () => {
    const { kind, result, message } = await main.run(source);
    equal(kind, Ending.done, `结束方式 ${message ?? ""}`);
    if (rejected) {
      equal(result.status, "Rejected", "状态");
      equal(main.output, "", "输出");
      check(result.diagnostics.length > 0 && result.diagnostics.every((item) => item.line > 0), "诊断缺少行号");
    } else {
      equal(result.diagnostics.filter((item) => item.severity === "Error"), [], "诊断");
      equal(main.output, stdout, "输出");
    }
  });
}

await test("同名方法与大小写变体不能绕过预检", async () => {
  const declaration = "class Flow { func AsAsync() { return 42 } }";
  for (const usage of [
    "s <- [1, 2].AsAsync(...[])",
    "func run(items) { return items.AsAsync() }\ns <- run([1])",
    "s <- buffer([1, 2], 1)",
    "s <- bUfFeR(source: [1, 2], capacity: 1)",
    "try {\n    s <- toListAsync([1, 2])\n} catch e {\n    PrintLine(\"swallowed\")\n}",
    "func cb(flow: Flow) { return flow.AsAsync() }\nr <- [[1, 2]].Map(cb)",
    "t <- SPAWN(() -> 1)",
    "Thread.Sleep(1)",
    "Sleep(1)",
  ]) {
    const { result } = await main.run(`PrintLine(1)\n${declaration}\n${usage}`);
    equal(result.status, "Rejected", "执行前拒绝");
    equal(result.diagnostics[0].code, "PLAYGROUND_UNSUPPORTED", "诊断");
    equal(main.output, "", "无副作用");
  }
  const { result } = await main.run(`${declaration}\nPrintLine(Flow().AsAsync())`);
  equal(result.status, "Succeeded", "同步方法");
  equal(main.output, "42\n", "同步输出");
});

await test("输入逐行读取", async () => {
  await main.run("a <- ReadLine()\nb <- Input()\nPrintLine(b + a)", "世界\n你好");
  equal(main.output, "你好世界\n", "输出");
});

await test("运行时错误带位置", async () => {
  const { result } = await main.run('PrintLine("before")\nx <- [1][5]');
  equal(main.output, "before\n", "输出");
  equal([result.status, result.diagnostics[0].code, result.diagnostics[0].line], ["Failed", "INDEX_ERROR", 2], "诊断");
});

for (const { name, source, stdout } of await (await fetch("/__test__/modules.json")).json()) {
  await test(`模块 ${name}`, async () => {
    const { result } = await main.run(source);
    equal(result.diagnostics, [], "诊断");
    equal(main.output, stdout, "输出");
  });
}

for (const [name, source, expected] of [
  ["AES", 'import "Crypto" as C\nPrintLine(C.AesEncrypt("abc", "0123456789abcdef", "0123456789abcdef"))', "浏览器不支持此操作"],
  ["RSA", 'import "Crypto" as C\nPrintLine(C.RsaEncrypt("abc", "key"))', "浏览器不支持此操作"],
  ["阻塞等待", "c <- ChannelCreate()\nPrintLine(ChannelReceive(c))", "浏览器中不支持阻塞等待"],
]) {
  await test(`平台不支持：${name}`, async () => {
    const { result } = await main.run(source);
    const [error] = result.diagnostics;
    check(error?.code === "PLAYGROUND_UNSUPPORTED" && error.message.startsWith(expected), JSON.stringify(result));
    return error.message;
  });
}

await test("死循环时页面可操作，停止后 1 秒内可再次运行", async () => {
  let ended;
  const running = main.run('PrintLine("started")\nwhile true { x <- 1 }').then((ending) => { ended = ending; });
  await new Promise((resolve) => { main.onOutput = resolve; });
  main.onOutput = null;
  let longest = 0;
  for (let i = 0; i < 20; i++) {
    const tick = performance.now();
    await sleep(25);
    longest = Math.max(longest, performance.now() - tick);
  }
  check(longest < 250, `页面卡顿 ${longest} ms`);
  const stopped = performance.now();
  main.session.stop();
  await running;
  equal(ended.kind, Ending.stopped, "结束方式");
  equal(main.output, "started\n", "停止前的输出应保留");
  await main.run("PrintLine(1)");
  const elapsed = performance.now() - stopped;
  equal(main.output, "1\n", "再次运行的输出");
  check(elapsed < 1000, `停止到再次完成耗时 ${elapsed} ms`);
  return `再次运行完成 ${Math.round(elapsed)} ms，定时器最长 ${Math.round(longest)} ms`;
});

await test("停止后旧输出不混入", async () => {
  const running = main.run('while true { PrintLine("old") }');
  await new Promise((resolve) => { main.onOutput = resolve; });
  main.onOutput = null;
  main.session.stop();
  await running;
  await main.run('PrintLine("new")');
  await sleep(200);
  equal(main.output, "new\n", "输出");
});

await test("无限输出达到上限后停止", async () => {
  const { kind } = await main.run('while true { PrintLine("0123456789012345678901234567890123456789") }');
  equal(kind, Ending.outputLimit, "结束方式");
  equal(main.output.length, 1024 * 1024, "输出长度");
  equal((await main.run("PrintLine(2)")).kind, Ending.done, "之后仍可运行");
});

await test("打印十万行", async () => {
  await main.run("i <- 0\nwhile i < 100000 {\n    i <- i + 1\n    PrintLine(i)\n}");
  const expected = Array.from({ length: 100000 }, (_, index) => `${index + 1}\n`).join("");
  check(main.output === expected, `输出不完整: ${main.output.slice(-30)}`);
  return `${main.chunks} 条消息`;
});

const recursive = "func f(n) { return f(n + 1) + 1 }";
for (const [name, source] of Object.entries({
  函数: recursive + "\nf(0)",
  方法: "class C { func recur() { return this.recur() + 1 } }\nC().recur()",
  互递归: "func f() { return g() + 1 }\nfunc g() { return f() + 1 }\nf()",
  回调: "func f(n) { return [n].Map((x) -> f(x)) }\nf(1)",
  捕获: recursive + "\ntry { f(0) } catch e { PrintLine(e.Type) }\nPrintLine(42)",
})) {
  await test(`递归保护与重建：${name}`, async () => {
    const { kind, result } = await main.run(source);
    equal(kind, Ending.done, "结束方式");
    equal(result.recursionLimitReached, true, "触发保护");
    equal(main.session.state, State.loading, "重建 Worker");
    if (name === "捕获") {
      equal(result.status, "Succeeded", "捕获后继续");
      equal(result.diagnostics, [], "无诊断");
      equal(main.output, "RecursionError\n42\n", "输出");
    } else {
      equal(result.status, "Failed", "失败状态");
      equal(result.diagnostics.length, 1, "诊断数量");
      equal(result.diagnostics[0].severity, "Error", "错误级别");
      equal(result.diagnostics[0].code, "RECURSION_ERROR", "错误码");
      check(result.diagnostics[0].message.length > 0, "错误说明");
      equal(main.output, "", "未捕获时无输出");
    }
    const next = await main.run("func depth(n) { if n == 0 { return 0 } return depth(n - 1) + 1 }\nPrintLine(depth(100))");
    equal(next.result?.recursionLimitReached, false, JSON.stringify(next));
    equal(main.output, "100\n", "新 Worker 支持 100 层");
  });
}

await test("递归保护触发后重建 Worker 并忽略旧事件", async () => withFakeWorker(async (FakeWorker) => {
  const endings = [];
  const session = new PlaygroundSession({
    onEnd: (ending) => endings.push(ending),
  }, { workerUrl: "fake://worker" });
  const first = FakeWorker.instances[0];
  first.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  await waitState(session, State.ready);
  equal(session.run("x", ""), true, "启动");
  first.send({
    type: "done", id: 1,
    result: {
      status: "Failed",
      diagnostics: [{ severity: "Error", code: "RECURSION_ERROR", message: "x", line: 1, column: 0 }],
      elapsedMilliseconds: 1,
      recursionLimitReached: true,
    },
  });
  equal(session.state, State.loading, "重建中");
  equal(first.terminated, true, "旧 Worker 已终止");
  equal(FakeWorker.instances.length, 2, "创建新 Worker");
  equal(endings.length, 1, "结束事件");
  equal(endings[0].kind, Ending.done, "结束方式");
  first.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  equal(session.state, State.loading, "旧 Worker 事件被忽略");
  const second = FakeWorker.instances[1];
  second.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  await waitState(session, State.ready);
  equal(session.state, State.ready, "新 Worker 就绪");
  session.dispose();
}));

await test("超时后停止", async () => {
  const driver = new Driver({ runMilliseconds: 500 });
  equal((await driver.run("while true { x <- 1 }")).kind, Ending.timeout, "结束方式");
  equal((await driver.run("PrintLine(3)")).kind, Ending.done, "之后仍可运行");
  driver.session.dispose();
});

await test("会话：关闭最后一个 GUI 窗口后恢复运行超时", async () => withFakeWorker(async (FakeWorker) => {
  const endings = [];
  const session = new PlaygroundSession({
    onEnd: (ending) => endings.push(ending),
  }, { limits: { runMilliseconds: 100 }, workerUrl: "fake://worker" });
  const first = FakeWorker.instances[0];
  first.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  await waitState(session, State.ready);
  check(session.run("x"), "启动");
  equal(session.state, State.running, "运行中");
  first.send({ type: "gui-frame", id: 1, frame: { type: "mount", windowId: "w1", title: "窗口", root: {} } });
  equal(session.state, State.interactive, "GUI 交互态");
  await sleep(180);
  equal(session.state, State.interactive, "交互态暂停运行超时");
  first.send({ type: "gui-frame", id: 1, frame: { type: "close", windowId: "w1" } });
  equal(session.state, State.running, "最后一个窗口关闭后恢复运行");
  await sleep(250);
  equal(endings.map((ending) => ending.kind), [Ending.timeout], "恢复后的超时结束");
  check(FakeWorker.instances.length === 2 && first.terminated, "超时后重建 Worker");
  equal(session.state, State.loading, "重建中");
  session.dispose();
}));

await test("加载超时后可重试", async () => withFakeWorker(async (FakeWorker) => {
  const endings = [];
  const outputs = [];
  const session = new PlaygroundSession({
    onOutput: (text) => outputs.push(text),
    onEnd: (ending) => endings.push(ending),
  }, { limits: { loadMilliseconds: 20 }, workerUrl: "fake://worker" });
  await waitState(session, State.loadFailed);
  equal(session.state, State.loadFailed, "超时状态");
  equal(endings.length, 0, "超时不应产生结束事件");
  check(session.state === State.loadFailed, "超时后应处于加载失败");
  session.retry();
  const second = FakeWorker.instances[1];
  check(second && FakeWorker.instances[0].terminated, "重试应替换 Worker");
  equal(session.state, State.loading, "重试加载中");
  second.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  equal(session.state, State.ready, "重试就绪");
  second.postMessage = (message) => {
    second.send({ type: "output", id: message.id, text: "retry-ok\n" });
    second.send({ type: "done", id: message.id, result: { status: "Succeeded", diagnostics: [], elapsedMilliseconds: 1 } });
  };
  check(session.run('PrintLine("retry-ok")'), "重试后应可运行");
  equal(session.state, State.ready, "运行后回到就绪");
  equal(endings.at(-1)?.kind, Ending.done, "结束方式");
  equal(outputs.join(""), "retry-ok\n", "输出");
  session.dispose();
}));

for (const pattern of ["dotnet.js", "dotnet.native", "Old8Lang.Runtime", "worker.js"]) {
  await test(`加载失败可重试：${pattern}`, async () => {
    let driver;
    try {
      await fetch(`/__test__/fail?pattern=${encodeURIComponent(pattern)}`);
      driver = new Driver();
      const message = await driver.until(State.loadFailed);
      await fetch("/__test__/fail?pattern=");
      check(message.length > 0, "缺少失败原因");
      driver.session.retry();
      equal((await driver.run("PrintLine(4)")).kind, Ending.done, "重试后可运行");
      return message.slice(0, 120);
    } finally {
      await fetch("/__test__/fail?pattern=");
      driver?.session.dispose();
    }
  });
}

await test("会话：加载中 onerror 失败且旧事件被忽略", async () => withFakeWorker(async (FakeWorker) => {
  const states = [];
  const endings = [];
  const outputs = [];
  const session = new PlaygroundSession({
    onState: (state, detail) => states.push([state, detail]),
    onOutput: (text) => outputs.push(text),
    onEnd: (ending) => endings.push(ending),
  }, { workerUrl: "fake://worker" });
  const first = FakeWorker.instances[0];
  check(first && session.state === State.loading, "应处于加载中");
  first.fail("加载失败测试");
  equal(session.state, State.loadFailed, "加载中崩溃应进入加载失败");
  equal(states.at(-1), [State.loadFailed, "加载失败测试"], "失败详情");
  equal(endings.length, 0, "加载失败不应发送结束事件");
  first.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  first.fail("旧 worker 迟到错误");
  equal(session.state, State.loadFailed, "已丢弃 Worker 的事件应忽略");
  session.retry();
  const second = FakeWorker.instances[1];
  check(second && first.terminated, "重试应终止旧 Worker 并新建");
  equal(session.state, State.loading, "重试加载中");
  second.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  equal(session.state, State.ready, "重试后就绪");
  second.postMessage = (message) => {
    second.send({ type: "output", id: message.id, text: "ok\n" });
    second.send({ type: "done", id: message.id, result: { status: "Succeeded", diagnostics: [], elapsedMilliseconds: 1 } });
  };
  check(session.run('PrintLine("ok")'), "重试后应可运行");
  equal(endings.at(-1)?.kind, Ending.done, "结束方式");
  equal(outputs.join(""), "ok\n", "输出");
  session.dispose();
}));

await test("会话：就绪空闲 onerror 只重建且不覆盖上次完成", async () => withFakeWorker(async (FakeWorker) => {
  const endings = [];
  const outputs = [];
  const session = new PlaygroundSession({
    onOutput: (text) => outputs.push(text),
    onEnd: (ending) => endings.push(ending),
  }, { workerUrl: "fake://worker" });
  const first = FakeWorker.instances[0];
  first.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  equal(session.state, State.ready, "初始就绪");
  first.postMessage = (message) => {
    first.send({ type: "output", id: message.id, text: "first\n" });
    first.send({ type: "done", id: message.id, result: { status: "Succeeded", diagnostics: [], elapsedMilliseconds: 1 } });
  };
  check(session.run('PrintLine("first")'), "首次运行");
  equal(endings.length, 1, "首次完成事件");
  equal(endings[0].kind, Ending.done, "首次结束方式");
  first.fail("空闲崩溃");
  const second = FakeWorker.instances[1];
  check(second && first.terminated, "空闲崩溃应重建 Worker");
  equal(session.state, State.loading, "重建中");
  equal(endings.length, 1, "空闲崩溃不应发送结束事件");
  first.fail("旧 worker 再次报错");
  first.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  equal(FakeWorker.instances.length, 2, "旧 Worker 事件不应再次重建");
  equal(session.state, State.loading, "旧 Worker 事件不应改变新状态");
  second.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  equal(session.state, State.ready, "重建后就绪");
  second.postMessage = (message) => {
    second.send({ type: "output", id: message.id, text: "next\n" });
    second.send({ type: "done", id: message.id, result: { status: "Succeeded", diagnostics: [], elapsedMilliseconds: 1 } });
  };
  outputs.length = 0;
  check(session.run('PrintLine("next")'), "重建后运行");
  equal(endings.length, 2, "下一次完成事件");
  equal(endings[1].kind, Ending.done, "下一次结束方式");
  equal(outputs.join(""), "next\n", "下一次输出");
  session.dispose();
}));

await test("会话：运行中 onerror 报崩溃并恢复后下一次成功", async () => withFakeWorker(async (FakeWorker) => {
  const endings = [];
  const outputs = [];
  const session = new PlaygroundSession({
    onOutput: (text) => outputs.push(text),
    onEnd: (ending) => endings.push(ending),
  }, { workerUrl: "fake://worker" });
  const first = FakeWorker.instances[0];
  first.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  equal(session.state, State.ready, "初始就绪");
  first.postMessage = () => {};
  check(session.run("while true { x <- 1 }"), "开始运行");
  equal(session.state, State.running, "运行中");
  first.fail("运行崩溃");
  equal(endings.at(-1)?.kind, Ending.crashed, "运行崩溃结束方式");
  equal(endings.at(-1)?.message, "运行崩溃", "运行崩溃说明");
  const second = FakeWorker.instances[1];
  check(second && first.terminated, "运行崩溃应重建 Worker");
  equal(session.state, State.loading, "重建中");
  const count = endings.length;
  first.fail("旧 worker 迟到错误");
  equal(endings.length, count, "旧 Worker 事件不应再次报结束");
  equal(FakeWorker.instances.length, 2, "旧 Worker 事件不应再次重建");
  second.send({ type: "ready", keywords: { reserved: [], contextual: [] } });
  equal(session.state, State.ready, "恢复后就绪");
  second.postMessage = (message) => {
    second.send({ type: "output", id: message.id, text: "alive\n" });
    second.send({ type: "done", id: message.id, result: { status: "Succeeded", diagnostics: [], elapsedMilliseconds: 1 } });
  };
  check(session.run('PrintLine("alive")'), "恢复后应可运行");
  equal(endings.at(-1)?.kind, Ending.done, "恢复后结束方式");
  equal(outputs.join(""), "alive\n", "恢复后输出");
  session.dispose();
}));

await testPage({ test, check, equal, sleep });

for (const [name, source] of (await (await fetch("/__test__/probes.json")).json())) {
  await test(`探测 ${name}`, async () => {
    const { kind, result, message } = await main.run(source);
    return JSON.stringify({ kind, status: result?.status, output: main.output.slice(0, 200), diagnostics: result?.diagnostics, message });
  });
}

await fetch("/__test__/results", { method: "POST", body: JSON.stringify({ userAgent: navigator.userAgent, results }) });
