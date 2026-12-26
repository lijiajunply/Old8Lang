#!/usr/bin/env python3
"""在真实浏览器中测试已发布的 Playground。

用法：
  python3 tools/publish_playground.py
  python3 tests/Tools/playground_browser_test.py [--site 目录] [--chrome 路径] [--probe 文件.old8 ...]

启动本地静态服务，用无头 Chrome 打开 playground/harness.html，由页面驱动发布产物并回传结果。
只依赖 Python 标准库与本机 Chrome。退出码：0 全部通过；1 有失败；2 环境或基础设施错误。
"""
from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlparse

REPO = Path(__file__).resolve().parents[2]
HARNESS = Path(__file__).resolve().parent / "playground"
CORPUS = REPO / "tests" / "TestFiles" / "Conformance"
DEFAULT_SITE = REPO / "tests" / "artifacts" / "playground" / "wwwroot"
CHROME_CANDIDATES = (
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    "google-chrome", "google-chrome-stable", "chromium", "chromium-browser", "chrome",
)
CONTENT_TYPES = {
    ".html": "text/html; charset=utf-8", ".js": "text/javascript; charset=utf-8", ".css": "text/css; charset=utf-8",
    ".json": "application/json", ".wasm": "application/wasm",
}


def load_catalog() -> dict:
    return json.loads((REPO / "tests/Catalog/playground-corpus.json").read_text(encoding="utf-8"))


def load_corpus() -> list[dict]:
    """筛选规则与 PlaygroundCorpusTests 一致：支持 VM、期望成功、不依赖文件或环境、与 GUI/WebAPI 无关。"""
    rejected = set(load_catalog()["rejected"])
    selected = []
    for entry in json.loads((CORPUS / "manifest.json").read_text(encoding="utf-8"))["entries"]:
        name, expectation = entry["file"], entry["expectation"]
        if (expectation["kind"] != "success" or "Vm" not in entry["modes"] or entry.get("resources")
                or entry.get("environmentDependencies") or name.startswith(("gui/", "webapi/"))):
            continue
        # newline="" 保留 CRLF 语料的原始换行。
        with open(CORPUS / name, encoding="utf-8", newline="") as file:
            source = file.read()
        selected.append({"file": name, "source": source, "stdout": expectation["stdout"], "rejected": name in rejected})
    return selected


class Site(ThreadingHTTPServer):
    # 首次加载会同时请求上百个文件，默认的连接队列 5 会造成偶发失败。
    request_queue_size = 256
    daemon_threads = True

    def __init__(self, root: Path, probes: list[list[str]]):
        super().__init__(("127.0.0.1", 0), Handler)
        self.root = root.resolve()
        self.fail_pattern = ""
        self.index_scenario = ""
        self.results: dict | None = None
        self.finished = threading.Event()
        self.documents = {
            "/__test__/corpus.json": json.dumps(load_corpus()).encode(),
            "/__test__/modules.json": json.dumps(load_catalog()["modules"]).encode(),
            "/__test__/examples.json": json.dumps(load_catalog()["examples"]).encode(),
            "/__test__/probes.json": json.dumps(probes).encode(),
        }

    def handle_error(self, request: object, client_address: object) -> None:
        # 终止加载中的 Worker 会中断它的请求，属于预期；其他错误照常打印。
        if not isinstance(sys.exception(), ConnectionError):
            super().handle_error(request, client_address)


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    server: Site

    def log_message(self, format: str, *args: object) -> None:
        pass

    def reply(self, status: int, body: bytes = b"", content_type: str = "text/plain") -> None:
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self) -> None:
        url = urlparse(self.path)
        if url.path == "/__test__/fail":
            self.server.fail_pattern = parse_qs(url.query).get("pattern", [""])[0]
            return self.reply(204)
        if url.path == "/__test__/index-scenario":
            self.server.index_scenario = parse_qs(url.query).get("value", [""])[0]
            return self.reply(204)
        if document := self.server.documents.get(url.path):
            return self.reply(200, document, "application/json")
        if self.server.fail_pattern and self.server.fail_pattern in url.path:
            return self.reply(503)
        if url.path == "/examples/index.json":
            scenario = self.server.index_scenario
            if scenario == "503":
                return self.reply(503)
            if scenario == "malformed":
                return self.reply(200, b"{not json", "application/json")
            if scenario == "object":
                return self.reply(200, b'{"file":"hello.old8","title":"x"}', "application/json")
            if scenario == "empty":
                return self.reply(200, b"[]", "application/json")
            if scenario == "invalid-entry":
                return self.reply(200, b'[{"file":3,"title":"x"}]', "application/json")
            if scenario == "slow":
                time.sleep(0.5)

        base, relative = self.server.root, url.path.lstrip("/") or "index.html"
        if url.path.startswith("/__test__/"):
            base, relative = HARNESS, url.path.removeprefix("/__test__/")
        file = (base / relative).resolve()
        if not file.is_relative_to(base) or not file.is_file():
            return self.reply(404)
        self.reply(200, file.read_bytes(), CONTENT_TYPES.get(file.suffix, "application/octet-stream"))

    def do_POST(self) -> None:
        body = self.rfile.read(int(self.headers["Content-Length"]))
        self.reply(204)
        if urlparse(self.path).path == "/__test__/results":
            self.server.results = json.loads(body)
            self.server.finished.set()


