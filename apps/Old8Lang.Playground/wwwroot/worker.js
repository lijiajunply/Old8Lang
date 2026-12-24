// 在 Web Worker 中承载 .NET 运行时。VM 执行会占住线程，停止由主线程终止 Worker 实现。
//
// 收到：{ type: "run", id, source, input }
// 发出：{ type: "ready", keywords }
//       { type: "load-failed", message }
//       { type: "output", id, text }
//       { type: "done", id, result }
//       { type: "crashed", id, message }

let ready = false;
let currentRun = null;

const describe = (reason) => String(reason?.message ?? reason);

function fail(reason) {
  if (ready) postMessage({ type: "crashed", id: currentRun, message: describe(reason) });
  else postMessage({ type: "load-failed", message: describe(reason) });
}

// 运行时内部的文件请求失败只表现为未处理的 Promise 拒绝，不会触发主线程的 onerror。
self.addEventListener("unhandledrejection", (event) => {
  event.preventDefault();
  fail(event.reason);
});

async function load() {
  const { dotnet } = await import("./_framework/dotnet.js");
  const runtime = await dotnet.create();
  runtime.setModuleImports("playground-worker", {
    postOutput: (text) => postMessage({ type: "output", id: currentRun, text }),
  });
  const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
  return exports.Old8Lang.Playground.PlaygroundExports;
}

try {
  const program = await load();
  const keywords = JSON.parse(program.Keywords());
  self.addEventListener("message", ({ data }) => {
    if (data.type !== "run") return;
    currentRun = data.id;
    try {
      const result = JSON.parse(program.Run(data.source, data.input));
      postMessage({ type: "done", id: data.id, result });
    } catch (error) {
      // 只有运行时自身崩溃（例如栈耗尽）才会走到这里，语言错误都在 result 中。
      fail(error);
    }
  });
  ready = true;
  postMessage({ type: "ready", keywords });
} catch (error) {
  fail(error);
}
