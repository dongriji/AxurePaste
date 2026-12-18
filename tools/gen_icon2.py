# -*- coding: utf-8 -*-
"""纯 Python 生成 app.ico（不依赖 Pillow）：
蓝紫渐变圆角方块 + 白色字母 A + 右下角图片徽标（白色圆角块 + 山形 + 太阳）。
"""
import math, os, struct, zlib

OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "AxurePaste", "app.ico")
N = 256          # 目标基准尺寸
SS = 4           # 超采样倍数
M = N * SS


def clamp(v, a=0.0, b=1.0):
    return a if v < a else (b if v > b else v)


def smoothstep(e0, e1, x):
    t = clamp((x - e0) / (e1 - e0))
    return t * t * (3 - 2 * t)


def sd_round_rect(px, py, cx, cy, hw, hh, r):
    dx = abs(px - cx) - (hw - r)
    dy = abs(py - cy) - (hh - r)
    ax = max(dx, 0.0); ay = max(dy, 0.0)
    return math.hypot(ax, ay) + min(max(dx, dy), 0.0) - r


def sd_segment(px, py, ax, ay, bx, by):
    pax, pay = px - ax, py - ay
    bax, bay = bx - ax, by - ay
    h = clamp((pax * bax + pay * bay) / (bax * bax + bay * bay))
    return math.hypot(pax - bax * h, pay - bay * h)


def sd_convex_poly(px, py, pts):
    """凸多边形有符号距离（内部为负）。自动处理顺/逆时针。"""
    n = len(pts)
    area = 0.0
    for i in range(n):
        x1, y1 = pts[i]
        x2, y2 = pts[(i + 1) % n]
        area += x1 * y2 - x2 * y1
    sgn = 1.0 if area > 0 else -1.0
    dmax = -1e9
    dmin_edge = 1e9
    for i in range(n):
        ax, ay = pts[i]
        bx, by = pts[(i + 1) % n]
        ex, ey = bx - ax, by - ay
        ln = math.hypot(ex, ey)
        nx, ny = ey / ln * sgn, -ex / ln * sgn
        d = (px - ax) * nx + (py - ay) * ny
        if d > dmax:
            dmax = d
        se = sd_segment(px, py, ax, ay, bx, by)
        if se < dmin_edge:
            dmin_edge = se
    return dmax if dmax > 0 else -dmin_edge


# 字母 A 的几何（0..1 归一化坐标）
APEX = (0.435, 0.165)
FOOT_L = (0.225, 0.775)
FOOT_R = (0.645, 0.775)
R_LEG = 0.052
BAR_Y = 0.585
BAR_X0, BAR_X1 = 0.305, 0.565
R_BAR = 0.043

# 徽标几何（右下角）
B_CX, B_CY, B_HW, B_R = 0.735, 0.735, 0.158, 0.060

# 山形两个三角
MTN1 = [(0.606, 0.840), (0.676, 0.725), (0.744, 0.840)]
MTN2 = [(0.700, 0.840), (0.760, 0.700), (0.870, 0.840)]
SUN = (0.800, 0.662, 0.033)


def sample(u, v):
    """u,v ∈ [0,1]，返回 (r,g,b,a) 0..255。"""
    # 1) 背景圆角方块
    d_bg = sd_round_rect(u, v, 0.5, 0.5, 0.452, 0.452, 0.20)
    a_bg = 1.0 - smoothstep(-0.004, 0.004, d_bg)
    R = G = B = 0.0
    A = a_bg * 255.0
    if a_bg <= 0:
        return 0.0, 0.0, 0.0, 0.0

    t = clamp((u + v) / 2.0)
    c1 = (37, 99, 235)
    c2 = (124, 58, 237)
    R = c1[0] + (c2[0] - c1[0]) * t
    G = c1[1] + (c2[1] - c1[1]) * t
    B = c1[2] + (c2[2] - c1[2]) * t
    # 顶部轻微高光
    hl = 0.09 * (1.0 - v)
    R += (255 - R) * hl
    G += (255 - G) * hl
    B += (255 - B) * hl

    # 2) 白色字母 A
    dA = min(
        sd_segment(u, v, APEX[0], APEX[1], FOOT_L[0], FOOT_L[1]) - R_LEG,
        sd_segment(u, v, APEX[0], APEX[1], FOOT_R[0], FOOT_R[1]) - R_LEG,
        sd_segment(u, v, BAR_X0, BAR_Y, BAR_X1, BAR_Y) - R_BAR,
    )
    a_a = 1.0 - smoothstep(-0.006, 0.006, dA)
    if a_a > 0:
        R += (255 - R) * a_a
        G += (255 - G) * a_a
        B += (255 - B) * a_a

    # 3) 右下角图片徽标
    d_badge = sd_round_rect(u, v, B_CX, B_CY, B_HW, B_HW, B_R)
    a_bd = 1.0 - smoothstep(-0.005, 0.005, d_badge)
    if a_bd > 0:
        R += (255 - R) * a_bd
        G += (255 - G) * a_bd
        B += (255 - B) * a_bd

        # 山形（深靛蓝）
        d_m = min(sd_convex_poly(u, v, MTN1), sd_convex_poly(u, v, MTN2))
        a_m = (1.0 - smoothstep(-0.005, 0.005, d_m)) * a_bd
        if a_m > 0:
            R += (79 - R) * a_m
            G += (70 - G) * a_m
            B += (229 - B) * a_m
        # 太阳（橙色圆）
        d_s = math.hypot(u - SUN[0], v - SUN[1]) - SUN[2]
        a_s = (1.0 - smoothstep(-0.005, 0.005, d_s)) * a_bd
        if a_s > 0:
            R += (245 - R) * a_s
            G += (158 - G) * a_s
            B += (11 - B) * a_s

    return R, G, B, A


