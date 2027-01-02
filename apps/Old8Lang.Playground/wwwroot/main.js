import { createEditor } from "./editor.js";
import { Ending, PlaygroundSession, State } from "./session.js";
import { decodeShare, encodeShare } from "./share.js";

// 模块代码开始执行后，启动期脚本错误监听不再介入，异步载入示例期间的错误由本文件处理。
document.documentElement.dataset.moduleLoaded = "true";

const element = (id) => document.getElementById(id);
const [run, status, output, diagnostics, input, notice, examples, guiPreview, guiRoot] =
  ["run", "status", "output", "diagnostics", "input", "notice", "examples", "gui-preview", "gui-root"].map(element);

let guiRenderer = null;

function resetGuiPreview() {
  guiRenderer = window.O8GuiDom?.createRenderer(guiRoot, (frame) => session.sendGuiEvent(frame)) ?? null;
  guiRoot.replaceChildren();
  guiPreview.hidden = true;
}

function showGuiFrame(frame) {
  if (runSource === null) return;
  if (!guiRenderer) resetGuiPreview();
  guiRenderer?.apply(frame);
  if (frame?.type === "mount" || frame?.type === "error") guiPreview.hidden = false;
  else if (frame?.type === "close" && guiRenderer?.windowsCount() === 0 && !guiRenderer?.hasErrors()) {
    guiPreview.hidden = true;
  }
}

const endingText = {
  [Ending.stopped]: "已停止",
  [Ending.timeout]: "运行超过 30 秒，已自动停止",
  [Ending.outputLimit]: "输出超过 1 MB，已停止",
  [Ending.crashed]: "运行环境崩溃并已重启，常见原因是递归过深或内存耗尽",
};
const resultText = { Succeeded: "运行完成", Rejected: "未运行", Failed: "运行出错" };

// 上次运行的结论在环境重建期间仍要保留，不能被“正在加载”覆盖。
let lastEnding = "";
// 当前输出所属的那次运行的代码快照。载入另一份代码后为 null，旧运行的输出和结论一律丢弃。
let runSource = null;

const session = new PlaygroundSession({
  onKeywords: (keywords) => editor.setKeywords(keywords),
  onState: showState,
  onOutput: queueOutput,
  onEnd: showEnding,
  onGuiFrame: showGuiFrame,
});

const editor = createEditor(element("editor"), { onRun: start, onChange: () => showDiagnostics([]) });

function showState(state, detail) {
  const running = state === State.running || state === State.interactive;
  run.textContent = running ? "停止" : "运行";
  run.classList.toggle("stop", running);
  run.disabled = state === State.loading || state === State.loadFailed;
  element("retry").hidden = state !== State.loadFailed;
  status.textContent = {
    [State.loading]: "正在加载运行环境…",
    [State.ready]: lastEnding || "就绪",
    [State.running]: "正在运行…",
    [State.interactive]: "预览中…",
    [State.loadFailed]: `运行环境加载失败：${detail}`,
  }[state];
}

function showEnding({ kind, result }) {
  if (runSource === null) return;
  guiPreview.hidden = true;
  // 后台页面可能暂停动画帧，结束时同步显示最后一批输出。
  if (pending) flushOutput();
  // 运行期间代码可能被修改，此时错误的行列号对不上编辑器中的内容。
  const edited = editor.text !== runSource;
  lastEnding = kind === Ending.done
    ? `${resultText[result.status]}，${Math.max(1, Math.round(result.elapsedMilliseconds))} 毫秒`
    : endingText[kind];
  if (edited) lastEnding += "（代码已修改，结果来自修改前）";
  status.textContent = lastEnding;
  if (result) showDiagnostics(result.diagnostics, edited);
}

function start() {
  if (session.state !== State.ready) return;
  resetGuiPreview();
  clearOutput();
  lastEnding = "";
  runSource = editor.text;
  session.run(runSource, input.value);
}

// 输出一律作为纯文本插入。同一帧内的多次输出合并，避免大量输出时反复排版。
let pending = "";

function queueOutput(text) {
  if (runSource === null) return;
  if (!pending) requestAnimationFrame(flushOutput);
  pending += text;
}

function flushOutput() {
  if (!pending) return;
  const follow = output.scrollHeight - output.scrollTop - output.clientHeight < 40;
  output.append(pending);
  pending = "";
  if (follow) output.scrollTop = output.scrollHeight;
}

function clearOutput() {
  pending = "";
  output.textContent = "";
  showDiagnostics([]);
}

