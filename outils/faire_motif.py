# Prépare un motif (texture répétée) pour le fichier motifs.txt d'un pack de textures :
#   python -I faire_motif.py image <source.jpg|png> <sortie.png> <taille>   -> réduit, et rend raccordable si besoin
#   python -I faire_motif.py laine <sortie.png> <taille>                     -> tricot gris (fabriqué, pour les joueurs)
#   python -I faire_motif.py parchemin <sortie.png> <taille>                 -> papier ancien (fabriqué)
#   python -I faire_motif.py laiton <sortie.png> <taille>                    -> métal doré brossé (fabriqué)
# Raccordable : le bord droit continue le bord gauche, le haut continue le bas (pas de couture quand le motif se répète).
import sys
import numpy as np
from PIL import Image


def bruit(n, pente, graine, etire=1.0):
    """
    Bruit naturel raccordable : bruit blanc filtré en 1/f^pente dans le domaine des fréquences (la transformée de
    Fourier discrète est périodique, donc le résultat se répète sans couture). pente forte = taches larges et douces.
    etire > 1 : étiré à l'horizontale (stries).
    """
    rng = np.random.default_rng(graine)
    fy = np.fft.fftfreq(n)[:, None]
    fx = np.fft.fftfreq(n)[None, :] * etire   # fréquences en x atténuées : lent en x, rapide en y = stries horizontales
    f = np.sqrt(fx * fx + fy * fy)
    f[0, 0] = 1.0
    spectre = np.fft.fft2(rng.normal(size=(n, n))) / f ** pente
    spectre[0, 0] = 0
    out = np.real(np.fft.ifft2(spectre))
    out -= out.min()
    return out / max(out.max(), 1e-9)


def couture(a):
    """Écart moyen entre bords opposés, comparé à l'écart moyen entre voisins à l'intérieur (1 = invisible)."""
    a = a.astype(np.float64)
    bord = (np.abs(a[:, 0] - a[:, -1]).mean() + np.abs(a[0, :] - a[-1, :]).mean()) / 2
    dedans = (np.abs(np.diff(a, axis=1)).mean() + np.abs(np.diff(a, axis=0)).mean()) / 2
    return bord / max(dedans, 1e-9)


def raccorder(a):
    """Fondu avec l'image décalée d'une demi-taille : les bords deviennent continus."""
    n = a.shape[0]
    t = (np.arange(n) + 0.5) / n
    w1 = np.sin(np.pi * t) ** 0.7
    w = (w1[:, None] * w1[None, :])[..., None]
    dec = np.roll(np.roll(a, n // 2, axis=0), n // 2, axis=1)
    return a * w + dec * (1 - w)


def image(src, sortie, taille):
    im = Image.open(src).convert("RGB")
    c = min(im.size)
    im = im.crop(((im.width - c) // 2, (im.height - c) // 2, (im.width - c) // 2 + c, (im.height - c) // 2 + c))
    a = np.asarray(im.resize((taille, taille), Image.LANCZOS)).astype(np.float64)
    avant = couture(a)
    if avant > 1.25:   # au-delà, une ligne se devine quand le motif se répète
        a = raccorder(a)
    print("couture : %.2f -> %.2f (1 = invisible)" % (avant, couture(a)))
    Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)).save(sortie)


def laine(sortie, n):
    """Tricot : rangées de mailles en V, gris clair (pour multiplier les joueurs sans changer leur couleur)."""
    y, x = np.mgrid[0:n, 0:n].astype(np.float64)
    maille = n / 16.0                      # 16 mailles par côté
    rangee = n / 20.0                      # 20 rangées par côté (nombres entiers : pas de couture)
    u = (x % maille) / maille              # 0..1 dans une maille
    v = (y % rangee) / rangee
    # deux brins en V par maille
    gauche = np.abs((u - 0.25) * 2 - (v - 0.5) * 0.9)
    droite = np.abs((u - 0.75) * 2 + (v - 0.5) * 0.9)
    brin = np.minimum(gauche, droite)
    relief = np.clip(1 - brin * 1.6, 0, 1) ** 0.8
    grain = bruit(n, 0.8, 3)
    g = 0.74 + 0.22 * relief - 0.06 * grain
    a = np.clip(g * 255, 0, 255)
    Image.fromarray(np.dstack([a, a, a]).astype(np.uint8)).save(sortie)


def parchemin(sortie, n):
    taches = bruit(n, 2.2, 5)
    fibres = bruit(n, 0.6, 6)
    lum = 0.80 + 0.12 * taches - 0.05 * fibres
    base = np.array([238, 222, 180], dtype=np.float64) / 255
    sombre = np.array([196, 160, 104], dtype=np.float64) / 255
    k = np.clip((1 - taches) * 0.55, 0, 1)[..., None]
    rgb = (base * (1 - k) + sombre * k) * lum[..., None] / 0.86
    Image.fromarray(np.clip(rgb * 255, 0, 255).astype(np.uint8)).save(sortie)


def laiton(sortie, n):
    stries = bruit(n, 1.2, 9, etire=12.0)   # fines stries horizontales (métal brossé)
    reflets = bruit(n, 2.4, 11)              # grands reflets doux
    lum = 0.70 + 0.18 * stries + 0.16 * reflets
    or_clair = np.array([232, 196, 104], dtype=np.float64) / 255
    rgb = or_clair[None, None, :] * lum[..., None]
    Image.fromarray(np.clip(rgb * 255, 0, 255).astype(np.uint8)).save(sortie)


if __name__ == "__main__":
    q = sys.argv[1]
    if q == "image":
        image(sys.argv[2], sys.argv[3], int(sys.argv[4]))
    else:
        {"laine": laine, "parchemin": parchemin, "laiton": laiton}[q](sys.argv[2], int(sys.argv[3]))
        print("fabriqué :", sys.argv[2])
