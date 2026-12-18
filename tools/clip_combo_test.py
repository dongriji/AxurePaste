# -*- coding: utf-8 -*-
"""组合实验：把 tools/clipref 里的格式按组合写入剪贴板，再用 desktop_probe.py 看原生「粘贴」是否可用。
用法: python clip_combo_test.py "<combo1 names csv>" "<combo2 ...>" ...
名字为剪贴板格式名（如 Shell IDList Array）或 std15/std8 等。
"""
import ctypes, json, os, subprocess, sys, time
from ctypes import wintypes

BASE = os.path.dirname(os.path.abspath(__file__))
REF = os.path.join(BASE, os.environ.get('CLIPREF', 'clipref'))
PY = sys.executable

u32 = ctypes.WinDLL('user32', use_last_error=True); k32 = ctypes.WinDLL('kernel32', use_last_error=True)
u32.OpenClipboard.argtypes = [wintypes.HWND]; u32.OpenClipboard.restype = wintypes.BOOL
u32.CloseClipboard.restype = wintypes.BOOL
u32.EmptyClipboard.restype = wintypes.BOOL
u32.SetClipboardData.argtypes = [wintypes.UINT, wintypes.HANDLE]; u32.SetClipboardData.restype = wintypes.HANDLE
u32.RegisterClipboardFormatW.argtypes = [wintypes.LPCWSTR]; u32.RegisterClipboardFormatW.restype = wintypes.UINT
k32.GlobalAlloc.argtypes = [wintypes.UINT, ctypes.c_size_t]; k32.GlobalAlloc.restype = wintypes.HGLOBAL
k32.GlobalLock.argtypes = [wintypes.HGLOBAL]; k32.GlobalLock.restype = ctypes.c_void_p
k32.GlobalUnlock.argtypes = [wintypes.HGLOBAL]


def set_fmt(fmt, data):
    h = k32.GlobalAlloc(2, len(data)); p = k32.GlobalLock(h)
    ctypes.memmove(p, data, len(data)); k32.GlobalUnlock(h)
    if not u32.SetClipboardData(fmt, h):
        print('  !! SetClipboardData failed:', fmt, ctypes.get_last_error())


def apply(manifest, names):
    items = [m for m in manifest if m.get('saved') and (m['name'] in names or ('std%d' % m['format']) in names)]
    if not u32.OpenClipboard(None):
        print('  open failed'); return
    try:
        u32.EmptyClipboard()
        for m in items:
            fmt = m['format'] if m['format'] < 49152 else u32.RegisterClipboardFormatW(m['name'])
            data = open(os.path.join(REF, m['file']), 'rb').read()
            set_fmt(fmt, data)
    finally:
        u32.CloseClipboard()
    return [m['name'] for m in items]


def probe():
    out = subprocess.run([PY, '-X', 'utf8', os.path.join(BASE, 'desktop_probe.py')], capture_output=True, text=True, encoding='utf-8', errors='replace')
    for line in out.stdout.splitlines():
        if 'NATIVE_SHELL_PASTE' in line or '粘贴(P)' in line:
            print('   ', line.strip())
    return 'NATIVE_SHELL_PASTE: YES' in out.stdout


def main():
    manifest = json.load(open(os.path.join(REF, 'manifest.json'), encoding='utf-8'))
    for spec in sys.argv[1:]:
        names = [x.strip() for x in spec.split('+') if x.strip()]
        applied = apply(manifest, names)
        time.sleep(0.4)
        ok = probe()
        print('COMBO [%s] -> %s\n' % (' + '.join(applied), 'ENABLED' if ok else 'GRAY'))


if __name__ == '__main__':
    main()
