# Outils pour faire des packs

Scripts Python (3.10 ou plus, avec Pillow et numpy : `pip install pillow numpy`) utilisés pour faire les packs
d'exemple. Ils ne lisent aucune image du jeu par eux-mêmes : ils travaillent sur les images que tu leur donnes (une
planche faite par une IA d'images, ou les images d'origine copiées par F3 + O).

## Redessiner les objets d'une carte (comme `Neon-carte`)

1. En jeu, réglage `ExportDesOriginaux = true`, une partie d'Entraînement sur la carte, puis **F3 + O** : les images
   d'origine des objets arrivent dans `BepInEx/packs-de-textures/_originaux/<carte>/`, avec `objets.txt`.
2. `python planches_objets.py auto <dossier des originaux> <dossier des planches>` range les objets affichés dans des
   planches carrées de 1024 px sur fond noir (1, 4, 9 ou 16 objets par planche selon leur taille) et note la place de
   chacun dans `planche-NN.json`.
3. Chaque planche est redessinée par une IA d'images qui garde la mise en page (Gemini, par exemple), avec une demande
   du genre : « Redraw this exact image in a glowing neon style. Keep everything exactly where it is, with exactly the
   same shapes, sizes, outlines and orientation [...] Keep the black background black. No text. »
4. `python planches_objets.py couper planche-NN.json <image redessinée> <dossier du pack>` recoupe chaque objet à sa
   taille et à la transparence exacte de son original (avec un petit recalage si l'IA a décalé un objet), et l'écrit
   `<sprite>.png`.

Le mod dessine ensuite chaque image dans la forme exacte du sprite d'origine, ce qui cache les morceaux d'objets
voisins que contenait son rectangle (réglage `FormeDOrigine`).

## Les autres scripts

| Script | Rôle |
|---|---|
| `decouper_planche.py` | Découpe une planche d'icônes faite par une IA (fond uni, magenta par exemple) en images de sprites aux bonnes proportions. Pixel art : retrouve la grille des gros pixels ; `--lisse` : bords doux. |
| `faire_motif.py` | Prépare un motif raccordable pour `motifs.txt` (réduit et rend raccordable une texture, ou fabrique laine, parchemin, laiton). |
| `apercu_pack.py` | Planche d'aperçu de toutes les images d'un pack. |
| `zipper_pack.py` | Fait le `.zip` d'un pack (avec des chemins en `/`, comme le veut le format). |

Chaque script décrit ses arguments en tête de fichier.
