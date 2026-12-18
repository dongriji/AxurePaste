# -*- coding: utf-8 -*-
"""启动 Edge 打开测试页，把焦点放到 contenteditable，发送 Ctrl+V，读窗口标题得到结果。
用法: python edge_paste_test.py [--keep]
测试后默认关闭窗口。
"""
import ctypes, os, sys, time, subprocess, shutil
from ctypes import wintypes

BASE = os.path.dirname(os.path.abspath(__file__))
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
PROFILE = os.path.join(BASE, 'edge_test_profile')
HTML = 'file:///' + os.path.join(BASE, 'test_paste.html').replace('\\', '/')

u32 = ctypes.WinDLL('user32', use_last_error=True)
u32.FindWindowW.argtypes = [wintypes.LPCWSTR, wintypes.LPCWSTR]; u32.FindWindowW.restype = wintypes.HWND
u32.FindWindowExW.argtypes = [wintypes.HWND, wintypes.HWND, wintypes.LPCWSTR, wintypes.LPCWSTR]; u32.FindWindowExW.restype = wintypes.HWND
u32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
u32.SetForegroundWindow.argtypes = [wintypes.HWND]
u32.ShowWindow.argtypes = [wintypes.HWND, ctypes.c_int]
u32.IsWindowVisible.argtypes = [wintypes.HWND]
u32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
u32.GetClassNameW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
u32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]

class KEYBDINPUT(ctypes.Structure):
    _fields_ = [('wVk', wintypes.WORD), ('wScan', wintypes.WORD), ('dwFlags', wintypes.DWORD),
                ('time', wintypes.DWORD), ('dwExtraInfo', ctypes.c_void_p)]
class MOUSEINPUT(ctypes.Structure):
    _fields_ = [('dx', wintypes.LONG), ('dy', wintypes.LONG), ('mouseData', wintypes.DWORD),
                ('dwFlags', wintypes.DWORD), ('time', wintypes.DWORD), ('dwExtraInfo', ctypes.c_void_p)]
class _INPUTunion(ctypes.Union):
    _fields_ = [('ki', KEYBDINPUT), ('mi', MOUSEINPUT)]
class INPUT(ctypes.Structure):
    _fields_ = [('type', wintypes.DWORD), ('u', _INPUTunion)]

def send_key(vk, down):
    inp = INPUT(); inp.type = 1
    inp.u.ki = KEYBDINPUT(vk, 0, 0 if down else 2, 0, None)
    u32.SendInput(1, ctypes.byref(inp), ctypes.sizeof(INPUT))

def get_title(hwnd):
    b = ctypes.create_unicode_buffer(1024)
    u32.GetWindowTextW(hwnd, b, 1024)
    return b.value

def main():
    keep = '--keep' in sys.argv
    # 用独立 profile 启动 app 窗口
    args = [EDGE, f'--app={HTML}', f'--user-data-dir={PROFILE}', '--no-first-run',
            '--no-default-browser-check', '--window-size=700,520', '--disable-features=msEdgeFirstRunExperience',
            '--disable-sync', '--disable-extensions']
    p = subprocess.Popen(args)
    print('edge pid', p.pid, flush=True)
    hwnd = None
    for _ in range(60):
        time.sleep(0.5)
        # 枚举该进程的顶层窗口
        found = []
        @ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
        def cb(h, l):
            pid = wintypes.DWORD()
            u32.GetWindowThreadProcessId(h, ctypes.byref(pid))
            if pid.value == p.pid and u32.IsWindowVisible(h):
                t = get_title(h)
                if 'AxurePasteTest' in t or 'RESULT' in t:
                    found.append(h)
            return True
        u32.EnumWindows(cb, 0)
        if found:
            hwnd = found[0]
            break
    if not hwnd:
        print('window not found'); p.kill(); return
    print('hwnd', hwnd, 'title', get_title(hwnd), flush=True)
    u32.ShowWindow(hwnd, 9)
    time.sleep(0.5)
    u32.SetForegroundWindow(hwnd)
    time.sleep(0.8)
    # 点击编辑区中心（确保焦点在 contenteditable）
    rect = wintypes.RECT()
    ctypes.windll.user32.GetClientRect(hwnd, ctypes.byref(rect))
    pt = wintypes.POINT(150, 150)
    ctypes.windll.user32.ClientToScreen(hwnd, ctypes.byref(pt))
    ctypes.windll.user32.SetCursorPos(pt.x, pt.y)
    time.sleep(0.2)
    ctypes.windll.user32.mouse_event(2, 0, 0, 0, 0)  # left down
    ctypes.windll.user32.mouse_event(4, 0, 0, 0, 0)  # left up
    time.sleep(0.5)
    # Ctrl+V
    send_key(0x11, True); time.sleep(0.05); send_key(0x56, True); time.sleep(0.05)
    send_key(0x56, False); time.sleep(0.05); send_key(0x11, False)
    time.sleep(2.0)
    print('TITLE:', get_title(hwnd), flush=True)
    if not keep:
        u32.PostMessageW(hwnd, 0x0010, 0, 0)
        time.sleep(1.0)
        try:
            p.terminate()
        except Exception:
            pass

main()
