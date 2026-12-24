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

async function test(name, body) {
  const started = performance.now();
  let error = null;
  let note;
  try {
    note = await body();
  } catch (failure) {
    error = String(failure?.stack ?? failure);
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

await test("深递归使运行时崩溃后自动恢复", async () => {
  const { kind, result } = await main.run("func f(n) { return f(n + 1) + 1 }\nPrintLine(f(0))");
  const recovered = kind === Ending.crashed || result?.diagnostics?.[0]?.code === "RECURSION_ERROR";
  check(recovered, `结束方式 ${kind} ${JSON.stringify(result)}`);
  await main.run('PrintLine("alive")');
  equal(main.output, "alive\n", "之后仍可运行");
  return kind;
});

await test("超时后停止", async () => {
  const driver = new Driver({ runMilliseconds: 500 });
  equal((await driver.run("while true { x <- 1 }")).kind, Ending.timeout, "结束方式");
  equal((await driver.run("PrintLine(3)")).kind, Ending.done, "之后仍可运行");
  driver.session.dispose();
});

await test("加载超时后可重试", async () => {
  const driver = new Driver({ loadMilliseconds: 1 });
  equal(await driver.until(State.loadFailed), "加载超时", "失败原因");
  driver.session.dispose();
});

for (const pattern of ["dotnet.js", "dotnet.native", "Old8Lang.Runtime", "worker.js"]) {
  await test(`加载失败可重试：${pattern}`, async () => {
    await fetch(`/__test__/fail?pattern=${encodeURIComponent(pattern)}`);
    const driver = new Driver();
    const message = await driver.until(State.loadFailed);
    await fetch("/__test__/fail?pattern=");
    check(message.length > 0, "缺少失败原因");
    driver.session.retry();
    equal((await driver.run("PrintLine(4)")).kind, Ending.done, "重试后可运行");
    driver.session.dispose();
    return message.slice(0, 120);
  });
}

await testPage({ test, check, equal, sleep });

for (const [name, source] of (await (await fetch("/__test__/probes.json")).json())) {
  await test(`探测 ${name}`, async () => {
    const { kind, result, message } = await main.run(source);
    return JSON.stringify({ kind, status: result?.status, output: main.output.slice(0, 200), diagnostics: result?.diagnostics, message });
  });
}

await fetch("/__test__/results", { method: "POST", body: JSON.stringify({ userAgent: navigator.userAgent, results }) });