def find_chrome(explicit: str | None) -> str | None:
    for candidate in (explicit,) if explicit else CHROME_CANDIDATES:
        if found := shutil.which(candidate) or (candidate if Path(candidate).is_file() else None):
            return found
    return None


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--site", type=Path, default=DEFAULT_SITE, help="发布产物的 wwwroot 目录")
    parser.add_argument("--chrome", help="Chrome 可执行文件")
    parser.add_argument("--timeout", type=int, default=180, help="整体超时秒数")
    parser.add_argument("--probe", type=Path, nargs="*", default=[], help="额外运行并打印结果的 .old8 文件，不计入通过与否")
    args = parser.parse_args()

    if not (args.site / "_framework").is_dir():
        print(f"找不到发布产物: {args.site}，请先运行 python3 tools/publish_playground.py", file=sys.stderr)
        return 2
    chrome = find_chrome(args.chrome)
    if chrome is None:
        print("找不到 Chrome，请用 --chrome 指定路径", file=sys.stderr)
        return 2

    site = Site(args.site, [[file.name, file.read_text(encoding="utf-8")] for file in args.probe])
    threading.Thread(target=site.serve_forever, daemon=True).start()
    with tempfile.TemporaryDirectory(prefix="o8-playground-", ignore_cleanup_errors=True) as profile:
        command = [chrome, "--headless=new", f"--user-data-dir={profile}", "--no-first-run", "--disable-extensions",
                   f"http://127.0.0.1:{site.server_port}/__test__/harness.html"]
        if hasattr(os, "geteuid") and os.geteuid() == 0:
            command.insert(1, "--no-sandbox")
        browser = subprocess.Popen(command, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        try:
            finished = site.finished.wait(args.timeout)
        finally:
            browser.terminate()
            try:
                browser.wait(10)
            except subprocess.TimeoutExpired:
                browser.kill()
                browser.wait(10)
            site.shutdown()
            site.server_close()

    if not finished or site.results is None:
        print(f"浏览器在 {args.timeout} 秒内没有返回结果", file=sys.stderr)
        return 2

    results = site.results["results"]
    failures = [result for result in results if result["error"]]
    print(site.results["userAgent"])
    for result in results:
        if result["error"] or result.get("note"):
            print(f"{'FAIL' if result['error'] else 'ok  '} {result['name']} ({result['milliseconds']} ms) {result['error'] or result['note']}")
    print(f"通过 {len(results) - len(failures)}/{len(results)}")
    return 1 if failures or not results else 0


if __name__ == "__main__":
    raise SystemExit(main())
