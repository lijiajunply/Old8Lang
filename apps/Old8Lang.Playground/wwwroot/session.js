// 主线程一侧的运行控制：管理 Worker 的生命周期、超时和输出上限，不涉及界面。

export const State = Object.freeze({
  loading: "loading",
  ready: "ready",
  running: "running",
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
  #runId = 0;
  #outputLength = 0;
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
    this.#setState(State.running);
    this.#timer = setTimeout(() => this.#abort({ kind: Ending.timeout }), this.#limits.runMilliseconds);
    this.#worker.postMessage({ type: "run", id: this.#runId, source, input });
    return true;
  }

  stop() {
    if (this.state === State.running) this.#abort({ kind: Ending.stopped });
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
      else if (this.state === State.running) this.#abort({ kind: Ending.crashed, message });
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
    } else if (this.state !== State.running || data.id !== this.#runId) {
      // 运行之外的崩溃同样让 Worker 不可用。
      if (data.type === "crashed") this.#start();
    } else if (data.type === "output") {
      this.#output(data.text);
    } else if (data.type === "done") {
      clearTimeout(this.#timer);
      if (data.result.recursionLimitReached) this.#start();
      else this.#setState(State.ready);
      this.#handlers.onEnd?.({ kind: Ending.done, result: data.result });
    } else if (data.type === "crashed") {
      this.#abort({ kind: Ending.crashed, message: data.message });
    }
  }

  #output(text) {
    const remaining = this.#limits.outputCharacters - this.#outputLength;
    this.#outputLength += text.length;
    this.#handlers.onOutput?.(text.length > remaining ? text.slice(0, remaining) : text);
    if (text.length > remaining) this.#abort({ kind: Ending.outputLimit });
  }

  #abort(ending) {
    this.#start();
    this.#handlers.onEnd?.(ending);
  }

  #loadFailed(message) {
    this.#discardWorker();
    this.#setState(State.loadFailed, message);
  }

  #discardWorker() {
    clearTimeout(this.#timer);
    this.#worker?.terminate();
    this.#worker = null;
  }

  #setState(state, detail) {
    this.state = state;
    this.#handlers.onState?.(state, detail);
  }
}
