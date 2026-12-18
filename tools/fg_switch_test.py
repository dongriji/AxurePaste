# -*- coding: utf-8 -*-
"""切前台到 Axure，验证剪贴板自动变 full；再切回原窗口，验证变回 lite。"""
import ctypes, os, subprocess, sys, time
from ctypes import wintypes

u32 = ctypes.WinDLL('user32', use_last_error=True)
u32.GetForegroundWindow.restype = wintypes.HWND
u32.SetForegroundWindow.argtypes = [wintypes.HWND]
u32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
u32.IsWindowVisible.argtypes = [wintypes.HWND]
u32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
u32.GetClassNameW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]


def fmt_state():
    exe = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'ClipCompare', 'bin', 'Release', 'net8.0-windows', 'ClipCompare.exe')
    out = subprocess.run([exe, 'dump'], capture_output=True, text=True, encoding='utf-8', errors='replace').stdout
    has_doc = 'AxureClipboardDocument' in out
    has_ole = 'Ole Private Data' in out
    marker = 'lite'
    for line in out.splitlines():
        if 'AxurePasteImageClipboard' in line:
            marker = 'full(66)' if '66756C6C' in line else ('lite(6C697465)' if '6C697465' in line else '?')
    return has_doc, has_ole, marker


def main():
    # 找 Axure 窗口
    out = subprocess.run(['tasklist', '/FI', 'IMAGENAME eq AxureRP11.exe', '/FO', 'CSV', '/NH'], capture_output=True, text=True).stdout
    pids = [int(l.split(',')[1].strip('"')) for l in out.strip().splitlines() if 'AxureRP11' in l]
    if not pids:
        print('Axure not running'); return 2
    ax = []
    @ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(h, l):
        pid = wintypes.DWORD(); u32.GetWindowThreadProcessId(h, ctypes.byref(pid))
        if pid.value in pids and u32.IsWindowVisible(h):
            t = ctypes.create_unicode_buffer(256); u32.GetWindowTextW(h, t, 256)
            c = ctypes.create_unicode_buffer(128); u32.GetClassNameW(h, c, 128)
            if t.value.strip():
                ax.append((h, c.value, t.value))
        return True
    u32.EnumWindows(cb, 0)
    print('axure windows:', [(h, t[:30]) for h, c, t in ax])
    if not ax:
        return 2
    prev = u32.GetForegroundWindow()
    prev_t = ctypes.create_unicode_buffer(256); u32.GetWindowTextW(prev, prev_t, 256)
    print('prev foreground:', prev, repr(prev_t.value[:40]))
    print('before switch:', fmt_state())

    u32.SetForegroundWindow(ax[0][0])
    time.sleep(1.0)
    print('fg now:', u32.GetForegroundWindow(), 'axure=', ax[0][0])
    print('after switch to Axure:', fmt_state(), '(expect doc=True ole=True full)')

    u32.SetForegroundWindow(prev)
    time.sleep(1.0)
    print('after switch back:', fmt_state(), '(expect doc=False ole=False lite)')
    return 0


sys.exit(main())
