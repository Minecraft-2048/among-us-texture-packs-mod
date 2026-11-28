# Planche d'aperçu des images d'un pack : chaque image agrandie au plus proche (gros pixels visibles), sur fond sombre,
# à la taille du sprite du jeu multipliée par un facteur. Usage : python -I apercu_pack.py <dossier du pack> <sortie.png> [facteur]
import os
import sys
from PIL import Image, ImageDraw

dossier, sortie = sys.argv[1], sys.argv[2]
f = float(sys.argv[3]) if len(sys.argv) > 3 else 2.0
images = [n for n in sorted(os.listdir(dossier)) if n.lower().endswith(".png")]
cases = []
for n in images:
    im = Image.open(os.path.join(dossier, n)).convert("RGBA")
    k = max(1, int(round(110 * f / max(im.size))))
    cases.append((n, im.resize((im.width * k, im.height * k), Image.NEAREST)))
cw = max(i.width for _, i in cases) + 16
ch = max(i.height for _, i in cases) + 34
cols = 5
lignes = (len(cases) + cols - 1) // cols
out = Image.new("RGBA", (cols * cw, lignes * ch), (40, 44, 52, 255))
d = ImageDraw.Draw(out)
for idx, (n, im) in enumerate(cases):
    x, y = (idx % cols) * cw, (idx // cols) * ch
    d.rectangle([x + 4, y + 4, x + cw - 5, y + ch - 25], outline=(90, 96, 110, 255))
    out.alpha_composite(im, (x + (cw - im.width) // 2, y + 8))
    d.text((x + 6, y + ch - 20), n[:-4], fill=(220, 220, 220, 255))
out.convert("RGB").save(sortie)
print(sortie, out.size)