/** outdated 表示位置属于修改前的代码：只列出说明，不在编辑器中标注或定位。 */
function showDiagnostics(items, outdated = false) {
  editor.showDiagnostics(outdated ? [] : items);
  diagnostics.replaceChildren(...items.map((item) => {
    const entry = document.createElement("li");
    entry.className = item.severity.toLowerCase();
    const button = document.createElement("button");
    button.type = "button";
    // 列号从 0 开始，显示时与命令行一致从 1 开始。
    const position = item.line > 0 ? `第 ${item.line} 行，第 ${item.column + 1} 列` : "位置未知";
    button.append(item.message);
    const detail = document.createElement("small");
    detail.textContent = [position, item.code, item.suggestion].filter(Boolean).join(" · ");
    button.append(detail);
    button.disabled = outdated;
    button.onclick = () => editor.reveal(item);
    entry.append(button);
    return entry;
  }));
}

function notify(message = "") {
  notice.textContent = message;
  notice.hidden = !message;
}

/** 换成另一份代码。正在进行的运行属于旧代码，先解除关联再停止，避免它的输出和结论混进来。 */
function replaceProgram({ source, programInput = "", example = "" }) {
  runSource = null;
  lastEnding = "";
  session.stop();
  resetGuiPreview();
  editor.text = source;
  input.value = programInput;
  examples.value = example;
  clearOutput();
  if (session.state !== State.loadFailed) showState(session.state);
}

let latestLoad = 0;

/**
 * 读取并载入代码。读取期间又开始了新的载入时，以最后一次为准，旧的结果和错误都忽略。
 * read 返回 null 表示没有可载入的代码，此时返回 false。
 */
async function loadProgram(read) {
  const current = ++latestLoad;
  let program = null;
  try {
    program = await read();
  } catch (error) {
    if (current === latestLoad) throw error;
  }
  if (current !== latestLoad) return true;
  if (program) replaceProgram(program);
  return program !== null;
}

const openExample = (index) => loadProgram(async () => {
  const { file, input: programInput } = catalog[index];
  const response = await fetch(`./examples/${file}`);
  if (!response.ok) throw new Error(`示例加载失败（${response.status}）`);
  return { source: await response.text(), programInput, example: String(index) };
});

async function share() {
  let hash;
  try {
    hash = await encodeShare(editor.text);
  } catch (error) {
    // 覆盖上一次的“已复制”，以免误以为这次也成功了。
    status.textContent = "未生成分享链接";
    throw error;
  }
  history.replaceState(null, "", hash);
  try {
    await navigator.clipboard.writeText(location.href);
    status.textContent = "分享链接已复制";
  } catch {
    status.textContent = "分享链接已写入地址栏，请手动复制";
  }
}

/** 打开分享链接只载入代码，绝不自动运行。 */
const openShare = () => loadProgram(async () => {
  const source = await decodeShare(location.hash);
  return source === null ? null : { source };
});

/** 执行一个可能失败的界面操作，失败时显示原因。 */
async function attempt(action, clearNotice = true) {
  if (clearNotice) notify();
  try {
    return await action();
  } catch (error) {
    notify(error.message);
    return false;
  }
}

run.onclick = () => (session.state === State.running || session.state === State.interactive ? session.stop() : start());
element("retry").onclick = () => session.retry();
element("clear").onclick = clearOutput;
element("share").onclick = () => attempt(share);
window.addEventListener("hashchange", () => attempt(openShare));

async function loadCatalog() {
  const response = await fetch("./examples/index.json");
  if (!response.ok) throw new Error(`示例目录加载失败（${response.status}）`);
  let items;
  try {
    items = await response.json();
  } catch {
    throw new Error("示例目录格式无效");
  }
  if (!Array.isArray(items)) throw new Error("示例目录格式无效");
  if (items.length === 0) {
    notify("示例目录为空");
    return [];
  }
  return items.map((item, index) => {
    const valid = item !== null && typeof item === "object" && !Array.isArray(item) &&
      typeof item.file === "string" && /^[A-Za-z0-9][A-Za-z0-9._-]*\.old8$/.test(item.file) &&
      typeof item.title === "string" && item.title.trim() !== "" &&
      (item.input === undefined || typeof item.input === "string");
    if (!valid) throw new Error(`示例目录第 ${index + 1} 项无效`);
    return { file: item.file, title: item.title, input: item.input ?? "" };
  });
}

// 示例目录失败只提示原因，不阻塞核心编辑与运行；环境就绪后即可运行代码。
const catalog = await attempt(loadCatalog) || [];
examples.append(...catalog.map(({ title }, index) => new Option(title, String(index))));
examples.onchange = () => attempt(() => openExample(Number(examples.value)));

if (!(await attempt(openShare, notice.hidden)) && !editor.text && catalog.length > 0 && notice.hidden) {
  await attempt(() => openExample(0));
}
document.documentElement.dataset.started = "true";
