#!/usr/bin/env bash
# 共享文件契约套件 CLI 入口：解析 Old8Lang.App 并交给 run_conformance_tests.py。
set -u

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../../.." && pwd)"

if [ -n "${OLD8_APP_DLL:-}" ]; then
    APP_DLL="$OLD8_APP_DLL"
else
    APP_DLL=""
    for candidate in \
        "$REPO_ROOT/apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll" \
        "$REPO_ROOT/apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll"; do
        if [ -f "$candidate" ]; then
            APP_DLL="$candidate"
            break
        fi
    done
fi

if [ -z "$APP_DLL" ] || [ ! -f "$APP_DLL" ]; then
    echo "无法定位 Old8Lang.App.dll，请先执行 dotnet build Old8Lang.slnx（或设置 OLD8_APP_DLL）。" >&2
    exit 1
fi

exec python3 "$SCRIPT_DIR/run_conformance_tests.py" \
    --manifest "$SCRIPT_DIR/manifest.json" \
    --app "$APP_DLL" \
    --stage-vectors "$SCRIPT_DIR/stage-vectors.json" \
    --self-test
