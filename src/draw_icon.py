"""Rebuild controller.ico and the WinUI title image with Pillow."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

root = Path(__file__).parent
scale = 4
size = 256 * scale


def box(*coords):
    return tuple(round(x * scale) for x in coords)


def path(start, *segments):
    result = [box(*start)]
    for a, b, end in segments:
        for n in range(1, 49):
            t = n / 48
            u = 1 - t
            result.append(box(*(u**3 * start[i] + 3*u*u*t*a[i] + 3*u*t*t*b[i] + t**3*end[i] for i in (0, 1))))
        start = end
    return result


def gradient(stops):
    colors = []
    for y in range(2 * size):
        t = y / (2 * size - 1)
        lo, hi = next((a, b) for a, b in zip(stops, stops[1:]) if a[0] <= t <= b[0])
        f = (t - lo[0]) / (hi[0] - lo[0])
        colors.append(tuple(round(x + (z-x)*f) for x,z in zip(lo[1], hi[1])))
    line = Image.new("RGB", (1, 2*size))
    line.putdata(colors)
    return line.transform((size,size), Image.Transform.AFFINE, (0,0,0,0.55,1.25,0)).convert("RGBA")


tile = Image.new("L",(size,size))
ImageDraw.Draw(tile).rounded_rectangle(box(6,6,250,250), 60*scale, fill=255)
icon = gradient([(0,(56,226,246)),(.38,(21,123,246)),(.70,(54,62,218)),(1,(88,35,197))])
icon.putalpha(tile)
gloss = Image.new("RGBA",icon.size)
d = ImageDraw.Draw(gloss)
d.rounded_rectangle(box(8,8,248,248),58*scale,outline=(244,255,255,65),width=2*scale)
d.polygon(path((9,166),((88,177),(146,75),(245,96)),((190,105),(124,205),(9,218))),fill=(148,226,255,29))
gloss.putalpha(Image.composite(gloss.getchannel("A"),Image.new("L",icon.size),tile))
icon = Image.alpha_composite(icon,gloss)
pad = Image.new("L",icon.size)
outline = path((128,70),((91,70),(70,56),(52,91)),((43,109),(30,166),(39,183)),
               ((49,202),(65,195),(85,171)),((94,160),(101,157),(114,157)),
               ((124,157),(132,157),(142,157)),((155,157),(162,160),(171,171)),
               ((191,195),(207,202),(217,183)),((226,166),(213,109),(204,91)),
               ((186,56),(165,70),(128,70)))
ImageDraw.Draw(pad).polygon(outline,fill=255)
shadow=Image.new("RGBA",icon.size,(12,18,98,0))
shadow.putalpha(pad.filter(ImageFilter.GaussianBlur(6*scale)).point(lambda x: int(.40*x)))
icon.alpha_composite(shadow,(0,9*scale))
base=Image.new("RGBA",icon.size,(162,211,255,255))
base.putalpha(pad)
icon.alpha_composite(base,(0,6*scale))
face=gradient([(0,(255,255,255)),(.44,(252,254,255)),(1,(194,226,255))])
face.putalpha(pad)
icon.alpha_composite(face)
d=ImageDraw.Draw(icon)
for bounds in [(62,107,108,121),(78,91,92,137)]:
    d.rounded_rectangle(box(*bounds),5*scale,fill="#163A97")
for x,y,c in [(156,125,"#1051BD"),(184,102,"#6242D9")]:
    d.ellipse(box(x-11,y-11,x+11,y+11),fill=c)
d.rounded_rectangle(box(116,81,140,87),3*scale,fill="#13B2F0")
icon.resize((256,256),Image.Resampling.LANCZOS).save(root/"controller.png")
sizes = [(n,n) for n in (16,20,24,32,40,48,64,96,128,256)]
icon.save(root/"controller.ico",sizes=sizes,bitmap_format="bmp")
print(sorted(Image.open(root/"controller.ico").ico.sizes()))
