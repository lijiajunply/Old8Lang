"""云端验收的子进程隔离：环境白名单、libpython 识别与受控进程树清理。

POSIX 使用独立会话进程组；Windows 使用专属 Job Object（见 cloud_acceptance_windows.py）。
候选环境一律剔除 GITHUB_*、ACTIONS_*、token/secret 等通道。
"""
from __future__ import annotations

import os
import re
import secrets
import signal
import subprocess
import sys
import sysconfig
import threading
import time
from pathlib import Path

from cloud_acceptance_windows import WindowsProcessTree

# 候选进程只继承运行所需变量；GITHUB_*/ACTIONS_*（令牌、输出与环境命令文件）一律不传。
POSIX_CHILD_ENV_NAMES = frozenset({
    "PATH", "HOME", "USER", "LOGNAME", "SHELL", "LANG", "LANGUAGE", "TZ", "TMPDIR", "CI", "LD_LIBRARY_PATH",
    "PKG_CONFIG_PATH", "pythonLocation", "Python_ROOT_DIR", "Python3_ROOT_DIR", "RUNNER_OS", "RUNNER_ARCH",
})
CHILD_ENV_NAMES = POSIX_CHILD_ENV_NAMES  # 兼容既有导入
WINDOWS_CHILD_ENV_NAMES = (
    "PATH", "PATHEXT", "SystemRoot", "windir", "ComSpec", "TEMP", "TMP", "USERPROFILE",
    "APPDATA", "LOCALAPPDATA", "PROGRAMDATA", "ProgramFiles", "ProgramFiles(x86)", "CommonProgramFiles",
    "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "SystemDrive", "COMPUTERNAME", "USERDOMAIN", "USERNAME",
    "HOME", "USER", "LOGNAME", "SHELL", "LANG", "LANGUAGE", "TZ", "TMPDIR", "CI", "LD_LIBRARY_PATH",
    "PKG_CONFIG_PATH", "pythonLocation", "Python_ROOT_DIR", "Python3_ROOT_DIR", "RUNNER_OS", "RUNNER_ARCH",
    "PYTHONNET_PYDLL",
)
WINDOWS_REQUIRED_ENV = ("PATH", "SystemRoot", "ComSpec", "TEMP", "TMP", "USERPROFILE")
CHILD_ENV_PREFIXES = ("LC_", "DOTNET_", "NUGET_", "XDG_")
SENSITIVE_RE = re.compile(r"TOKEN|SECRET|PASSWORD|CREDENTIAL|API_?KEY", re.I)
FORBIDDEN_CHANNEL_RE = re.compile(r"^(?:GITHUB_|ACTIONS_)", re.I)


def safe_child_key(name: str) -> bool:
    return not (SENSITIVE_RE.search(name) or FORBIDDEN_CHANNEL_RE.match(name))


