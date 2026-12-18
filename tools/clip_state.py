# -*- coding: utf-8 -*-
import ctypes, os, sys
from ctypes import wintypes

u32 = ctypes.WinDLL('user32', use_last_error=True)
k32 = ctypes.WinDLL('kernel32', use_last_error=True)
sh = ctypes.WinDLL('shell32', use_last_error=True)
u32.OpenClipboard.argtypes = [wintypes.HWND]; u32.OpenClipboard.restype = wintypes.BOOL
u32.EnumClipboardFormats.argtypes = [wintypes.UINT]; u32.EnumClipboardFormats.restype = wintypes.UINT
u32.GetClipboardFormatNameW.argtypes = [wintypes.UINT, wintypes.LPWSTR, ctypes.c_int]
u32.GetClipboardData.argtypes = [wintypes.UINT]; u32.GetClipboardData.restype = wintypes.HANDLE
k32.GlobalSize.argtypes = [wintypes.HGLOBAL]; k32.GlobalSize.restype = ctypes.c_size_t
k32.GlobalLock.argtypes = [wintypes.HGLOBAL]; k32.GlobalLock.restype = ctypes.c_void_p
k32.GlobalUnlock.argtypes = [wintypes.HGLOBAL]
sh.DragQueryFileW.argtypes = [wintypes.HANDLE, wintypes.UINT, wintypes.LPWSTR, wintypes.UINT]; sh.DragQueryFileW.restype = wintypes.UINT

if not u32.OpenClipboard(None):
    print('open failed'); sys.exit(1)
try:
    f = 0
    while True:
        f = u32.EnumClipboardFormats(f)
        if not f: break
        b = ctypes.create_unicode_buffer(512); n = u32.GetClipboardFormatNameW(f, b, 512)
        print(f, b.value if n else '<std>', flush=True)
        if f in (15, 8, 17, 2, 3, 9, 14):
            continue
        h = u32.GetClipboardData(f)
        print('   size', k32.GlobalSize(h) if h else 0, flush=True)
    h = u32.GetClipboardData(15)
    if h:
        sz = k32.GlobalSize(h); p = k32.GlobalLock(h); raw = ctypes.string_at(p, sz); k32.GlobalUnlock(h)
        print('HDROP size', sz, 'head:', raw[:24].hex(), 'tail:', raw[-8:].hex(), flush=True)
        cnt = sh.DragQueryFileW(h, 0xFFFFFFFF, None, 0)
        print('count', cnt, flush=True)
        for i in range(cnt):
            ln = sh.DragQueryFileW(h, i, None, 0); buf = ctypes.create_unicode_buffer(ln + 1)
            sh.DragQueryFileW(h, i, buf, ln + 1)
            print('  ', buf.value, os.path.exists(buf.value), flush=True)
finally:
    u32.CloseClipboard()
print('done')
