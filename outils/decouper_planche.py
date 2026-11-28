# Découpe une planche d'icônes en pixel art (fond uni, par exemple magenta) faite par un générateur d'images, et en fait
# les images d'un pack de textures pour le mod « Packs de textures » d'Among Us.
#  - retrouve la grille des « gros pixels » voulus par l'image (taille et décalage), puis lit un pixel par case :
#    l'icône redevient du vrai pixel art, net, sans le flou ni les petites bavures du générateur ;
#  - retire le fond (couleur du fond à plus ou moins une tolérance) ;
#  - met chaque icône aux proportions du sprite du jeu (taille lue dans liste-des-sprites.txt), en haut de l'image : le
#    bas reste libre pour le nom du bouton que le jeu écrit par-dessus.
# Aucune image du jeu n'est lue : seulement la planche fournie et des tailles.
#
# Usage : python -I decouper_planche.py <planche.png> <dossier du pack> <colonnes>x<lignes> <case>=<sprite>:<l>x<h>[:<haut>] ...
#   <case> : numéro de la case (1 = en haut à gauche, de gauche à droite puis de haut en bas)
#   <l>x<h> : taille du sprite du jeu en pixels ; <haut> : part de la hauteur pour l'icône (0.75 par défaut, 1 = tout)
#   sprite « pack » : icône du pack (64 x 64, toute la place)
import sys
import os
import numpy as np
from PIL import Image

PIXEL_PAR_ART = 3.0   # un gros pixel du pack = 3 pixels du sprite du jeu