def child_environment(
    env: dict[str, str], *, role: str | None, profile: str, python_library_path: str | None = None,
) -> dict[str, str]:
    """构造候选子进程环境；profile 决定是否像 strict 一样注入 libpython。"""
    if profile == "strict":
        if role not in (None, "linux"):
            raise ValueError("strict 子进程只支持 Linux runner")
        kept = {
            key: value for key, value in env.items()
            if (key in POSIX_CHILD_ENV_NAMES or key.startswith(CHILD_ENV_PREFIXES)) and safe_child_key(key)
        }
        if not python_library_path:
            raise ValueError("strict 需要已发现的 libpython 动态库")
        kept.update(PYTHONDONTWRITEBYTECODE="1", PYTHONNET_PYDLL=python_library_path, GIT_TERMINAL_PROMPT="0")
        return kept
    if profile != "platform" or role not in ("linux", "windows", "macos"):
        raise ValueError(f"未知的验收档位或平台角色: {profile}/{role}")
    if role == "windows":
        source = {key.lower(): (key, value) for key, value in env.items() if safe_child_key(key)}
        kept: dict[str, str] = {}
        for canonical in WINDOWS_CHILD_ENV_NAMES:
            entry = source.get(canonical.lower())
            if entry is not None:
                kept[canonical] = entry[1]
        for key, value in env.items():
            lower = key.lower()
            if safe_child_key(key) and any(lower.startswith(prefix.lower()) for prefix in CHILD_ENV_PREFIXES):
                kept[key] = value
        missing = [name for name in WINDOWS_REQUIRED_ENV
                   if not any(key.lower() == name.lower() and value for key, value in kept.items())]
        if missing:
            raise ValueError("Windows 子进程缺少必需环境变量: " + ", ".join(missing))
        kept["PYTHONUTF8"] = "1"
    else:
        kept = {
            key: value for key, value in env.items()
            if (key in POSIX_CHILD_ENV_NAMES or key.startswith(CHILD_ENV_PREFIXES)) and safe_child_key(key)
        }
    if "PYTHONNET_PYDLL" in env and safe_child_key("PYTHONNET_PYDLL"):
        kept["PYTHONNET_PYDLL"] = env["PYTHONNET_PYDLL"]
    kept.update(PYTHONDONTWRITEBYTECODE="1", GIT_TERMINAL_PROMPT="0")
    return kept


def environment_probe(effective_env: dict[str, str]) -> dict[str, bool]:
    """按原门禁 DefaultEnvironmentProbe 的真实文件探测；不凭平台名假装可用。"""
    found = next((value for key, value in effective_env.items()
                  if key.upper() == "PYTHONNET_PYDLL" and value), "")
    return {"python_runtime": bool(found and Path(found).is_file())}


def _is_shared_library(name: str, platform_name: str) -> bool:
    lower = name.lower()
    if "python" not in lower:
        return False
    if platform_name.startswith("win"):
        return lower.endswith(".dll")
    if platform_name == "darwin":
        return lower.endswith(".dylib")
    if platform_name.startswith("linux"):
        return lower.endswith(".so") or ".so." in lower
    return lower.endswith((".so", ".dylib", ".dll")) or ".so." in lower


def find_python_library(
    platform_name: str | None = None,
    config: dict | None = None,
    base_prefix: str | None = None,
    executable: str | None = None,
    version_info: tuple[int, ...] | None = None,
) -> str | None:
    """跨平台查找 pythonnet 所需的动态库（Linux .so*、macOS .dylib、Windows .dll）。"""
    platform_name = platform_name or sys.platform
    config = config if config is not None else {k: v for k, v in sysconfig.get_config_vars().items() if v}
    base_prefix = base_prefix or sys.base_prefix
    executable = executable or sys.executable
    version = version_info or sys.version_info
    major, minor = int(version[0]), int(version[1])
    raw_names = [
        config.get("INSTSONAME"), config.get("LDLIBRARY"),
        f"libpython{major}.{minor}.dylib", f"libpython{major}.{minor}.so.1.0",
        f"libpython{major}.{minor}.so", f"libpython{major}.so.1.0", f"libpython{major}.so",
        f"python{major}{minor}.dll", f"python{major}.{minor}.dll",
    ]
    names = [str(name) for name in raw_names if name]
    libdir = str(config.get("LIBDIR") or "")
    directories = [
        libdir,
        os.path.join(libdir, str(config.get("MULTIARCH"))) if libdir and config.get("MULTIARCH") else "",
        os.path.join(base_prefix, "lib"),
        os.path.join(base_prefix, "DLLs"),
        base_prefix,
        os.path.join(os.path.dirname(executable), "lib"),
        os.path.dirname(executable),
        str(config.get("BINDIR") or ""),
        str(config.get("LIBPL") or ""),
        str(config.get("PYTHONFRAMEWORKPREFIX") or ""),
    ]
    unique_dirs = list(dict.fromkeys(path for path in directories if path))
    for directory in unique_dirs:
        for name in names:
            if not _is_shared_library(name, platform_name):
                continue
            candidate = Path(directory) / name
            if candidate.is_file():
                return str(candidate)
    patterns = ("python*.dll",) if platform_name.startswith("win") else (
        ("libpython*.dylib",) if platform_name == "darwin" else ("libpython*.so", "libpython*.so.*"))
    for directory in unique_dirs:
        try:
            children = sorted(Path(directory).glob("python*.dll" if platform_name.startswith("win")
                                             else "libpython*"))
        except OSError:
            continue
        for pattern in patterns:
            for candidate in sorted(Path(directory).glob(pattern)):
                if candidate.is_file() and _is_shared_library(candidate.name, platform_name):
                    return str(candidate)
        del children
    return None


