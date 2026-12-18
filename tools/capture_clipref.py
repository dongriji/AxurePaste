# -*- coding: utf-8 -*-
"""抓取当前剪贴板（真实 Shell 复制文件后的状态）保存到 tools/clipref/。"""
import ctypes, json, os, sys
from ctypes import wintypes

u32 = ctypes.WinDLL('user32', use_last_error=True); k32 = ctypes.WinDLL('kernel32', use_last_error=True)
u32.OpenClipboard.argtypes = [wintypes.HWND]; u32.OpenClipboard.restype = wintypes.BOOL
u32.EnumClipboardFormats.argtypes = [wintypes.UINT]; u32.EnumClipboardFormats.restype = wintypes.UINT
u32.GetClipboardFormatNameW.argtypes = [wintypes.UINT, wintypes.LPWSTR, ctypes.c_int]
u32.GetClipboardData.argtypes = [wintypes.UINT]; u32.GetClipboardData.restype = wintypes.HANDLE
k32.GlobalSize.argtypes = [wintypes.HGLOBAL]; k32.GlobalSize.restype = ctypes.c_size_t
k32.GlobalLock.argtypes = [wintypes.HGLOBAL]; k32.GlobalLock.restype = ctypes.c_void_p
k32.GlobalUnlock.argtypes = [wintypes.HGLOBAL]

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), sys.argv[1] if len(sys.argv) > 1 else 'clipref')
os.makedirs(OUT, exist_ok=True)
manifest = []
u32.OpenClipboard(None)
try:
    f = 0
    while True:
        f = u32.EnumClipboardFormats(f)
        if not f: break
        b = ctypes.create_unicode_buffer(256); n = u32.GetClipboardFormatNameW(f, b, 256)
        name = b.value if n else 'std%d' % f
        if f in (2, 3, 9, 14):  # GDI 句柄跳过
            manifest.append({'format': f, 'name': name, 'saved': False}); continue
        h = u32.GetClipboardData(f)
        if not h:
            manifest.append({'format': f, 'name': name, 'saved': False}); continue
        sz = k32.GlobalSize(h)
        p = k32.GlobalLock(h)
        if not p or sz == 0:
            manifest.append({'format': f, 'name': name, 'saved': False}); continue
        try:
            data = ctypes.string_at(p, sz)
        finally:
            k32.GlobalUnlock(h)
        fn = '%d_%s.bin' % (f, name.replace(' ', '_').replace('/', '_'))
        open(os.path.join(OUT, fn), 'wb').write(data)
        manifest.append({'format': f, 'name': name, 'saved': True, 'bytes': len(data), 'file': fn})
finally:
    u32.CloseClipboard()
json.dump(manifest, open(os.path.join(OUT, 'manifest.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
for m in manifest: print(m['format'], m['name'], m.get('bytes', '-'))
