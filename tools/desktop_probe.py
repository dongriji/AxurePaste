# -*- coding: utf-8 -*-
"""给桌面（SysListView32）发 WM_CONTEXTMENU，读取系统原生右键菜单里「粘贴」项的启用状态。
这是不经过 Clover 的原生 shell 菜单。"""
import ctypes, re, sys, time
from ctypes import wintypes

u32 = ctypes.WinDLL('user32', use_last_error=True)
u32.FindWindowW.argtypes = [wintypes.LPCWSTR, wintypes.LPCWSTR]; u32.FindWindowW.restype = wintypes.HWND
u32.FindWindowExW.argtypes = [wintypes.HWND, wintypes.HWND, wintypes.LPCWSTR, wintypes.LPCWSTR]; u32.FindWindowExW.restype = wintypes.HWND
u32.SendMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]; u32.SendMessageW.restype = ctypes.c_ssize_t
u32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
u32.GetMenu.argtypes = [wintypes.HWND]; u32.GetMenu.restype = wintypes.HMENU
u32.GetMenuItemCount.argtypes = [wintypes.HMENU]
u32.GetMenuStringW.argtypes = [wintypes.HMENU, wintypes.UINT, wintypes.LPWSTR, ctypes.c_int, wintypes.UINT]
u32.GetMenuState.argtypes = [wintypes.HMENU, wintypes.UINT, wintypes.UINT]
u32.GetMenuItemID.argtypes = [wintypes.HMENU, ctypes.c_int]; u32.GetMenuItemID.restype = wintypes.UINT
u32.GetClassNameW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
u32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
u32.IsWindowVisible.argtypes = [wintypes.HWND]

MF_BYPOSITION = 0x400
MF_GRAYED, MF_DISABLED, MF_SEPARATOR, MF_POPUP = 0x1, 0x2, 0x800, 0x10


def dump_menu(hmenu, indent='  '):
    count = u32.GetMenuItemCount(hmenu)
    found = enabled = False
    for i in range(count):
        buf = ctypes.create_unicode_buffer(256)
        u32.GetMenuStringW(hmenu, i, buf, 256, MF_BYPOSITION)
        st = u32.GetMenuState(hmenu, i, MF_BYPOSITION)
        text = buf.value.replace('&', '').strip()
        sep = bool(st & MF_SEPARATOR)
        gray = bool(st & (MF_GRAYED | MF_DISABLED))
        popup = bool(st & MF_POPUP)
        if sep:
            continue
        print('%s[%s] id=%s popup=%s text=%r' % (indent, 'GRAY   ' if gray else 'ENABLED', u32.GetMenuItemID(hmenu, i), popup, text))
        if re.fullmatch(r'粘贴(\(&?P\))?', text) or text.lower() == 'paste':
            found = True
            if not gray:
                enabled = True
    return found, enabled


def main():
    progman = u32.FindWindowW('Progman', None)
    defview = u32.FindWindowExW(progman, None, 'SHELLDLL_DefView', None)
    if not defview:
        # Win11 桌面可能在 WorkerW 下
        worker = None
        while True:
            worker = u32.FindWindowExW(None, worker, 'WorkerW', None)
            if not worker:
                break
            dv = u32.FindWindowExW(worker, None, 'SHELLDLL_DefView', None)
            if dv:
                defview = dv
                break
    if not defview:
        print('desktop defview not found'); return 2
    lv = u32.FindWindowExW(defview, None, 'SysListView32', 'FolderView')
    if not lv:
        lv = u32.FindWindowExW(defview, None, 'SysListView32', None)
    print('desktop listview:', lv, 'defview:', defview, flush=True)

    # WM_CONTEXTMENU with lParam = -1 (keyboard-invoked, default position)
    # 必须用 PostMessage：SendMessage 会阻塞到菜单关闭
    u32.PostMessageW(lv, 0x007B, lv, -1)
    time.sleep(1.2)

    # 枚举弹出的 #32768 菜单窗口
    menu_wnds = []
    @ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    def cb(h, l):
        if u32.IsWindowVisible(h):
            c = ctypes.create_unicode_buffer(64); u32.GetClassNameW(h, c, 64)
            if c.value == '#32768':
                menu_wnds.append(h)
        return True
    u32.EnumWindows(cb, 0)
    print('popup menu windows:', menu_wnds, flush=True)

    found = enabled = False
    for h in menu_wnds:
        hm = u32.GetMenu(h)
        if not hm:
            hm = u32.SendMessageW(h, 0x01E1, 0, 0)  # MN_GETHMENU
        print('menu hwnd', h, 'hmenu', hm)
        if hm:
            f, e = dump_menu(hm)
            found = found or f
            enabled = enabled or e
            # 也检查「粘贴」可能所在的子菜单
    # 读取标题以确认
    for h in menu_wnds:
        u32.PostMessageW(h, 0x0100, 0x1B, 0)  # WM_KEYDOWN VK_ESCAPE
        u32.PostMessageW(h, 0x0101, 0x1B, 0)  # WM_KEYUP
    time.sleep(0.4)
    print('DESKTOP_PASTE_FOUND:', found, 'ENABLED:', enabled)
    print('NATIVE_SHELL_PASTE:', 'YES' if (found and enabled) else 'NO')
    return 0 if (found and enabled) else 1


sys.exit(main())