def render():
    print("sampling %dx%d ..." % (M, M), flush=True)
    buf = bytearray(M * M * 4)
    inv = 1.0 / M
    for y in range(M):
        v = (y + 0.5) * inv
        row = y * M * 4
        for x in range(M):
            u = (x + 0.5) * inv
            r, g, b, a = sample(u, v)
            i = row + x * 4
            buf[i] = int(clamp(r + 0.5, 0, 255))
            buf[i + 1] = int(clamp(g + 0.5, 0, 255))
            buf[i + 2] = int(clamp(b + 0.5, 0, 255))
            buf[i + 3] = int(clamp(a + 0.5, 0, 255))
        if y % 256 == 0:
            print("  row", y, flush=True)
    return buf


def box_down(buf, src_w, src_h, dst_w, dst_h):
    """区域平均缩放（alpha 加权）。返回 RGBA bytes。"""
    out = bytearray(dst_w * dst_h * 4)
    sx_ratio = src_w / dst_w
    sy_ratio = src_h / dst_h
    for dy in range(dst_h):
        y0 = dy * sy_ratio; y1 = (dy + 1) * sy_ratio
        idd = dy * dst_w * 4
        for dx in range(dst_w):
            x0 = dx * sx_ratio; x1 = (dx + 1) * sx_ratio
            sr = sg = sb = sa = wsum = 0.0
            iy0 = int(math.floor(y0)); iy1 = min(src_h, int(math.ceil(y1)))
            ix0 = int(math.floor(x0)); ix1 = min(src_w, int(math.ceil(x1)))
            for y in range(iy0, iy1):
                wy = min(y + 1, y1) - max(y, y0)
                if wy <= 0: continue
                row = y * src_w * 4
                for x in range(ix0, ix1):
                    wx = min(x + 1, x1) - max(x, x0)
                    if wx <= 0: continue
                    w = wx * wy
                    i = row + x * 4
                    a = buf[i + 3] / 255.0
                    sr += buf[i] * a * w
                    sg += buf[i + 1] * a * w
                    sb += buf[i + 2] * a * w
                    sa += a * w
                    wsum += w
            o = idd + dx * 4
            if sa > 1e-9 and wsum > 0:
                out[o] = int(clamp(sr / sa + 0.5, 0, 255))
                out[o + 1] = int(clamp(sg / sa + 0.5, 0, 255))
                out[o + 2] = int(clamp(sb / sa + 0.5, 0, 255))
                out[o + 3] = int(clamp(sa / wsum * 255.0 + 0.5, 0, 255))
    return out


def png_encode(w, h, rgba, opaque=False):
    if opaque:
        rgb = bytearray()
        for i in range(0, len(rgba), 4):
            rgb += rgba[i:i + 3]
        raw = bytearray()
        for y in range(h):
            raw.append(0)
            raw += rgb[y * w * 3:(y + 1) * w * 3]
        ct = 2
    else:
        raw = bytearray()
        for y in range(h):
            raw.append(0)
            raw += rgba[y * w * 4:(y + 1) * w * 4]
        ct = 6

    def chunk(tag, data):
        c = zlib.crc32(tag + data) & 0xffffffff
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", c)

    out = b"\x89PNG\r\n\x1a\n"
    out += chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, ct, 0, 0, 0))
    out += chunk(b"IDAT", zlib.compress(bytes(raw), 9))
    out += chunk(b"IEND", b"")
    return out


def main():
    big = render()
    base = box_down(big, M, M, N, N)
    print("base rendered", flush=True)
    sizes = [16, 24, 32, 48, 64, 128, 256]
    entries = []
    for s in sizes:
        rgba = bytes(base) if s == N else bytes(box_down(base, N, N, s, s))
        png = png_encode(s, s, rgba, opaque=(s == 256))
        entries.append((s, png))
        print("size", s, len(png), flush=True)
        if s == N:
            open(os.path.join(os.path.dirname(OUT), "icon_preview.png"), "wb").write(png)

    icondir = struct.pack("<HHH", 0, 1, len(entries))
    offset = 6 + 16 * len(entries)
    tables = b""
    blobs = b""
    for s, png in entries:
        b = 0 if s >= 256 else s
        tables += struct.pack("<BBBBHHII", b, b, 0, 0, 1, 32, len(png), offset)
        offset += len(png)
        blobs += png
    open(OUT, "wb").write(icondir + tables + blobs)
    print("written", OUT, os.path.getsize(OUT))


if __name__ == "__main__":
    main()
