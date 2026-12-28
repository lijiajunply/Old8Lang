"""Windows 受控进程树生命周期与清理：挂起创建、绑定专属 Job 后恢复，仅终止所属 Job Object。

生产环境只在 Windows 上通过 `_winapi` 与 `kernel32` 以 `CREATE_SUSPENDED` 创建候选进程，
在主线程恢复执行前直接以真实进程句柄绑定带 `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` 的非继承 Job Object，
再调用 `ResumeThread` 并校验挂起计数。
测试可注入假 API 在非 Windows 本机验证调用顺序、参数与失败清理（不替代原生 Windows 实测）。
"""
from __future__ import annotations

import ctypes
from dataclasses import dataclass
import os
from pathlib import Path
import shutil
import subprocess

JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000
JOB_OBJECT_EXTENDED_LIMIT_INFORMATION = 9
CREATE_SUSPENDED = 0x00000004
CREATE_NEW_PROCESS_GROUP = 0x00000200
STARTF_USESTDHANDLES = 0x00000100
WAIT_OBJECT_0 = 0x00000000
WAIT_TIMEOUT = 0x00000102
INFINITE = 0xFFFFFFFF
RESUME_THREAD_FAILED = 0xFFFFFFFF


@dataclass
class WindowsProcessHandles:
    """CreateProcessW(CREATE_SUSPENDED) 返回的进程/主线程句柄与受控 stdout 管道。"""

    process_handle: int
    thread_handle: int
    pid: int
    tid: int
    stdout: object


class _IoCounters(ctypes.Structure):
    _fields_ = [
        ("ReadOperationCount", ctypes.c_ulonglong),
        ("WriteOperationCount", ctypes.c_ulonglong),
        ("OtherOperationCount", ctypes.c_ulonglong),
        ("ReadTransferCount", ctypes.c_ulonglong),
        ("WriteTransferCount", ctypes.c_ulonglong),
        ("OtherTransferCount", ctypes.c_ulonglong),
    ]


class _BasicLimitInformation(ctypes.Structure):
    _fields_ = [
        ("PerProcessUserTimeLimit", ctypes.c_longlong),
        ("PerJobUserTimeLimit", ctypes.c_longlong),
        ("LimitFlags", ctypes.c_uint32),
        ("MinimumWorkingSetSize", ctypes.c_size_t),
        ("MaximumWorkingSetSize", ctypes.c_size_t),
        ("ActiveProcessLimit", ctypes.c_uint32),
        ("Affinity", ctypes.c_size_t),
        ("PriorityClass", ctypes.c_uint32),
        ("SchedulingClass", ctypes.c_uint32),
    ]


class _ExtendedLimitInformation(ctypes.Structure):
    _fields_ = [
        ("BasicLimitInformation", _BasicLimitInformation),
        ("IoInfo", _IoCounters),
        ("ProcessMemoryLimit", ctypes.c_size_t),
        ("JobMemoryLimit", ctypes.c_size_t),
        ("PeakProcessMemoryUsed", ctypes.c_size_t),
        ("PeakJobMemoryUsed", ctypes.c_size_t),
    ]


