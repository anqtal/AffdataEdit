"""Run a Windows build/test command on a non-input desktop; never activate or switch desktops."""
import ctypes as ct
from ctypes import wintypes as w
import subprocess
import sys
import uuid


class Startup(ct.Structure):
    _fields_ = [("cb", w.DWORD), ("reserved", w.LPWSTR), ("desktop", w.LPWSTR), ("title", w.LPWSTR),
                ("position_size", w.DWORD * 8), ("show", w.WORD), ("reserved_size", w.WORD),
                ("reserved_ptr", ct.c_void_p), ("stdin", w.HANDLE), ("stdout", w.HANDLE), ("stderr", w.HANDLE)]


class Process(ct.Structure):
    _fields_ = [("process", w.HANDLE), ("thread", w.HANDLE), ("pid", w.DWORD), ("tid", w.DWORD)]


def active_thread_desktop():
    user = ct.WinDLL("user32", use_last_error=True)
    user.GetThreadDesktop.restype = w.HANDLE
    current = user.GetThreadDesktop(ct.windll.kernel32.GetCurrentThreadId())
    name, size = ct.create_unicode_buffer(256), w.DWORD()
    if not user.GetUserObjectInformationW(w.HANDLE(current), 2, name, ct.sizeof(name), ct.byref(size)):
        raise ct.WinError(ct.get_last_error())
    return name.value


def run(args):
    user = ct.WinDLL("user32", use_last_error=True)
    kernel = ct.WinDLL("kernel32", use_last_error=True)
    name = "AE-verify-" + uuid.uuid4().hex
    user.CreateDesktopW.restype = w.HANDLE
    # No DESKTOP_SWITCHDESKTOP access. The handle stays open while the worker and its windows run.
    desk = user.CreateDesktopW(name, None, None, 0, 0x00ff, None)
    if not desk:
        raise ct.WinError(ct.get_last_error())
    try:
        si, pi = Startup(), Process()
        si.cb, si.desktop = ct.sizeof(si), "WinSta0\\" + name
        command = ct.create_unicode_buffer(subprocess.list2cmdline(args))
        if not kernel.CreateProcessW(None, command, None, None, False, 0x08000000, None, None, ct.byref(si), ct.byref(pi)):
            raise ct.WinError(ct.get_last_error())
        try:
            kernel.WaitForSingleObject(w.HANDLE(pi.process), -1)
            code = w.DWORD()
            if not kernel.GetExitCodeProcess(w.HANDLE(pi.process), ct.byref(code)):
                raise ct.WinError(ct.get_last_error())
            return code.value
        finally:
            kernel.CloseHandle(w.HANDLE(pi.thread))
            kernel.CloseHandle(w.HANDLE(pi.process))
    finally:
        user.CloseDesktop(w.HANDLE(desk))


if __name__ == "__main__":
    sys.exit(run(sys.argv[1:]))
