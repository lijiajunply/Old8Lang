#!/usr/bin/env python3
"""为一次 runId 准备显式请求的环境服务并写入 ownership 清单。

只启动本轮 Compose project；不修改共享服务、不安装系统依赖、不写入秘密。
"""
from __future__ import annotations

import argparse
import json
import os
import shutil
import socket
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
CATALOG = REPO / "tests" / "Catalog" / "environment-contracts.json"
ARTIFACTS = REPO / "tests" / "artifacts" / "environment"


def probe(host: str, port: int, timeout: float = 3.0) -> bool:
    try:
        with socket.create_connection((host, port), timeout=timeout):
            return True
    except OSError:
        return False


RESOLVED: dict[str, str] = {}

PYTHON_PYDLL_SCRIPT = r"""
import os, sys, sysconfig

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
libdir = sysconfig.get_config_var("LIBDIR") or ""
version = "%d%d" % sys.version_info[:2]
candidates = []
for key in ("INSTSONAME", "LDLIBRARY"):
    name = sysconfig.get_config_var(key)
    if name:
        candidates.append(os.path.join(libdir, name))
        candidates.append(os.path.join(sys.base_prefix or "", "lib", name))
        candidates.append(os.path.join(sys.prefix or "", "lib", name))
for base in (sys.base_prefix or "", sys.prefix or ""):
    if not base:
        continue
    candidates.extend([
        os.path.join(base, "Python"),
        os.path.join(base, "lib", "libpython%s.dylib" % version),
        os.path.join(base, "lib", "libpython%s.so" % version),
        os.path.join(base, "python%s.dll" % version),
        os.path.join(base, "python3.dll"),
    ])
for candidate in candidates:
    if os.path.isfile(candidate):
        print(os.path.realpath(candidate))
        break
"""


def check_python() -> str | None:
    override = os.environ.get("PYTHONNET_PYDLL", "")
    if override:
        if Path(override).is_file():
            RESOLVED["pythonPydll"] = os.path.realpath(override)
            return None
        return f"PYTHONNET_PYDLL 指向的文件不存在: {override}"
    executable = shutil.which("python3") or shutil.which("python")
    if executable is None:
        return "未找到 python3/python，无法满足 pythonnet 依赖。"
    completed = subprocess.run(
        [executable, "-c", "import sys; raise SystemExit(0 if sys.version_info >= (3, 7) else 1)"],
        capture_output=True,
    )
    if completed.returncode != 0:
        return f"{executable} 不是可用的 Python 3.7+ 解释器。"
    discovered = subprocess.run(
        [executable, "-c", PYTHON_PYDLL_SCRIPT],
        capture_output=True,
        text=True,
    )
    pydll = discovered.stdout.strip()
    if discovered.returncode != 0 or not pydll or not Path(pydll).is_file():
        return f"{executable} 未找到 pythonnet 所需的 libpython 共享库。"
    RESOLVED["pythonPydll"] = pydll
    return None


def check_native() -> str | None:
    if shutil.which("cc") or shutil.which("clang") or shutil.which("gcc"):
        return None
    return "未找到 C 编译器（cc/clang/gcc），无法满足 native 依赖。"


def check_console() -> str | None:
    if os.name == "nt":
        return "console（TTY 交互）服务当前仅在 Unix 系平台提供。"
    try:
        descriptor = os.open("/dev/tty", os.O_RDWR)
    except OSError:
        return "当前进程没有可用控制终端（/dev/tty），无法满足 tty 依赖。"
    os.close(descriptor)
    return None


LOCAL_CHECKS = {
    "python": check_python,
    "native": check_native,
    "console": check_console,
}

PLATFORM_IDS = {"darwin": "darwin", "linux": "linux", "win32": "windows"}


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--services", required=True)
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--compose-file", default=str(REPO / "tests" / "Environment" / "compose.yaml"))
    args = parser.parse_args()

    catalog = json.loads(CATALOG.read_text(encoding="utf-8"))["services"]
    requested = [s.strip() for s in args.services.split(",") if s.strip()]
    unknown = [s for s in requested if s not in catalog]
    if unknown:
        print(f"未知环境服务: {', '.join(unknown)}", file=sys.stderr)
        return 3

    compose_services = [catalog[s]["composeService"] for s in requested if "composeService" in catalog[s]]
    missing_compose = [s for s in requested if "composeService" in catalog[s]] and shutil.which("docker") is None
    if missing_compose:
        print("请求的容器服务需要 docker；本机未安装，请先安装或改用已有服务入口。", file=sys.stderr)
        return 3

    for service in requested:
        platforms = catalog[service].get("platforms")
        platform_id = PLATFORM_IDS.get(sys.platform, sys.platform)
        if platforms and platform_id not in platforms:
            print(f"{service} 不在当前平台支持范围（声明: {', '.join(platforms)}；实际: {platform_id}）。",
                  file=sys.stderr)
            return 3
        check = LOCAL_CHECKS.get(service)
        if check is not None:
            problem = check()
            if problem:
                print(problem, file=sys.stderr)
                return 3

    project = "o8test-" + "".join(ch if ch.isalnum() else "-" for ch in args.run_id.lower()).strip("-")[:48]
    output = ARTIFACTS / args.run_id
    output.mkdir(parents=True, exist_ok=True)

    if compose_services:
        environment = {**os.environ, "COMPOSE_PROJECT_NAME": project,
                       "O8TEST_MQTT_PORT": "18830", "O8TEST_MYSQL_PORT": "13306", "O8TEST_PG_PORT": "15432"}
        completed = subprocess.run(
            ["docker", "compose", "-f", args.compose_file, "up", "-d", "--wait", *compose_services],
            env=environment,
        )
        if completed.returncode != 0:
            print("Compose 启动或健康检查失败。", file=sys.stderr)
            return 3

    ports = {"mqtt": 18830, "mysql": 13306, "postgres": 15432}
    endpoints = {}
    for service in requested:
        contract = catalog[service]
        if "hostPort" in contract:
            if not probe("127.0.0.1", ports[service]):
                print(f"{service} 端口 {ports[service]} 探测失败。", file=sys.stderr)
                return 3
            endpoints[service] = {"host": "127.0.0.1", "port": ports[service], "probe": contract["probe"]}
        else:
            endpoints[service] = {"host": "local", "probe": contract["probe"]}

    plan = {
        "schemaVersion": 1,
        "runId": args.run_id,
        "platform": PLATFORM_IDS.get(sys.platform, sys.platform),
        "createdAt": datetime.now(timezone.utc).isoformat(),
        "ownership": {
            "composeProject": project if compose_services else None,
            "composeFile": args.compose_file if compose_services else None,
            "services": compose_services,
        },
        "requested": requested,
        "endpoints": endpoints,
        "resources": dict(RESOLVED),
    }
    (output / "env.json").write_text(json.dumps(plan, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(plan, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