class Kernel32JobApi:
    """仅 Windows 可用的 _winapi + kernel32 进程与 Job Object 绑定。"""

    def __init__(self) -> None:
        if os.name != "nt":
            raise OSError("Windows Job Object API is only available on Windows")
        import _winapi
        import msvcrt

        self._winapi = _winapi
        self._msvcrt = msvcrt
        self.kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
        self.kernel32.CreateJobObjectW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p]
        self.kernel32.CreateJobObjectW.restype = ctypes.c_void_p
        self.kernel32.SetInformationJobObject.argtypes = [
            ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p, ctypes.c_uint32]
        self.kernel32.SetInformationJobObject.restype = ctypes.c_int
        self.kernel32.AssignProcessToJobObject.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
        self.kernel32.AssignProcessToJobObject.restype = ctypes.c_int
        self.kernel32.TerminateJobObject.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
        self.kernel32.TerminateJobObject.restype = ctypes.c_int
        self.kernel32.ResumeThread.argtypes = [ctypes.c_void_p]
        self.kernel32.ResumeThread.restype = ctypes.c_uint32
        self.kernel32.TerminateProcess.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
        self.kernel32.TerminateProcess.restype = ctypes.c_int
        self.kernel32.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
        self.kernel32.WaitForSingleObject.restype = ctypes.c_uint32
        self.kernel32.GetExitCodeProcess.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint32)]
        self.kernel32.GetExitCodeProcess.restype = ctypes.c_int
        self.kernel32.CloseHandle.argtypes = [ctypes.c_void_p]
        self.kernel32.CloseHandle.restype = ctypes.c_int

    def create_job(self) -> int:
        # lpJobAttributes=None => 非可继承句柄；仅设置 KILL_ON_JOB_CLOSE，不开启 breakaway。
        handle = self.kernel32.CreateJobObjectW(None, None)
        if not handle:
            raise OSError(ctypes.get_last_error(), "CreateJobObjectW failed")
        info = _ExtendedLimitInformation()
        info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if not self.kernel32.SetInformationJobObject(
                handle, JOB_OBJECT_EXTENDED_LIMIT_INFORMATION,
                ctypes.byref(info), ctypes.sizeof(info)):
            error = ctypes.get_last_error()
            self.kernel32.CloseHandle(handle)
            raise OSError(error, "SetInformationJobObject failed")
        return int(handle)

    def create_suspended_process(
        self, command: list[str], cwd: Path, env: dict[str, str],
    ) -> WindowsProcessHandles:
        if not command:
            raise ValueError("command must not be empty")
        args = [os.fspath(item) for item in command]
        executable = args[0]
        if not executable:
            raise ValueError("command executable must not be empty")
        if (os.path.isabs(executable) or os.path.sep in executable
                or (os.path.altsep and os.path.altsep in executable)):
            application_name: str | None = executable
        else:
            application_name = shutil.which(executable, path=env.get("PATH"))
        command_line = subprocess.list2cmdline(args)

        cur_proc = self._winapi.GetCurrentProcess()
        read_handle: int | None = None
        write_handle: int | None = None
        stdin_handle: int | None = None
        stdout_write_inheritable: int | None = None
        try:
            read_handle, write_handle = self._winapi.CreatePipe(None, 0)
            stdout_write_inheritable = self._winapi.DuplicateHandle(
                cur_proc, write_handle, cur_proc, 0, True, self._winapi.DUPLICATE_SAME_ACCESS,
            )
            self.close_handle(write_handle)
            write_handle = None

            nul_fd = os.open(os.devnull, os.O_RDONLY)
            try:
                raw_nul = self._msvcrt.get_osfhandle(nul_fd)
                stdin_handle = self._winapi.DuplicateHandle(
                    cur_proc, raw_nul, cur_proc, 0, True, self._winapi.DUPLICATE_SAME_ACCESS,
                )
            finally:
                os.close(nul_fd)

            handle_list = list(dict.fromkeys([stdin_handle, stdout_write_inheritable]))
            startupinfo = subprocess.STARTUPINFO(
                dwFlags=STARTF_USESTDHANDLES,
                hStdInput=stdin_handle,
                hStdOutput=stdout_write_inheritable,
                hStdError=stdout_write_inheritable,
                lpAttributeList={"handle_list": handle_list},
            )
            creation_flags = CREATE_SUSPENDED | CREATE_NEW_PROCESS_GROUP
            hp, ht, pid, tid = self._winapi.CreateProcess(
                application_name,
                command_line,
                None,
                None,
                True,
                creation_flags,
                dict(env),
                os.fspath(cwd),
                startupinfo,
            )
        except BaseException:
            if read_handle is not None:
                try:
                    self.close_handle(read_handle)
                except OSError:
                    pass
            raise
        finally:
            for handle in (write_handle, stdin_handle, stdout_write_inheritable):
                if handle is not None:
                    try:
                        self.close_handle(handle)
                    except OSError:
                        pass

        read_fd: int | None = None
        try:
            read_fd = self._msvcrt.open_osfhandle(read_handle, os.O_RDONLY)
            read_handle = None
            stdout = os.fdopen(read_fd, "rb")
            read_fd = None
        except BaseException:
            if read_fd is not None:
                try:
                    os.close(read_fd)
                except OSError:
                    pass
            try:
                self.terminate_process_handle(int(hp))
            except OSError:
                pass
            for handle in (int(ht), int(hp), read_handle):
                if handle is not None:
                    try:
                        self.close_handle(handle)
                    except OSError:
                        pass
            raise

        return WindowsProcessHandles(
            process_handle=int(hp),
            thread_handle=int(ht),
            pid=int(pid),
            tid=int(tid),
            stdout=stdout,
        )

    def assign_process_handle(self, job: int, process_handle: int) -> None:
        if not self.kernel32.AssignProcessToJobObject(
                ctypes.c_void_p(job), ctypes.c_void_p(process_handle)):
            raise OSError(ctypes.get_last_error(), "AssignProcessToJobObject failed")

    def resume_thread(self, thread_handle: int) -> int:
        previous_count = int(self.kernel32.ResumeThread(ctypes.c_void_p(thread_handle)))
        if previous_count == RESUME_THREAD_FAILED:
            raise OSError(ctypes.get_last_error(), "ResumeThread failed")
        if previous_count != 1:
            raise OSError(f"ResumeThread returned unexpected suspend count: {previous_count}")
        return previous_count

    def terminate_process_handle(self, process_handle: int, exit_code: int = 1) -> None:
        if not self.kernel32.TerminateProcess(ctypes.c_void_p(process_handle), int(exit_code)):
            raise OSError(ctypes.get_last_error(), "TerminateProcess failed")

    def wait_process(self, process_handle: int, timeout: float | None = None) -> int:
        if timeout is None:
            timeout_ms = INFINITE
        else:
            timeout_ms = min(INFINITE - 1, max(0, int(timeout * 1000)))
        result = int(self.kernel32.WaitForSingleObject(ctypes.c_void_p(process_handle), timeout_ms))
        if result == WAIT_TIMEOUT:
            raise subprocess.TimeoutExpired(cmd="", timeout=0.0 if timeout is None else timeout)
        if result != WAIT_OBJECT_0:
            raise OSError(ctypes.get_last_error(), "WaitForSingleObject failed")
        exit_code = ctypes.c_uint32()
        if not self.kernel32.GetExitCodeProcess(ctypes.c_void_p(process_handle), ctypes.byref(exit_code)):
            raise OSError(ctypes.get_last_error(), "GetExitCodeProcess failed")
        return int(exit_code.value)

    def terminate_job(self, job: int) -> None:
        if not self.kernel32.TerminateJobObject(ctypes.c_void_p(job), 1):
            raise OSError(ctypes.get_last_error(), "TerminateJobObject failed")

    def close_handle(self, handle: int) -> None:
        if not self.kernel32.CloseHandle(ctypes.c_void_p(handle)):
            raise OSError(ctypes.get_last_error(), "CloseHandle failed")

    def close_job(self, job: int) -> None:
        self.close_handle(job)


class WindowsProcessTree:
    """绑定单个子进程句柄到专属 Job Object；清理失败也由关闭句柄触发终止并 fail closed。"""

    def __init__(self, api=None) -> None:
        self.api = api if api is not None else Kernel32JobApi()
        self.job: int | None = None

    def create_job(self) -> int:
        if self.job is not None:
            return self.job
        self.job = self.api.create_job()
        return self.job

    def assign_handle(self, process_handle: int) -> None:
        job = self.create_job()
        self.api.assign_process_handle(job, process_handle)

    def close_job_only(self) -> None:
        job = self.job
        if job is None:
            return
        self.api.close_job(job)
        self.job = None

    def terminate(self) -> None:
        job = self.job
        if job is None:
            return
        terminate_error: BaseException | None = None
        try:
            self.api.terminate_job(job)
        except BaseException as exc:
            terminate_error = exc
        try:
            self.api.close_job(job)
        except BaseException as close_exc:
            if terminate_error is not None:
                raise terminate_error from close_exc
            raise
        self.job = None
        if terminate_error is not None:
            raise terminate_error