def fond_de(img):
    """Couleur du fond : la plus fréquente sur le bord de l'image."""
    bord = np.concatenate([img[0], img[-1], img[:, 0], img[:, -1]]).reshape(-1, 3)
    q = (bord // 8).astype(np.int32)
    cles = q[:, 0] * 1024 + q[:, 1] * 32 + q[:, 2]
    v, n = np.unique(cles, return_counts=True)
    c = v[np.argmax(n)]
    sel = bord[cles == c]
    return sel.mean(axis=0)


def masque_fond(img, fond, tol=70.0):
    d = np.sqrt(((img.astype(np.float32) - fond[None, None, :]) ** 2).sum(axis=2))
    return d < tol


def taille_pixel(img, masque):
    """Taille (et décalage) des gros pixels : là où les changements de couleur tombent le plus souvent sur la grille."""
    f = img.astype(np.float32)
    gx = np.abs(np.diff(f, axis=1)).sum(axis=2)
    gy = np.abs(np.diff(f, axis=0)).sum(axis=2)
    ex = (gx > 60) & ~(masque[:, 1:] & masque[:, :-1])
    ey = (gy > 60) & ~(masque[1:, :] & masque[:-1, :])
    xs = np.nonzero(ex)[1].astype(np.float64) + 1.0
    ys = np.nonzero(ey)[0].astype(np.float64) + 1.0
    pos = np.concatenate([xs, ys])
    if len(pos) < 50:
        return None
    if len(pos) > 400000:
        pos = np.random.default_rng(1).choice(pos, 400000, replace=False)
    meilleur, best = None, -1.0
    for s in np.arange(4.0, 24.0, 0.02):
        a = 2 * np.pi * pos / s
        r = np.hypot(np.cos(a).mean(), np.sin(a).mean())   # 1 = tous les bords sur la grille
        if r > best + 1e-9:
            best, meilleur = r, s
    s = meilleur
    a = 2 * np.pi * pos / s
    dec = (np.arctan2(np.sin(a).mean(), np.cos(a).mean()) / (2 * np.pi) * s) % s
    return s, dec, best


def echantillonner(img, masque, x0, y0, x1, y1, s, dx, dy):
    """Un pixel par case de la grille (médiane du centre de la case) ; transparent si la case est surtout du fond."""
    # première case entièrement dans la zone
    gx0 = int(np.ceil((x0 - dx) / s)); gx1 = int(np.floor((x1 - dx) / s))
    gy0 = int(np.ceil((y0 - dy) / s)); gy1 = int(np.floor((y1 - dy) / s))
    w, h = max(1, gx1 - gx0), max(1, gy1 - gy0)
    out = np.zeros((h, w, 4), np.uint8)
    m = max(1, int(s * 0.25))
    for j in range(h):
        for i in range(w):
            cx = dx + (gx0 + i + 0.5) * s
            cy = dy + (gy0 + j + 0.5) * s
            xa, xb = int(cx - s / 2 + m), int(cx + s / 2 - m)
            ya, yb = int(cy - s / 2 + m), int(cy + s / 2 - m)
            xa, ya = max(xa, 0), max(ya, 0)
            xb, yb = min(max(xb, xa + 1), img.shape[1]), min(max(yb, ya + 1), img.shape[0])
            bloc = img[ya:yb, xa:xb].reshape(-1, 3)
            mb = masque[ya:yb, xa:xb].reshape(-1)
            if mb.mean() > 0.5:
                continue
            px = bloc[~mb] if (~mb).any() else bloc
            out[j, i, :3] = np.median(px, axis=0)
            out[j, i, 3] = 255
    return out


def rogner(rgba):
    a = rgba[:, :, 3] > 0
    if not a.any():
        return rgba
    ys, xs = np.nonzero(a)
    return rgba[ys.min():ys.max() + 1, xs.min():xs.max() + 1]


def nettoyer(rgba):
    """Retire les pixels isolés (bavures) : un pixel opaque sans voisin opaque."""
    a = rgba[:, :, 3] > 0
    p = np.pad(a, 1)
    voisins = sum(np.roll(np.roll(p, di, 0), dj, 1)[1:-1, 1:-1] for di in (-1, 0, 1) for dj in (-1, 0, 1)
                  if (di, dj) != (0, 0))
    seul = a & (voisins == 0)
    rgba = rgba.copy()
    rgba[seul] = 0
    return rgba


def placer(icone, lw, lh, haut):
    """
    Icône (gros pixels) dans une image aux proportions du sprite lw x lh, centrée en largeur, dans la partie haute.
    Jamais réduite (une réduction au plus proche fait sauter des rangées de pixels) : si elle ne tient pas, c'est l'image
    qui grandit (gros pixels un peu plus fins à l'écran pour ce bouton-là).
    """
    ih, iw = icone.shape[:2]
    f = 1.0
    while True:
        W = max(1, int(round(lw / PIXEL_PAR_ART * f)))
        H = max(1, int(round(lh / PIXEL_PAR_ART * f)))
        zone_h = max(1, int(round(H * haut)))
        if iw <= W - 2 and ih <= zone_h - 1:
            break
        f += 0.02
    out = np.zeros((H, W, 4), np.uint8)
    x = (W - iw) // 2
    y = max(1, (zone_h - ih) // 2) if haut < 1.0 else (H - ih) // 2
    out[y:y + ih, x:x + iw] = icone
    return out


def extraire_lisse(img, fond, x0, y0, x1, y1, t0=45.0, t1=120.0):
    """
    Zone d'une image lisse (pas du pixel art) : transparence selon la distance à la couleur du fond (bords doux), et la
    couleur du fond retirée des pixels de bord (pas de liseré magenta).
    """
    x0, y0 = max(0, int(x0)), max(0, int(y0))
    x1, y1 = min(img.shape[1], int(x1)), min(img.shape[0], int(y1))
    z = img[y0:y1, x0:x1].astype(np.float32)
    d = np.sqrt(((z - fond[None, None, :]) ** 2).sum(axis=2))
    a = np.clip((d - t0) / (t1 - t0), 0.0, 1.0)
    c = (z - (1.0 - a)[..., None] * fond[None, None, :]) / np.maximum(a, 1e-3)[..., None]
    out = np.zeros(z.shape[:2] + (4,), np.uint8)
    out[..., :3] = np.clip(c, 0, 255).astype(np.uint8)
    out[..., 3] = (a * 255).astype(np.uint8)
    out[a <= 0] = 0
    return out


def placer_lisse(icone, lw, lh, haut, finesse=2.0):
    """Image lisse : à finesse x la taille du sprite, l'icône agrandie ou réduite (filtre doux) pour remplir la zone."""
    W, H = int(round(lw * finesse)), int(round(lh * finesse))
    zone_h = int(round(H * haut))
    ih, iw = icone.shape[:2]
    k = min((W - 2) / iw, (zone_h - 2) / ih)
    nw, nh = max(1, int(round(iw * k))), max(1, int(round(ih * k)))
    im = Image.fromarray(icone, "RGBA").convert("RGBa").resize((nw, nh), Image.LANCZOS).convert("RGBA")
    out = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    y = (zone_h - nh) // 2 if haut < 1.0 else (H - nh) // 2
    out.alpha_composite(im, ((W - nw) // 2, max(0, y)))
    return np.array(out)


def sans_magenta(rgba):
    """Pixels encore proches du fond magenta (bord flou d'un dessin) : transparents."""
    r, g, b = (rgba[:, :, i].astype(np.int32) for i in range(3))
    m = ((r > 150) & (b > 150) & (g < 110) & (np.abs(r - b) < 90)) | ((r > 200) & (g < 70) & (b > 110))
    rgba = rgba.copy()
    rgba[m] = 0
    return rgba


def main():
    lisse = "--lisse" in sys.argv   # image lisse (pas du pixel art) : bords doux, image à 2 x la taille du sprite
    args = [a for a in sys.argv if a != "--lisse"]
    sys.argv = args
    planche, dossier, grille = sys.argv[1], sys.argv[2], sys.argv[3]
    cols, lignes = (int(v) for v in grille.lower().split("x"))
    img = np.array(Image.open(planche).convert("RGB"))
    H, W = img.shape[:2]
    fond = fond_de(img)
    masque = masque_fond(img, fond)
    print("planche %d x %d, fond %s, %.0f %% de fond" % (W, H, fond.round().astype(int).tolist(), 100 * masque.mean()))
    s, dec = 1.0, 0.0
    if not lisse:
        t = taille_pixel(img, masque)
        if t is None:
            sys.exit("pas assez de détails pour trouver les gros pixels")
        s, dec, qualite = t
        print("gros pixels : %.2f px (décalage %.2f, accord avec la grille %.2f)" % (s, dec, qualite))
    os.makedirs(dossier, exist_ok=True)
    cw, ch = W / cols, H / lignes
    for arg in sys.argv[4:]:
        case, reste = arg.split("=", 1)
        parts = reste.split(":")
        nom, taille = parts[0], parts[1]
        haut = float(parts[2]) if len(parts) > 2 else 0.75
        eclat = float(parts[3]) if len(parts) > 3 else 0.0   # % de clarté en plus (états survolé / choisi d'un bouton)
        lw, lh = (int(v) for v in taille.lower().split("x"))
        n = int(case) - 1
        cx0, cy0 = (n % cols) * cw, (n // cols) * ch
        # zone de l'icône dans sa case
        sous = ~masque[int(cy0):int(cy0 + ch), int(cx0):int(cx0 + cw)]
        ys, xs = np.nonzero(sous)
        if len(xs) == 0:
            print("  case %s vide" % case)
            continue
        x0, x1 = cx0 + xs.min() - s, cx0 + xs.max() + 1 + s
        y0, y1 = cy0 + ys.min() - s, cy0 + ys.max() + 1 + s
        if lisse:
            art = rogner(extraire_lisse(img, fond, x0 - 2, y0 - 2, x1 + 2, y1 + 2))
            if nom == "pack":
                fin = placer_lisse(art, 64, 64, 1.0, 2.0)   # 128 x 128 : l'écran des packs la dessine lisse
            else:
                fin = placer_lisse(art, lw, lh, haut)
            if eclat:
                rgb = fin[:, :, :3].astype(np.float32)
                fin = fin.copy()
                fin[:, :, :3] = np.clip(rgb + (255.0 - rgb) * (eclat / 100.0), 0, 255).astype(np.uint8)
            chemin = os.path.join(dossier, nom + ".png")
            Image.fromarray(fin, "RGBA").save(chemin)
            print("  %s : %d x %d -> %s (sprite du jeu %d x %d)" % (nom, fin.shape[1], fin.shape[0], chemin, lw, lh))
            continue
        art = rogner(nettoyer(sans_magenta(echantillonner(img, masque, x0, y0, x1, y1, s, dec, dec))))
        if nom == "pack":
            # icône carrée, gros pixels tels quels (l'écran des packs dessine net une icône de 64 px ou moins)
            fin = placer(art, 96, 96, 1.0)
        else:
            fin = placer(art, lw, lh, haut)
        if eclat:
            rgb = fin[:, :, :3].astype(np.float32)
            rgb = rgb + (255.0 - rgb) * (eclat / 100.0)   # vers le blanc, sans changer la transparence
            fin = fin.copy()
            fin[:, :, :3] = np.clip(rgb, 0, 255).astype(np.uint8)
        chemin = os.path.join(dossier, nom + ".png")
        Image.fromarray(fin, "RGBA").save(chemin)
        print("  %s : icône %d x %d gros pixels -> %s (%d x %d, sprite du jeu %d x %d)"
              % (nom, art.shape[1], art.shape[0], chemin, fin.shape[1], fin.shape[0], lw, lh))


if __name__ == "__main__":
    main()
