// 在 Web Worker 中承载 .NET 运行时。真异步执行期间由事件循环驱动，停止先请求优雅取消，
// 无响应时由主线程终止 Worker。
//
// 收到：{ type: "run", id, source, input }
//       { type: "gui-event", id, frame }
//       { type: "gui-stop", id }
// 发出：{ type: "ready", keywords }
//       { type: "load-failed", message }
//       { type: "output", id, text }
//       { type: "gui-frame", id, frame }
//       { type: "done", id, result }
//       { type: "stopped", id }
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
    postGuiFrame: (frameJson) => postMessage({ type: "gui-frame", id: currentRun, frame: JSON.parse(frameJson) }),
  });
  const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
  return exports.Old8Lang.Playground.PlaygroundExports;
}

try {
  const program = await load();
  const keywords = JSON.parse(program.Keywords());
  let stopRequested = false;
  self.addEventListener("message", async ({ data }) => {
    if (data.type === "gui-event") {
      if (data.id !== currentRun) return;
      try {
        program.DeliverGuiEvent(JSON.stringify(data.frame));
      } catch {
        // 畸形帧忽略；托管桌面自身校验失败不终止运行。
      }
      return;
    }
    if (data.type === "gui-stop") {
      if (data.id !== currentRun) return;
      stopRequested = true;
      program.Stop();
      return;
    }
    if (data.type !== "run") return;
    currentRun = data.id;
    stopRequested = false;
    try {
      const result = JSON.parse(await program.RunAsync(data.source, data.input));
      if (stopRequested) postMessage({ type: "stopped", id: data.id });
      else postMessage({ type: "done", id: data.id, result });
    } catch (error) {
      // 只有运行时自身崩溃（例如栈耗尽）才会走到这里，语言错误都在 result 中。
      fail(error);
    } finally {
      if (currentRun === data.id) currentRun = null;
    }
  });
  ready = true;
  postMessage({ type: "ready", keywords });
} catch (error) {
  fail(error);
}
