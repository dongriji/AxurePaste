# -*- coding: utf-8 -*-
"""Shell 视角验证剪贴板：OleGetClipboard -> SHCreateShellItemArrayFromDataObject。
Windows 11 资源管理器的粘贴判定走的就是这条「把剪贴板数据对象解析成 Shell 项」的路径。
先对真实 Shell 复制的文件（对照组）验证方法有效，再测本工具写入的剪贴板。
"""
import ctypes, os, sys, uuid
from ctypes import wintypes

ole32 = ctypes.WinDLL('ole32')
sh = ctypes.WinDLL('shell32')

ole32.CoInitializeEx(None, 2)
ole32.OleGetClipboard.argtypes = [ctypes.POINTER(ctypes.c_void_p)]
ole32.OleGetClipboard.restype = ctypes.c_long
sh.SHCreateShellItemArrayFromDataObject.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p)]
sh.SHCreateShellItemArrayFromDataObject.restype = ctypes.c_long


def slot(com_ptr, index):
    obj = ctypes.cast(com_ptr, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p)))
    return obj[0][index]


def call(addr, restype, *argtypes):
    return ctypes.WINFUNCTYPE(restype, *argtypes)(addr)


def main():
    pdo = ctypes.c_void_p()
    hr = ole32.OleGetClipboard(ctypes.byref(pdo))
    print('OleGetClipboard hr=0x%08X pdo=%s' % (hr & 0xFFFFFFFF, hex(pdo.value) if pdo.value else None))
    if hr != 0 or not pdo.value:
        return 2

    iid = ctypes.create_string_buffer(uuid.UUID('b63ea76d-1f85-456f-a19c-48159efa858b').bytes_le, 16)  # IID_IShellItemArray
    arr = ctypes.c_void_p()
    hr = sh.SHCreateShellItemArrayFromDataObject(pdo, ctypes.cast(iid, ctypes.c_void_p), ctypes.byref(arr))
    print('SHCreateShellItemArrayFromDataObject hr=0x%08X arr=%s' % (hr & 0xFFFFFFFF, hex(arr.value) if arr.value else None))
    if hr != 0 or not arr.value:
        print('SHELL_SEES_ITEMS: NO')
        return 1

    get_count = call(slot(arr, 7), ctypes.c_long, ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint))
    n = ctypes.c_uint(0)
    hr = get_count(arr, ctypes.byref(n))
    print('IShellItemArray::GetCount hr=0x%08X count=%d' % (hr & 0xFFFFFFFF, n.value))

    get_item = call(slot(arr, 8), ctypes.c_long, ctypes.c_void_p, ctypes.c_uint, ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p))
    iid_item = ctypes.create_string_buffer(uuid.UUID('43826d1e-e718-42ee-bc55-a1e261c37bfe').bytes_le, 16)  # IID_IShellItem
    for i in range(n.value):
        item = ctypes.c_void_p()
        hr = get_item(arr, i, ctypes.cast(iid_item, ctypes.c_void_p), ctypes.byref(item))
        if hr != 0 or not item.value:
            print('  item[%d] GetItemAt failed 0x%08X' % (i, hr & 0xFFFFFFFF)); continue
        get_dn = call(slot(item, 5), ctypes.c_long, ctypes.c_void_p, ctypes.c_int, ctypes.POINTER(ctypes.c_wchar_p))
        name = ctypes.c_wchar_p()
        hr = get_dn(item, 0x80058000, ctypes.byref(name))  # SIGDN_FILESYSPATH
        p = name.value if hr == 0 else None
        print('  item[%d] -> %s  exists=%s' % (i, p, os.path.exists(p) if p else None))
        rel = lambda ptr: call(slot(ptr, 2), ctypes.c_ulong, ctypes.c_void_p)(ptr)
        rel(item)

    print('SHELL_SEES_ITEMS: YES')
    rel = lambda ptr: call(slot(ptr, 2), ctypes.c_ulong, ctypes.c_void_p)(ptr)
    rel(arr)
    rel(pdo)
    return 0


sys.exit(main())
