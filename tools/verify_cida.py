# -*- coding: utf-8 -*-
"""校验当前剪贴板里的 Shell 文件复制格式：CF_HDROP / Preferred DropEffect / Shell IDList Array(CIDA)。
用 SHGetPathFromIDListW + ILCombine 验证 PIDL 是否真的指向那个 PNG 文件。"""
import ctypes, struct, sys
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
sh.SHGetPathFromIDListW.argtypes = [ctypes.c_void_p, wintypes.LPWSTR]; sh.SHGetPathFromIDListW.restype = wintypes.BOOL
sh.ILCombine.argtypes = [ctypes.c_void_p, ctypes.c_void_p]; sh.ILCombine.restype = ctypes.c_void_p
sh.ILFree.argtypes = [ctypes.c_void_p]


def get_fmt(fmt):
    h = u32.GetClipboardData(fmt)
    if not h:
        return None
    sz = k32.GlobalSize(h); p = k32.GlobalLock(h)
    try:
        return ctypes.string_at(p, sz)
    finally:
        k32.GlobalUnlock(h)


if not u32.OpenClipboard(None):
    print('open failed'); sys.exit(1)
try:
    fmt_id = {}
    f = 0
    while True:
        f = u32.EnumClipboardFormats(f)
        if not f: break
        b = ctypes.create_unicode_buffer(512); n = u32.GetClipboardFormatNameW(f, b, 512)
        if n: fmt_id[b.value] = f
    print('formats:', list(fmt_id.keys()) + ['std8', 'std15', 'std17', 'std2'])

    # 1) CF_HDROP
    hdrop = u32.GetClipboardData(15)
    cnt = sh.DragQueryFileW(hdrop, 0xFFFFFFFF, None, 0) if hdrop else 0
    print('CF_HDROP count:', cnt)
    hdrop_path = None
    for i in range(cnt):
        ln = sh.DragQueryFileW(hdrop, i, None, 0); buf = ctypes.create_unicode_buffer(ln + 1)
        sh.DragQueryFileW(hdrop, i, buf, ln + 1)
        hdrop_path = buf.value
        print('   path:', buf.value)

    # 2) Preferred DropEffect
    if 'Preferred DropEffect' in fmt_id:
        d = get_fmt(fmt_id['Preferred DropEffect'])
        print('Preferred DropEffect:', struct.unpack('<I', d[:4])[0] if d and len(d) >= 4 else d)
    else:
        print('Preferred DropEffect: MISSING')

    # 3) Shell IDList Array (CIDA)
    if 'Shell IDList Array' not in fmt_id:
        print('Shell IDList Array: MISSING'); sys.exit(2)
    cida = get_fmt(fmt_id['Shell IDList Array'])
    cidl = struct.unpack_from('<I', cida, 0)[0]
    offs = struct.unpack_from('<%dI' % (cidl + 1), cida, 4)
    print('CIDA bytes:', len(cida), 'cidl:', cidl, 'offsets:', offs)

    def pidl_at(off):
        # PIDL 长度：逐 ITEMID 走直到 2 字节 0 终止符
        pos = off
        while True:
            cb = struct.unpack_from('<H', cida, pos)[0]
            pos += 2
            if cb == 0:
                break
            pos += cb - 2
        return cida[off:pos], pos - off

    parent_bytes, parent_len = pidl_at(offs[0])
    child_bytes, child_len = pidl_at(offs[1])
    print('parent PIDL bytes:', parent_len, 'child PIDL bytes:', child_len)
    # 用 shell API 反解 PIDL
    parent_buf = ctypes.create_string_buffer(parent_bytes, len(parent_bytes))
    child_buf = ctypes.create_string_buffer(child_bytes, len(child_bytes))
    buf = ctypes.create_unicode_buffer(520)
    ok_parent = sh.SHGetPathFromIDListW(parent_buf, buf)
    print('parent PIDL ->', bool(ok_parent), repr(buf.value))
    combined = sh.ILCombine(parent_buf, child_buf)
    ok2 = sh.SHGetPathFromIDListW(combined, buf) if combined else False
    print('parent+child PIDL ->', bool(ok2), repr(buf.value))
    if combined:
        sh.ILFree(combined)
    ok = bool(ok2) and hdrop_path is not None and buf.value == hdrop_path
    print('CIDA_VALID:', 'YES' if ok else 'NO')
    sys.exit(0 if ok else 3)
finally:
    u32.CloseClipboard()
