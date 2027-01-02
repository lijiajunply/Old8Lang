// 主线程一侧的运行控制：管理 Worker 的生命周期、超时和输出上限，不涉及界面。

export const State = Object.freeze({
  loading: "loading",
  ready: "ready",
  running: "running",
  interactive: "interactive",
  loadFailed: "load-failed",
});

/** 一次运行结束的方式。只有 done 带有 result。 */
export const Ending = Object.freeze({
  done: "done",
  stopped: "stopped",
  timeout: "timeout",
  outputLimit: "output-limit",
  crashed: "crashed",
});

export const defaultLimits = Object.freeze({
  loadMilliseconds: 20_000,
  runMilliseconds: 30_000,
  outputCharacters: 1024 * 1024,
});

export class PlaygroundSession {
  #worker = null;
  #timer = 0;
  #stopTimer = 0;
  #stopping = false;
  #runId = 0;
  #outputLength = 0;
  #guiWindows = new Set();
  #handlers;
  #limits;
  #workerUrl;

  /** @type {string} 当前状态，取值见 State。 */
  state = State.loading;

  /**
   * @param {object} handlers
   * @param {(state: string, detail?: string) => void} [handlers.onState]
   * @param {(keywords: {reserved: string[], contextual: string[]}) => void} [handlers.onKeywords]
   * @param {(text: string) => void} [handlers.onOutput]
   * @param {(ending: {kind: string, result?: object, message?: string}) => void} [handlers.onEnd]
   * @param {(frame: object) => void} [handlers.onGuiFrame]
   */
  constructor(handlers = {}, { limits = {}, workerUrl = new URL("./worker.js", import.meta.url) } = {}) {
    this.#handlers = handlers;
    this.#limits = { ...defaultLimits, ...limits };
    this.#workerUrl = workerUrl;
    this.#start();
  }

  /** 仅在就绪时可用，返回是否已开始运行。 */
  run(source, input = "") {
    if (this.state !== State.ready) return false;
    this.#runId++;
    this.#outputLength = 0;
    this.#guiWindows.clear();
    this.#stopping = false;
    clearTimeout(this.#stopTimer);
    this.#setState(State.running);
    this.#timer = setTimeout(() => this.#abort({ kind: Ending.timeout }), this.#limits.runMilliseconds);
    this.#worker.postMessage({ type: "run", id: this.#runId, source, input });
    return true;
  }

  /** 交互态时把界面事件转给 Worker 的托管 GUI 会话。 */
  sendGuiEvent(frame) {
    if (this.state !== State.interactive || this.#stopping) return false;
    this.#worker?.postMessage({ type: "gui-event", id: this.#runId, frame });
    return true;
  }

  stop() {
    if (this.state === State.running) {
      this.#abort({ kind: Ending.stopped });
    } else if (this.state === State.interactive && !this.#stopping) {
      // 先请 Worker 优雅取消（关闭 GUI 会话并让出执行权），1 秒不响应再终止 Worker。
      this.#stopping = true;
      this.#worker?.postMessage({ type: "gui-stop", id: this.#runId });
      this.#stopTimer = setTimeout(() => {
        if (this.state !== State.interactive) return;
        this.#stopping = false;
        this.#abort({ kind: Ending.stopped });
      }, 1000);
    }
  }

  /** 加载失败后重试。 */
  retry() {
    if (this.state === State.loadFailed) this.#start();
  }

  dispose() {
    this.#discardWorker();
  }

