# 生成 mihome.ico：品牌蓝圆角方块 + 白色双向箭头（与导航「互传」图标同源）
# 逐尺寸绘制（超采样后 LANCZOS 缩小），小尺寸单独加粗，避免 16px 糊成一团
import sys
from PIL import Image, ImageDraw, ImageOps

OUT = sys.argv[1] if len(sys.argv) > 1 else "mihome.ico"
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]


def render(size: int) -> Image.Image:
    s = max(size * 8, 256)
    pad = s * 0.04
    radius = s * 0.225

    # 左上 → 右下的蓝色渐变
    g = Image.linear_gradient("L").rotate(-90, expand=True).resize((s, s), Image.BICUBIC)
    bg = ImageOps.colorize(g, black=(0x2F, 0x79, 0xFF), white=(0x7C, 0xB2, 0xFF)).convert("RGB")

    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle(
        [pad, pad, s - pad, s - pad], radius=radius, fill=255
    )

    icon = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    icon.paste(bg, (0, 0), mask)

    d = ImageDraw.Draw(icon)
    white = (255, 255, 255, 255)

    # 小尺寸把笔触与箭头放大，保住可辨识度
    if size <= 24:
        w = s * 0.100
        gap = 0.300
        head = 0.105
        span_l, span_r = 0.215, 0.785
    elif size <= 48:
        w = s * 0.082
        gap = 0.285
        head = 0.100
        span_l, span_r = 0.230, 0.775
    else:
        w = s * 0.064
        gap = 0.275
        head = 0.095
        span_l, span_r = 0.245, 0.775

    cy_up = s * (0.5 - gap / 2)
    cy_dn = s * (0.5 + gap / 2)
    x_l, x_r = s * span_l, s * span_r
    h = s * head

    def stroke(points):
        d.line(points, fill=white, width=int(w), joint="curve")
        for px, py in (points[0], points[-1]):
            d.ellipse([px - w / 2, py - w / 2, px + w / 2, py + w / 2], fill=white)

    # 上行向右：横线 + 「>」
    stroke([(x_l, cy_up), (x_r - w * 0.15, cy_up)])
    stroke([(x_r - h, cy_up - h), (x_r, cy_up), (x_r - h, cy_up + h)])

    # 下行向左：横线 + 「<」
    stroke([(x_r, cy_dn), (x_l + w * 0.15, cy_dn)])
    stroke([(x_l + h, cy_dn - h), (x_l, cy_dn), (x_l + h, cy_dn + h)])

    return icon.resize((size, size), Image.LANCZOS)


frames = [render(n) for n in SIZES]
master = frames[-1]
master.save(OUT, format="ICO", sizes=[(n, n) for n in SIZES], append_images=frames[:-1])

# 预览：浅底 / 深底各一行，放大到 96 便于肉眼检查
padpx = 12
cell = 96
sheet = Image.new("RGB", (len(SIZES) * (cell + padpx) + padpx, 2 * (cell + padpx) + padpx), (245, 245, 247))
dark = Image.new("RGB", sheet.size, (32, 34, 38))
for idx, fr in enumerate(frames):
    x = padpx + idx * (cell + padpx)
    for row, canvas in enumerate((sheet, dark)):
        y = padpx + row * (cell + padpx)
        big = fr.resize((cell, cell), Image.NEAREST if fr.width <= 32 else Image.LANCZOS)
        canvas.paste(big, (x, y), big)
sheet.save(OUT + ".preview.png")
dark.save(OUT + ".preview-dark.png")
print("wrote", OUT, "sizes", SIZES)
