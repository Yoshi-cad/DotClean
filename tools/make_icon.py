# DotClean のアイコンを描く (要 Pillow): python tools/make_icon.py
# ごみ箱に入った昔ながらの一体型 Mac 風コンピューター。Apple のロゴは使わない。
import os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
S = 2048                       # 大きく描いて縮小する
K = S / 256
INK = (38, 50, 72, 255)


def draw(small):
    """small=True は 32px 以下用。線を太くし、細部を省く。"""
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    lw = 13 if small else 7

    def rr(d, box, r, fill, outline=INK, w=lw):
        d.rounded_rectangle([v * K for v in box], r * K, fill, outline, int(w * K) if outline else 0)

    def line(d, pts, w, fill=INK):
        p = [(x * K, y * K) for x, y in pts]
        d.line(p, fill, int(w * K), joint="curve")
        for x, y in (p[0], p[-1]):
            d.ellipse([x - w * K / 2, y - w * K / 2, x + w * K / 2, y + w * K / 2], fill)

    # コンピューター (少し傾けて、ごみ箱へ落ちる途中に見せる)
    mac = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(mac)
    if small:
        rr(d, (54, 8, 202, 200), 18, (244, 235, 214, 255))
        rr(d, (76, 32, 180, 112), 8, (120, 200, 245, 255), w=9)
        line(d, [(108, 58), (108, 76)], 13)
        line(d, [(148, 58), (148, 76)], 13)
    else:
        rr(d, (60, 10, 196, 190), 16, (244, 235, 214, 255))
        rr(d, (78, 28, 178, 106), 9, (120, 200, 245, 255), w=6)
        line(d, [(111, 48), (111, 60)], 7)
        line(d, [(145, 48), (145, 60)], 7)
        line(d, [(129, 50), (129, 71), (123, 71)], 5)
        d.arc([106 * K, 62 * K, 150 * K, 92 * K], 25, 155, INK, int(6 * K))
        line(d, [(140, 121), (176, 121)], 6)
    mac = mac.rotate(9, Image.BICUBIC, center=(128 * K, 110 * K))
    img.alpha_composite(mac)

    # ごみ箱
    d = ImageDraw.Draw(img)
    body = [(42, 140), (214, 140), (198, 246), (58, 246)]
    d.polygon([(x * K, y * K) for x, y in body], (46, 160, 110, 255))
    line(d, body + [body[0]], lw)
    for top, bottom in (((92, 172), (97, 220)), ((128, 172), (128, 220)), ((164, 172), (159, 220))):
        line(d, [top, bottom], 13 if small else 9, (214, 245, 228, 255))
    rr(d, (26, 122, 230, 154), 12, (74, 194, 138, 255))
    return img


big, tiny = draw(False), draw(True)
sizes = [256, 128, 64, 48, 40, 32, 24, 20, 16]
frames = [(tiny if n <= 32 else big).resize((n, n), Image.LANCZOS) for n in sizes]
frames[0].save(os.path.join(ROOT, "DotClean.ico"), sizes=[(n, n) for n in sizes], append_images=frames[1:])
os.makedirs(os.path.join(ROOT, "docs"), exist_ok=True)
frames[0].save(os.path.join(ROOT, "docs", "icon.png"))
