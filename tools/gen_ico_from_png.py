# -*- coding: utf-8 -*-
"""由一张 PNG 生成 AxurePaste/app.ico（纯 Python 解码 PNG，不依赖 Pillow）：
用法: python tools/gen_ico_from_png.py <源图.png>   （缺省读项目根目录 icon.png）
1) 解码 PNG -> RGBA；2) 从四角泛洪把白色背景变透明；3) 面积平均缩放；4) 写多尺寸 ICO（PNG 条目）。
"""
import os, struct, sys, zlib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'icon.png')
OUT_DIR = os.path.join(ROOT, 'AxurePaste')
OUT_ICO = os.path.join(OUT_DIR, 'app.ico')
OUT_PREVIEW = os.path.join(OUT_DIR, 'icon_preview.png')


def read_png(path):
    data = open(path, 'rb').read()
    assert data[:8] == b'\x89PNG\r\n\x1a\n'
    pos = 8
    idat = b''
    w = h = bd = ct = None
    while pos < len(data):
        ln, = struct.unpack('>I', data[pos:pos + 4]); tag = data[pos + 4:pos + 8]
        payload = data[pos + 8:pos + 8 + ln]; pos += 12 + ln
        if tag == b'IHDR':
            w, h, bd, ct, cm, fm, im = struct.unpack('>IIBBBBB', payload)
            assert bd == 8 and ct in (2, 6) and cm == 0 and fm == 0 and im == 0, (bd, ct, cm, fm, im)
        elif tag == b'IDAT':
            idat += payload
        elif tag == b'IEND':
            break
    ch = 3 if ct == 2 else 4
    raw = zlib.decompress(idat)
    stride = w * ch
    out = bytearray(h * stride)  # 反滤波后的原始扫描行
    prev = bytearray(stride)
    pos = 0
    for y in range(h):
        ft = raw[pos]; pos += 1
        line = bytearray(raw[pos:pos + stride]); pos += stride
        if ft == 1:
            for i in range(ch, stride):
                line[i] = (line[i] + line[i - ch]) & 0xFF
        elif ft == 2:
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 0xFF
        elif ft == 3:
            for i in range(stride):
                a = line[i - ch] if i >= ch else 0
                line[i] = (line[i] + ((a + prev[i]) >> 1)) & 0xFF
        elif ft == 4:
            for i in range(stride):
                a = line[i - ch] if i >= ch else 0
                b = prev[i]
                c = prev[i - ch] if i >= ch else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                pr = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                line[i] = (line[i] + pr) & 0xFF
        out[y * stride:(y + 1) * stride] = line
        prev = line
    # 转 RGBA
    rgba = bytearray(w * h * 4)
    if ch == 3:
        for i in range(w * h):
            rgba[i * 4:i * 4 + 3] = out[i * 3:i * 3 + 3]
            rgba[i * 4 + 3] = 255
    else:
        rgba[:] = out
    return w, h, rgba


def make_corners_transparent(w, h, rgba):
    """从四角泛洪：近白色且低饱和的连通区域 alpha 置 0。"""
    def is_bg(i):
        r, g, b = rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2]
        return r >= 212 and g >= 212 and b >= 212 and (b - r) <= 70 and (max(r, g, b) - min(r, g, b)) <= 70
    visited = bytearray(w * h)
    stack = [(0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1)]
    changed = 0
    while stack:
        x, y = stack.pop()
        if x < 0 or y < 0 or x >= w or y >= h:
            continue
        idx = y * w + x
        if visited[idx]:
            continue
        visited[idx] = 1
        if not is_bg(idx):
            continue
        rgba[idx * 4 + 3] = 0
        changed += 1
        stack.append((x + 1, y)); stack.append((x - 1, y)); stack.append((x, y + 1)); stack.append((x, y - 1))
    return changed


def box_down(buf, src_w, src_h, dst_w, dst_h):
    out = bytearray(dst_w * dst_h * 4)
    sx = src_w / dst_w; sy = src_h / dst_h
    for dy in range(dst_h):
        y0 = dy * sy; y1 = (dy + 1) * sy
        idd = dy * dst_w * 4
        for dx in range(dst_w):
            x0 = dx * sx; x1 = (dx + 1) * sx
            sr = sg = sb = sa = wsum = 0.0
            iy0 = int(y0); iy1 = min(src_h, int(y1) + 1)
            ix0 = int(x0); ix1 = min(src_w, int(x1) + 1)
            for y in range(iy0, iy1):
                wy = min(y + 1, y1) - max(y, y0)
                if wy <= 0: continue
                row = y * src_w * 4
                for x in range(ix0, ix1):
                    wx = min(x + 1, x1) - max(x, x0)
                    if wx <= 0: continue
                    wgt = wx * wy
                    i = row + x * 4
                    a = buf[i + 3] / 255.0
                    sr += buf[i] * a * wgt; sg += buf[i + 1] * a * wgt; sb += buf[i + 2] * a * wgt
                    sa += a * wgt; wsum += wgt
            o = idd + dx * 4
            if sa > 1e-9 and wsum > 0:
                out[o] = min(255, int(sr / sa + 0.5)); out[o + 1] = min(255, int(sg / sa + 0.5)); out[o + 2] = min(255, int(sb / sa + 0.5))
                out[o + 3] = min(255, int(sa / wsum * 255.0 + 0.5))
    return out


def png_encode(w, h, rgba):
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        raw += rgba[y * w * 4:(y + 1) * w * 4]
    def chunk(tag, d):
        c = zlib.crc32(tag + d) & 0xffffffff
        return struct.pack('>I', len(d)) + tag + d + struct.pack('>I', c)
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(bytes(raw), 9)) + chunk(b'IEND', b'')


def main():
    w, h, rgba = read_png(SRC)
    print('decoded', w, h, flush=True)
    changed = make_corners_transparent(w, h, rgba)
    print('transparent bg pixels:', changed, '(%.1f%%)' % (100.0 * changed / (w * h)), flush=True)
    base = box_down(rgba, w, h, 256, 256)
    open(OUT_PREVIEW, 'wb').write(png_encode(256, 256, base))
    sizes = [16, 24, 32, 48, 64, 128, 256]
    entries = []
    for s in sizes:
        buf = base if s == 256 else box_down(base, 256, 256, s, s)
        entries.append((s, png_encode(s, s, buf)))
    icondir = struct.pack('<HHH', 0, 1, len(entries))
    offset = 6 + 16 * len(entries)
    tables = b''; blobs = b''
    for s, png in entries:
        b = 0 if s >= 256 else s
        tables += struct.pack('<BBBBHHII', b, b, 0, 0, 1, 32, len(png), offset)
        offset += len(png); blobs += png
    open(OUT_ICO, 'wb').write(icondir + tables + blobs)
    print('written', OUT_ICO, os.path.getsize(OUT_ICO), flush=True)


if __name__ == '__main__':
    main()