  #start() {
    this.#discardWorker();
    this.#guiWindows.clear();
    const worker = new Worker(this.#workerUrl, { type: "module" });
    this.#worker = worker;
    // 已终止的 Worker 可能还有排队的消息，一律忽略。
    worker.onmessage = ({ data }) => {
      if (worker === this.#worker) this.#receive(data);
    };
    worker.onerror = (event) => {
      event.preventDefault();
      if (worker !== this.#worker) return;
      const message = event.message || "无法加载运行环境";
      if (this.state === State.loading) this.#loadFailed(message);
      else if (this.state === State.running || this.state === State.interactive) this.#abort({ kind: Ending.crashed, message });
      // 空闲就绪时 Worker 崩溃只静默重建，不覆盖上一次完成的结论。
      else this.#start();
    };
    this.#timer = setTimeout(() => this.#loadFailed("加载超时"), this.#limits.loadMilliseconds);
    this.#setState(State.loading);
  }

  #receive(data) {
    if (data.type === "ready") {
      clearTimeout(this.#timer);
      this.#handlers.onKeywords?.(data.keywords);
      this.#setState(State.ready);
    } else if (data.type === "load-failed") {
      this.#loadFailed(data.message);
    } else if ((this.state !== State.running && this.state !== State.interactive) || data.id !== this.#runId) {
      // 运行之外的崩溃同样让 Worker 不可用。
      if (data.type === "crashed") this.#start();
    } else if (data.type === "output") {
      this.#output(data.text);
    } else if (data.type === "gui-frame") {
      if (this.#stopping) return;
      this.#trackGuiFrame(data.frame);
      this.#handlers.onGuiFrame?.(data.frame);
    } else if (data.type === "stopped") {
      clearTimeout(this.#timer);
      clearTimeout(this.#stopTimer);
      this.#stopping = false;
      this.#guiWindows.clear();
      this.#setState(State.ready);
      this.#handlers.onEnd?.({ kind: Ending.stopped });
    } else if (data.type === "done") {
      clearTimeout(this.#timer);
      clearTimeout(this.#stopTimer);
      const wasStopping = this.#stopping;
      this.#stopping = false;
      this.#guiWindows.clear();
      if (data.result.recursionLimitReached) this.#start();
      else this.#setState(State.ready);
      if (wasStopping) this.#handlers.onEnd?.({ kind: Ending.stopped });
      else this.#handlers.onEnd?.({ kind: Ending.done, result: data.result });
    } else if (data.type === "crashed") {
      this.#abort({ kind: Ending.crashed, message: data.message });
    }
  }

  #trackGuiFrame(frame) {
    if (!frame || typeof frame !== "object" || typeof frame.windowId !== "string") return;
    if (frame.type === "mount") {
      this.#guiWindows.add(frame.windowId);
      if (this.state === State.running) {
        // 窗口挂载后脚本在等待 GUI 交互，暂停 30 秒硬杀计时器。
        clearTimeout(this.#timer);
        this.#setState(State.interactive);
      }
    } else if (frame.type === "close") {
      this.#guiWindows.delete(frame.windowId);
      if (this.#guiWindows.size === 0 && this.state === State.interactive) {
        // 窗口全部关闭后脚本继续执行，恢复运行超时计时。
        clearTimeout(this.#timer);
        this.#timer = setTimeout(() => this.#abort({ kind: Ending.timeout }), this.#limits.runMilliseconds);
        this.#setState(State.running);
      }
    }
  }

  #output(text) {
    const remaining = this.#limits.outputCharacters - this.#outputLength;
    this.#outputLength += text.length;
    this.#handlers.onOutput?.(text.length > remaining ? text.slice(0, remaining) : text);
    if (text.length > remaining) this.#abort({ kind: Ending.outputLimit });
  }

  #abort(ending) {
    clearTimeout(this.#stopTimer);
    this.#stopping = false;
    this.#guiWindows.clear();
    this.#start();
    this.#handlers.onEnd?.(ending);
  }

  #loadFailed(message) {
    this.#discardWorker();
    this.#setState(State.loadFailed, message);
  }

  #discardWorker() {
    clearTimeout(this.#timer);
    clearTimeout(this.#stopTimer);
    this.#worker?.terminate();
    this.#worker = null;
  }

  #setState(state, detail) {
    this.state = state;
    this.#handlers.onState?.(state, detail);
  }
}
