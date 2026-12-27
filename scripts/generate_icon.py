"""Generates the application icon (rounded indigo tile with a download arrow).

Run with a Python that has Pillow:  python scripts/generate_icon.py
"""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "src" / "YoutubeDownloader.App" / "Assets"
ASSETS.mkdir(parents=True, exist_ok=True)

S = 1024
START = (88, 86, 236)
END = (138, 92, 246)


def lerp(a: int, b: int, t: float) -> int:
    return int(round(a + (b - a) * t))


# Diagonal gradient
gradient = Image.new("RGBA", (S, S))
px = gradient.load()
for y in range(S):
    for x in range(S):
        t = (x + y) / (2 * (S - 1))
        px[x, y] = (lerp(START[0], END[0], t), lerp(START[1], END[1], t), lerp(START[2], END[2], t), 255)

# Rounded-square mask with a soft inner highlight
mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle([40, 40, S - 40, S - 40], radius=224, fill=255)
icon = Image.new("RGBA", (S, S), (0, 0, 0, 0))
icon.paste(gradient, (0, 0), mask)

draw = ImageDraw.Draw(icon)
# subtle highlight in the top-left corner
highlight = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ImageDraw.Draw(highlight).ellipse([-260, -360, 780, 420], fill=(255, 255, 255, 26))
highlight.putalpha(Image.composite(highlight.getchannel("A"), Image.new("L", (S, S), 0), mask))
icon = Image.alpha_composite(icon, highlight)
draw = ImageDraw.Draw(icon)

WHITE = (255, 255, 255, 255)
# Arrow shaft
draw.rounded_rectangle([450, 158, 574, 470], radius=34, fill=WHITE)
# Arrow head (triangle with a slightly rounded look)
draw.polygon([(286, 408), (738, 408), (512, 704)], fill=WHITE)
draw.ellipse([272, 394, 316, 438], fill=WHITE)
draw.ellipse([708, 394, 752, 438], fill=WHITE)

# Tray: open-top "U" made of thick rounded lines
line_width = 54
for cx, cy in [(270, 728), (754, 728), (270, 812), (754, 812)]:
    draw.ellipse([cx - line_width // 2, cy - line_width // 2, cx + line_width // 2, cy + line_width // 2], fill=WHITE)
draw.line([(270, 728), (270, 812)], fill=WHITE, width=line_width)
draw.line([(754, 728), (754, 812)], fill=WHITE, width=line_width)
draw.line([(270, 812), (754, 812)], fill=WHITE, width=line_width)
draw.line([(270, 760), (270, 812), (754, 812), (754, 760)], fill=WHITE, width=line_width, joint="curve")

# Crop transparent padding so small sizes use the whole canvas
icon = icon.crop((40, 40, S - 40, S - 40))
master = icon.resize((256, 256), Image.LANCZOS)
master.save(ASSETS / "app.ico", format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
master.save(ASSETS / "app-icon.png")
print("Wrote", ASSETS / "app.ico")
