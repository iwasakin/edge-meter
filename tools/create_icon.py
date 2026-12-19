"""Build the original Edge Meter icon at native sizes, plus an editable SVG."""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1] / "Assets"
ROOT.mkdir(exist_ok=True)
GREEN = "#37DEA7"
YELLOW = "#FFC14D"
RED = "#FF5167"


def render(size):
    scale = 4
    canvas = Image.new("RGBA", (size * scale, size * scale))
    draw = ImageDraw.Draw(canvas)

    def box(bounds, radius, fill, outline=None, width=1):
        draw.rounded_rectangle(
            [round(v * size * scale) for v in bounds],
            radius=round(radius * size * scale),
            fill=fill, outline=outline, width=max(1, round(width * scale)),
        )

    box((.035, .035, .965, .965), .22, "#0C1217", "#34434D", max(.6, size / 256))
    for x, active in ((.265, 5), (.555, 3)):
        for row in range(5):
            color = (GREEN if row < 3 else YELLOW if row == 3 else RED) if row < active else "#25353C"
            y = .735 - row * .125
            box((x, y, x + .18, y + .082), .015, color)
    return canvas.resize((size, size), Image.Resampling.LANCZOS)


sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = {size: render(size) for size in sizes}
images[256].save(ROOT / "edge-meter.png")
images[256].save(ROOT / "edge-meter.ico", format="ICO", sizes=[(s, s) for s in sizes],
                 append_images=[images[s] for s in sizes if s != 256])
svg = ['<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256">',
       '<rect x="9" y="9" width="238" height="238" rx="56" fill="#0C1217" stroke="#34434D" stroke-width="2"/>']
for x, active in ((.265, 5), (.555, 3)):
    for row in range(5):
        color = (GREEN if row < 3 else YELLOW if row == 3 else RED) if row < active else "#25353C"
        svg.append(f'<rect x="{x*256:.2f}" y="{(.735-row*.125)*256:.2f}" width="46.08" height="20.992" rx="3.84" fill="{color}"/>')
svg.append('</svg>')
(ROOT / "edge-meter.svg").write_text("\n".join(svg), encoding="utf-8")

with Image.open(ROOT / "edge-meter.ico") as icon:
    assert icon.ico.sizes() == {(s, s) for s in sizes}
    for size in sizes:
        assert icon.ico.getimage((size, size)).size == (size, size)
print("Icon created and verified:", ", ".join(str(s) for s in sizes))
