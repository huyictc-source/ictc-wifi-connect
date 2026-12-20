# BRIEF: rasterize the ICTC Wi-Fi icon geometry (rounded navy square, three teal arcs,
# white dot, phone outline) into a PNG preview and the Windows .ico. Edit geometry here,
# never hand-patch pixels; SVG source of truth sits beside this script.
from PIL import Image, ImageDraw
import math, os
HERE = os.path.dirname(os.path.abspath(__file__))
NAVY, NAVY_D = (18, 63, 88), (13, 49, 68)
TEAL, TEAL_D = (127, 214, 210), (8, 127, 131)

def render(size: int) -> Image.Image:
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    s = size / 512.0
    # background rounded square with subtle two-tone
    r = int(112 * s)
    d.rounded_rectangle([int(16*s), int(16*s), int(496*s), int(496*s)], radius=r, fill=NAVY_D)
    d.pieslice([int(16*s), int(16*s), int(496*s), int(400*s)], 180, 270, fill=NAVY)
    # clip pieslice to rounded rect by drawing rounded rect border overlay of same fill
    d.rounded_rectangle([int(16*s), int(16*s), int(496*s), int(496*s)], radius=r, outline=(0,0,0,0), width=0)
    # wifi arcs
    cx, cy = 256 * s, 300 * s
    for radius, width in ((47, 30), (117, 34), (187, 38)):
        rr = radius * s
        ww = max(1, int(width * s))
        half = rr / math.sqrt(2)
        box = [cx - rr, cy - rr, cx + rr, cy + rr]
        d.arc(box, 225, 315, fill=TEAL, width=ww)
    # center dot
    dr = int(30 * s)
    d.ellipse([cx - dr, cy - dr, cx + dr, cy + dr], fill=(255, 255, 255))
    # phone outline bottom-right
    if size >= 48:
        pw, ph = int(100*s), int(120*s)
        px, py = int(352*s), int(330*s)
        d.rounded_rectangle([px, py, px+pw, py+ph], radius=max(2, int(18*s)), fill=NAVY_D, outline=TEAL_D, width=max(1, int(12*s)))
        d.rounded_rectangle([px+int(20*s), py+int(22*s), px+int(80*s), py+int(88*s)], radius=max(1,int(6*s)), fill=NAVY)
        d.ellipse([px+int(44*s)-max(1,int(6*s)), py+int(98*s)-max(1,int(6*s)), px+int(44*s)+max(1,int(6*s)), py+int(98*s)+max(1,int(6*s))], fill=TEAL)
    return img

def main():
    preview = render(512)
    preview.save(os.path.join(HERE, "icon-preview.png"))
    sizes = [256, 128, 64, 48, 32, 24, 16]
    frames = [render(s) for s in sizes]
    out_ico = os.path.normpath(os.path.join(HERE, "..", "..", "windows", "ICTC.WifiConnect", "Assets", "app.ico"))
    os.makedirs(os.path.dirname(out_ico), exist_ok=True)
    frames[0].save(out_ico, format="ICO", append_images=frames[1:], sizes=[(s, s) for s in sizes])
    print("wrote", os.path.join(HERE, "icon-preview.png"), "and", out_ico)

if __name__ == "__main__":
    main()
