# Fait le .zip d'un pack de textures (chemins avec « / », comme le veut le format .zip ; l'outil de PowerShell 5.1 met des « \ »).
# Usage : python -I zipper_pack.py <dossier du pack> <sortie.zip>
import os
import sys
import zipfile

dossier, sortie = sys.argv[1], sys.argv[2]
tmp = sortie + ".nouveau"
n = 0
with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for racine, _, fichiers in os.walk(dossier):
        for f in sorted(fichiers):
            chemin = os.path.join(racine, f)
            z.write(chemin, os.path.relpath(chemin, dossier).replace(os.sep, "/"))
            n += 1
os.replace(tmp, sortie)
print("%s : %d fichiers, %d octets" % (sortie, n, os.path.getsize(sortie)))
