# Planches d'objets à faire redessiner par une IA d'images (Gemini...), puis découpe des objets redessinés.
#
#   python -I planches_objets.py faire <dossier des originaux> <dossier des planches> [--max N] [--grille 3] [--seuls a,b]
#       range les images d'origine (export F3 + O du mod) dans des planches carrées de 1024 px, fond noir, une grille de
#       cases ; écrit planche-NN.png et planche-NN.json (place de chaque objet).
#   python -I planches_objets.py couper <planche.json> <image redessinée> <dossier du pack> [--fond 0.0]
#       recoupe chaque objet de la planche redessinée à la forme exacte de son original (contour et transparence), à sa
#       taille d'origine, et l'écrit <sprite>.png dans le dossier du pack. Petit recalage automatique si l'IA a décalé
#       un objet de quelques pixels.
import json
import os
import sys
import numpy as np
from PIL import Image

TAILLE = 1024


def lire_objets(dossier):
    """objets.txt de l'export : fichier, sprite, taille, texture, objets, affichés, premier objet."""
    objets = []
    with open(os.path.join(dossier, "objets.txt"), encoding="utf-8-sig") as f:
        for l in f:
            if l.startswith("#") or not l.strip():
                continue
            c = l.rstrip("\r\n").split("\t")
            if len(c) < 7:
                continue
            objets.append({"fichier": c[0], "sprite": c[1], "texture": c[3], "objets": int(c[4]), "affiches": int(c[5]), "chemin": c[6]})
    return objets


def auto(origines, sortie):
    """Planches de tous les objets affichés sur la carte, groupés par taille : 1, 4, 9 ou 16 par planche."""
    objets = [o for o in lire_objets(origines) if o["affiches"] > 0 and "shadow" not in o["sprite"].lower() and "~" not in o["fichier"]]
    groupes = {1: [], 2: [], 3: [], 4: []}
    for o in objets:
        im = Image.open(os.path.join(origines, o["fichier"]))
        m = max(im.size)
        groupes[1 if m >= 700 else 2 if m >= 300 else 3 if m >= 120 else 4].append(o)
    n = 0
    for grille, liste in groupes.items():
        if liste:
            n = faire(origines, sortie, 0, grille, None, liste, n)
    print("%d planches" % n)


def faire(origines, sortie, maxi, grille, seuls, objets=None, n=0):
    os.makedirs(sortie, exist_ok=True)
    if objets is None:
        objets = lire_objets(origines)
    if seuls:
        voulus = [s.lower() for s in seuls]
        objets = [o for o in objets if o["sprite"].lower() in voulus]
    cases = []
    for o in objets:
        chemin = os.path.join(origines, o["fichier"])
        if "~" in o["fichier"] or not os.path.exists(chemin):
            continue   # « nom~2 » : un autre sprite du même nom (un pack remplace par le nom : le premier suffit)
        im = Image.open(chemin).convert("RGBA")
        a = np.asarray(im)[:, :, 3]
        if (a > 16).sum() < 60:   # vide ou presque (ombre, lueur...)
            continue
        cases.append((o, im))
    cases = cases[:maxi] if maxi else cases
    par = grille * grille
    for debut in range(0, len(cases), par):
        lot = cases[debut:debut + par]
        cote = TAILLE // grille
        marge = max(8, cote // 14)
        planche = Image.new("RGB", (TAILLE, TAILLE), (0, 0, 0))
        places = []
        for k, (o, im) in enumerate(lot):
            cx, cy = (k % grille) * cote, (k // grille) * cote
            dispo = cote - 2 * marge
            f = min(dispo / im.width, dispo / im.height)
            w, h = max(1, round(im.width * f)), max(1, round(im.height * f))
            x, y = cx + (cote - w) // 2, cy + (cote - h) // 2
            petit = im.resize((w, h), Image.LANCZOS)
            planche.paste(petit, (x, y), petit)
            places.append({"sprite": o["sprite"], "fichier": o["fichier"], "x": x, "y": y, "l": w, "h": h,
                           "largeur": im.width, "hauteur": im.height})
        n += 1
        base = os.path.join(sortie, "planche-%02d" % n)
        planche.save(base + ".png")
        with open(base + ".json", "w", encoding="utf-8") as f:
            json.dump({"origines": os.path.abspath(origines), "taille": TAILLE, "places": places}, f, ensure_ascii=False, indent=1)
        print("%s.png : %s" % (os.path.basename(base), ", ".join(p["sprite"] for p in places)))
    return n


def recaler(res, orig_a, x, y, w, h, rayon=10):
    """Décalage (dx, dy) qui fait le mieux coïncider la forme de l'original et ce que l'IA a dessiné (pixels non noirs)."""
    lum = res.astype(np.float32).max(axis=2)
    masque = (orig_a > 0.5).astype(np.float32)
    best, meilleur = (0, 0), -1e9
    H, W = lum.shape
    for dy in range(-rayon, rayon + 1, 2):
        for dx in range(-rayon, rayon + 1, 2):
            x0, y0 = x + dx, y + dy
            if x0 < 0 or y0 < 0 or x0 + w > W or y0 + h > H:
                continue
            zone = lum[y0:y0 + h, x0:x0 + w] / 255.0
            score = (zone * masque).sum() - 0.6 * (zone * (1 - masque)).sum()
            if score > meilleur:
                meilleur, best = score, (dx, dy)
    return best


def couper(fichier_json, image, pack):
    with open(fichier_json, encoding="utf-8") as f:
        d = json.load(f)
    res = Image.open(image).convert("RGB")
    k = res.width / d["taille"]
    if abs(res.height / d["taille"] - k) > 0.01:
        print("attention : l'image redessinée n'est pas carrée (%d x %d)" % res.size)
    res = res.resize((d["taille"], d["taille"]), Image.LANCZOS) if res.width != d["taille"] else res
    r = np.asarray(res)
    os.makedirs(pack, exist_ok=True)
    for p in d["places"]:
        orig = Image.open(os.path.join(d["origines"], p["fichier"])).convert("RGBA")
        petit_a = np.asarray(orig.resize((p["l"], p["h"]), Image.LANCZOS))[:, :, 3].astype(np.float32) / 255.0
        dx, dy = recaler(r, petit_a, p["x"], p["y"], p["l"], p["h"])
        x, y = p["x"] + dx, p["y"] + dy
        morceau = Image.fromarray(r[y:y + p["h"], x:x + p["l"]].copy())
        # à la taille d'origine, avec la transparence exacte de l'original
        grand = morceau.resize((p["largeur"], p["hauteur"]), Image.LANCZOS).convert("RGBA")
        g = np.asarray(grand).copy()
        g[:, :, 3] = np.asarray(orig)[:, :, 3]
        nom = p["fichier"]
        Image.fromarray(g).save(os.path.join(pack, nom))
        print("  %s (%d x %d)%s" % (nom, p["largeur"], p["hauteur"], "" if (dx, dy) == (0, 0) else " recalé de %d, %d" % (dx, dy)))


if __name__ == "__main__":
    a = sys.argv
    if a[1] == "auto":
        auto(a[2], a[3])
    elif a[1] == "faire":
        maxi = int(a[a.index("--max") + 1]) if "--max" in a else 0
        grille = int(a[a.index("--grille") + 1]) if "--grille" in a else 3
        seuls = a[a.index("--seuls") + 1].split(",") if "--seuls" in a else None
        faire(a[2], a[3], maxi, grille, seuls)
    elif a[1] == "couper":
        couper(a[2], a[3], a[4])