class OwnedProcess:
    """受控子进程包装，terminate 只回收该进程所属进程树，close 释放全部句柄。"""

    def __init__(self, popen: subprocess.Popen | None = None) -> None:
        self.popen = popen

    @property
    def pid(self) -> int:
        assert self.popen is not None
        return self.popen.pid

    @property
    def stdout(self):
        return None if self.popen is None else self.popen.stdout

    def wait(self, timeout: float | None = None) -> int:
        assert self.popen is not None
        return self.popen.wait(timeout=timeout)

    def terminate(self) -> None:
        raise NotImplementedError

    def close(self) -> None:
        stdout = self.stdout
        if stdout is not None and not getattr(stdout, "closed", False):
            stdout.close()


class PosixOwnedProcess(OwnedProcess):
    def __init__(self, command: list[str], cwd: Path, env: dict[str, str]) -> None:
        super().__init__(subprocess.Popen(
            command, cwd=cwd, env=env, stdin=subprocess.DEVNULL,
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, start_new_session=True))

    def terminate(self) -> None:
        try:
            os.killpg(self.pid, signal.SIGKILL)
        except (ProcessLookupError, PermissionError):
            pass


class WindowsOwnedProcess(OwnedProcess):
    """Windows 挂起创建 -> Job 绑定 -> ResumeThread 的受控子进程实现。"""

    _FAILURE_WAIT_TIMEOUT = 5.0

    def __init__(self, command: list[str], cwd: Path, env: dict[str, str], *, job_api=None) -> None:
        super().__init__(None)
        self.command = list(command)
        self.tree = WindowsProcessTree(job_api)
        self.api = self.tree.api
        self._process_handle: int | None = None
        self._thread_handle: int | None = None
        self._pid: int = 0
        self._stdout = None
        self._returncode: int | None = None
        self._started = False

        # 1) 先创建非继承、含 KILL_ON_JOB_CLOSE 的专属 Job Object
        self.tree.create_job()

        # 2) 以 CREATE_SUSPENDED 创建候选进程（仅继承 stdin NUL 与 stdout/stderr 管道写端）
        try:
            handles = self.api.create_suspended_process(self.command, cwd, env)
        except BaseException:
            try:
                self.tree.close_job_only()
            except BaseException:
                pass
            raise

        # 3) 在主线程执行任何指令前，以真实进程句柄绑定 Job Object，再 ResumeThread
        try:
            self._process_handle = int(handles.process_handle)
            self._thread_handle = int(handles.thread_handle)
            self._pid = int(handles.pid)
            self._stdout = handles.stdout
            self.tree.assign_handle(self._process_handle)
            suspend_count = self.api.resume_thread(self._thread_handle)
            if suspend_count != 1:
                raise OSError(f"ResumeThread returned unexpected suspend count: {suspend_count}")
            self.api.close_handle(self._thread_handle)
            self._thread_handle = None
            self._started = True
        except BaseException:
            self._cleanup_after_start_failure()
            raise

    def _cleanup_after_start_failure(self) -> None:
        # 任一启动步骤失败：绝不恢复未运行线程；先终止并释放非阻塞 Win32 句柄，再关可能阻塞的 stdout。
        if self._process_handle is not None:
            try:
                self.api.terminate_process_handle(self._process_handle)
            except BaseException:
                pass
        try:
            self.tree.terminate()
        except BaseException:
            pass
        if self._process_handle is not None:
            try:
                self.api.wait_process(self._process_handle, timeout=self._FAILURE_WAIT_TIMEOUT)
            except BaseException:
                pass
        if self._thread_handle is not None:
            try:
                self.api.close_handle(self._thread_handle)
                self._thread_handle = None
            except BaseException:
                pass
        if self._process_handle is not None:
            try:
                self.api.close_handle(self._process_handle)
                self._process_handle = None
            except BaseException:
                pass
        if self._stdout is not None:
            if getattr(self._stdout, "closed", False):
                self._stdout = None
            else:
                try:
                    self._stdout.close()
                    self._stdout = None
                except BaseException:
                    pass

    @property
    def pid(self) -> int:
        return self._pid

    @property
    def stdout(self):
        return self._stdout

    def wait(self, timeout: float | None = None) -> int:
        if self._returncode is not None:
            return self._returncode
        if self._process_handle is None:
            raise OSError("WindowsOwnedProcess handle is already closed")
        try:
            code = self.api.wait_process(self._process_handle, timeout=timeout)
        except subprocess.TimeoutExpired as exc:
            raise subprocess.TimeoutExpired(self.command, exc.timeout) from exc
        self._returncode = int(code)
        return self._returncode

    def terminate(self) -> None:
        try:
            self.tree.terminate()
        except BaseException:
            if self._process_handle is not None and self._returncode is None:
                try:
                    self.api.terminate_process_handle(self._process_handle)
                except BaseException:
                    pass
            raise

    def close(self) -> None:
        errors: list[BaseException] = []
        if self.tree.job is not None:
            try:
                self.terminate()
            except BaseException as exc:
                errors.append(exc)
        if self._thread_handle is not None:
            try:
                self.api.close_handle(self._thread_handle)
                self._thread_handle = None
            except BaseException as exc:
                errors.append(exc)
        if self._process_handle is not None:
            try:
                self.api.close_handle(self._process_handle)
                self._process_handle = None
            except BaseException as exc:
                errors.append(exc)
        if self._stdout is not None:
            if getattr(self._stdout, "closed", False):
                self._stdout = None
            else:
                try:
                    self._stdout.close()
                    self._stdout = None
                except BaseException as exc:
                    errors.append(exc)
        if errors:
            for exc in errors:
                if _is_interrupt(exc):
                    raise exc
            raise errors[0]

    def __del__(self) -> None:
        try:
            self.close()
        except Exception:
            pass


def spawn_owned_process(command: list[str], cwd: Path, env: dict[str, str]) -> OwnedProcess:
    if os.name == "nt":
        return WindowsOwnedProcess(command, cwd, env)
    return PosixOwnedProcess(command, cwd, env)


def _is_interrupt(exc: BaseException) -> bool:
    return (
        isinstance(exc, (KeyboardInterrupt, SystemExit))
        or any(cls.__name__ == "Interrupted" for cls in type(exc).__mro__)
    )


def _close_process_resources(process: object) -> None:
    errors: list[BaseException] = []
    close_fn = getattr(process, "close", None)
    if callable(close_fn):
        try:
            close_fn()
        except BaseException as exc:
            errors.append(exc)
    stdout = getattr(process, "stdout", None)
    if stdout is not None and not getattr(stdout, "closed", False):
        try:
            stdout.close()
        except BaseException as exc:
            errors.append(exc)
    if errors:
        for exc in errors:
            if _is_interrupt(exc):
                raise exc
        raise errors[0]


def run_step(
    command: list[str], cwd: Path, env: dict[str, str], log_path: Path, deadline: float,
    *,
    process_factory=spawn_owned_process,
    cleanup_wait_timeout: float = 30.0,
    reader_join_timeout: float = 15.0,
    close_timeout: float = 5.0,
) -> int:
    """执行一步，日志同时写入文件与控制台；返回真实退出码，超时返回 124，清理/启动异常 fail closed 返回非零。"""
    process: object | None = None
    # 候选输出中的 :: 命令一律不解释。
    token = secrets.token_hex(16)
    output_lock = threading.Lock()
    forwarding_open = True
    reader_error: BaseException | None = None
    stop_commands_emitted = False
    reader: threading.Thread | None = None
    reader_started = False
    code: int | None = None
    cleanup_failed = False
    pending_interrupt: BaseException | None = None

    def record_interrupt(exc: BaseException) -> None:
        nonlocal pending_interrupt
        if pending_interrupt is None:
            pending_interrupt = exc

    phase = "startup"
    deferred_signal: tuple[int, object] | None = None
    previous_handlers: dict[int, object] = {}
    in_main_thread = threading.current_thread() is threading.main_thread()

    def _handle_signal(signum: int, frame: object) -> None:
        nonlocal deferred_signal
        if phase == "wait":
            prev = previous_handlers.get(signum)
            if callable(prev):
                prev(signum, frame)
                return
            if prev == signal.SIG_IGN:
                return
            if prev == signal.SIG_DFL:
                signal.signal(signum, prev)
                signal.raise_signal(signum)
                return
        if deferred_signal is None:
            deferred_signal = (signum, frame)

    try:
        if in_main_thread:
            for sig_name in ("SIGTERM", "SIGINT"):
                sig = getattr(signal, sig_name, None)
                if sig is None:
                    continue
                try:
                    prev = signal.getsignal(sig)
                    if prev == signal.SIG_IGN:
                        continue
                    signal.signal(sig, _handle_signal)
                    previous_handlers[sig] = prev
                except (OSError, ValueError):
                    pass

        try:
            try:
                process = process_factory(command, cwd, env)
            except BaseException as exc:
                if _is_interrupt(exc):
                    record_interrupt(exc)
                else:
                    message = f"启动候选进程失败: {exc}\n"
                    try:
                        log_path.parent.mkdir(parents=True, exist_ok=True)
                        log_path.write_text(message, encoding="utf-8")
                    except OSError:
                        pass
                    try:
                        print(message, file=sys.stderr, end="", flush=True)
                    except BaseException as print_exc:
                        if _is_interrupt(print_exc):
                            record_interrupt(print_exc)
                    code = 2

            if process is not None and pending_interrupt is None and deferred_signal is None:
                try:
                    print(f"::stop-commands::{token}", flush=True)
                    stop_commands_emitted = True
                except BaseException as exc:
                    if _is_interrupt(exc):
                        record_interrupt(exc)
                    else:
                        cleanup_failed = True
                        code = 2

            if (process is not None and stop_commands_emitted
                    and pending_interrupt is None and deferred_signal is None):
                def pump() -> None:
                    nonlocal reader_error
                    try:
                        stdout = getattr(process, "stdout", None)
                        if stdout is None:
                            with open(log_path, "wb"):
                                pass
                            return
                        read_fn = getattr(stdout, "read1", None) or stdout.read
                        with open(log_path, "wb") as log:
                            while True:
                                chunk = read_fn(65536)
                                if not chunk:
                                    break
                                with output_lock:
                                    if not forwarding_open:
                                        break
                                    log.write(chunk)
                                    log.flush()
                                    sys.stdout.buffer.write(chunk)
                                    sys.stdout.buffer.flush()
                    except BaseException as exc:
                        with output_lock:
                            if forwarding_open:
                                reader_error = exc

                try:
                    reader = threading.Thread(target=pump, daemon=True)
                    reader.start()
                    reader_started = True
                except BaseException as exc:
                    if _is_interrupt(exc):
                        record_interrupt(exc)
                    else:
                        cleanup_failed = True
                        code = 2

            if (process is not None and reader_started
                    and pending_interrupt is None and deferred_signal is None):
                phase = "wait"
                try:
                    if deferred_signal is None:
                        code = process.wait(timeout=max(0.0, deadline - time.monotonic()))
                except subprocess.TimeoutExpired:
                    code = 124
                except BaseException as exc:
                    if _is_interrupt(exc):
                        record_interrupt(exc)
                    else:
                        cleanup_failed = True
                        code = 2
                finally:
                    phase = "cleanup"
        finally:
            phase = "cleanup"
            try:
                if process is not None:
                    # 正常结束也清理残留子进程，避免收集证据后继续改写。
                    try:
                        process.terminate()
                    except BaseException as exc:
                        if _is_interrupt(exc):
                            record_interrupt(exc)
                        else:
                            cleanup_failed = True

                    try:
                        process.wait(timeout=cleanup_wait_timeout)
                    except subprocess.TimeoutExpired:
                        cleanup_failed = True
                    except BaseException as exc:
                        if _is_interrupt(exc):
                            record_interrupt(exc)
                        else:
                            cleanup_failed = True

                    if reader is not None and reader_started:
                        try:
                            reader.join(timeout=reader_join_timeout)
                        except BaseException as exc:
                            if _is_interrupt(exc):
                                record_interrupt(exc)
                            else:
                                cleanup_failed = True

                    try:
                        with output_lock:
                            forwarding_open = False
                            if reader_error is not None:
                                cleanup_failed = True
                    except BaseException as exc:
                        forwarding_open = False
                        if _is_interrupt(exc):
                            record_interrupt(exc)
                        else:
                            cleanup_failed = True

                    reader_alive = bool(reader is not None and reader_started and reader.is_alive())
                    if reader_alive:
                        cleanup_failed = True
                        close_errors: list[BaseException] = []

                        def bounded_close() -> None:
                            try:
                                _close_process_resources(process)
                            except BaseException as exc:
                                close_errors.append(exc)

                        closer: threading.Thread | None = None
                        closer_started = False
                        try:
                            closer = threading.Thread(target=bounded_close, daemon=True)
                            closer.start()
                            closer_started = True
                            closer.join(timeout=close_timeout)
                        except BaseException as exc:
                            if _is_interrupt(exc):
                                record_interrupt(exc)
                            else:
                                cleanup_failed = True
                        if not closer_started or closer is None or closer.is_alive() or close_errors:
                            cleanup_failed = True
                            for close_exc in close_errors:
                                if _is_interrupt(close_exc):
                                    record_interrupt(close_exc)
                        if reader is not None and reader_started:
                            try:
                                reader.join(timeout=min(0.2, close_timeout))
                            except BaseException as exc:
                                if _is_interrupt(exc):
                                    record_interrupt(exc)
                                else:
                                    cleanup_failed = True
                    else:
                        try:
                            _close_process_resources(process)
                        except BaseException as exc:
                            if _is_interrupt(exc):
                                record_interrupt(exc)
                            else:
                                cleanup_failed = True
            finally:
                if stop_commands_emitted:
                    # 确认转发已关闭后再恢复工作流命令解析，杜绝迟延输出污染。
                    try:
                        with output_lock:
                            forwarding_open = False
                            print(f"\n::{token}::", flush=True)
                    except BaseException as exc:
                        forwarding_open = False
                        if _is_interrupt(exc):
                            record_interrupt(exc)
                        else:
                            cleanup_failed = True
    finally:
        for sig, prev in previous_handlers.items():
            try:
                signal.signal(sig, prev)
            except (OSError, ValueError):
                pass

    if pending_interrupt is not None:
        raise pending_interrupt
    if deferred_signal is not None:
        sig, frame = deferred_signal
        prev = previous_handlers.get(sig)
        if callable(prev):
            prev(sig, frame)
        elif prev != signal.SIG_IGN:
            signal.raise_signal(sig)
        return 2 if code is None or cleanup_failed else code

    if code is None:
        return 2
    if cleanup_failed and code == 0:
        return 2
    return code
