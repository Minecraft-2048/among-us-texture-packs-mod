# Packs de textures — mod Among Us

Petit mod **client** pour Among Us (Windows, BepInEx 6) : des **packs de textures à la manière de Minecraft**. Un pack
est un dossier (ou un fichier `.zip`) d'images PNG nommées comme les sprites du jeu ; chaque image remplace à l'écran le
sprite qui porte son nom, à la même place et à la même taille. On choisit les packs actifs et leur ordre dans le jeu,
dans **Réglages > Graphismes > Packs de textures**, et **F3 + T** les recharge sans quitter le jeu. Il est indépendant
d'[AmongUs3D](https://github.com/Minecraft-2048/among-us-3d-mod), et marche aussi avec lui (la vue 3D est peinte avec la
carte remplacée).

*Mod de fan non officiel, sans lien avec Innersloth.*

> This mod is not affiliated with Among Us or Innersloth LLC, and the content contained therein is not endorsed or
> otherwise sponsored by Innersloth LLC. Portions of the materials contained herein are property of Innersloth LLC.
> © Innersloth LLC.

[![Vidéo de présentation : The Skeld avant et après les packs Neon et Neon-carte](docs/video.jpg)](https://github.com/Minecraft-2048/among-us-texture-packs-mod/releases/download/v1.0.1/video-packs.mp4)

*Vidéo de présentation, 56 s : cliquer sur l'image la télécharge (27 Mo). On y voit les packs `Neon` et `Neon-carte`
choisis dans les réglages, puis The Skeld avant et après.*

Les autres joueurs n'ont rien à installer : le mod ne change que l'affichage de ton jeu.

## Installation

### Le plus simple : l'installateur

Télécharger [`InstallateurPacks.exe`](../../releases/latest/download/InstallateurPacks.exe) (Windows 10 ou 11, 88 Ko,
rien d'autre à installer), le lancer, puis « Installer ». Il trouve Among Us (Xbox / Microsoft Store, Steam, Epic, ou un
dossier choisi), reconnaît la version 64 ou 32 bits, installe BepInEx 6 s'il manque, puis le mod, et propose les packs
d'exemple.

- Il ne télécharge que depuis [builds.bepinex.dev](https://builds.bepinex.dev) (BepInEx, build be.735, empreinte
  SHA-256 contrôlée) et depuis ce dépôt GitHub (mod et packs, empreintes contrôlées). Il n'écrit que dans le dossier du
  jeu et ne lance rien d'autre.
- Il refuse d'installer si Among Us est ouvert, garde les réglages, les packs et les autres mods, et « Retirer le mod »
  n'enlève que le mod.
- Le programme n'est pas signé : Windows peut afficher « Windows a protégé votre ordinateur ». Choisir « Informations
  complémentaires » puis « Exécuter quand même ». Son code est dans [`installateur/`](installateur) (`compiler.ps1`
  pour le compiler soi-même).
- Le premier lancement du jeu après l'installation est plus long (1 à 3 minutes, l'écran peut rester noir) : BepInEx
  prépare ses fichiers.
- Essayé sur la version Xbox et sur des faux dossiers de jeu ; les versions Steam et Epic n'ont pas été essayées.

### À la main

1. Installer [BepInEx 6 IL2CPP](https://builds.bepinex.dev/projects/bepinex_be) (version be.735) dans le dossier du
   jeu.
2. Télécharger `AmongUsPacks.dll` (ou le zip) dans les [versions publiées](../../releases) et le mettre dans
   `Among Us/BepInEx/plugins/` (le zip s'extrait directement dans le dossier du jeu).
3. Lancer le jeu une fois : il crée le dossier `BepInEx/packs-de-textures/` et le fichier de réglages
   `BepInEx/config/fr.mods.amongus.packs.cfg`.
4. Mettre un pack dans `BepInEx/packs-de-textures/` (un dossier, ou un fichier `.zip` tel quel), puis le choisir dans
   **Réglages > Graphismes > Packs de textures** (voir plus bas).

Version Xbox / Microsoft Store : le dossier est `C:\XboxGames\Among Us\Content\BepInEx\packs-de-textures` (le journal
de BepInEx peut afficher un chemin en `C:\Program Files\WindowsApps\...` : c'est le même dossier). Le bouton « Ouvrir le
dossier des packs » de l'écran des packs ouvre directement le bon dossier.

Essayé sur la version Microsoft Store / Xbox d'Among Us (2026.9.29) ; les versions Steam et Epic n'ont pas été
essayées.

## Packs d'exemple

Dans les [versions publiées](../../releases), à déposer tels quels (en `.zip`) dans le dossier des packs :

| Pack | Contenu |
|---|---|
| `Pixel-retro.zip` | Boutons d'action et du menu en jeu redessinés en pixel art (images faites avec ChatGPT). |
| `Neon.zip` | Boutons d'action en tuiles néon (images faites avec ChatGPT), et le **chat** et les **écrans des tâches** des 5 cartes en néon. |
| `Chalet.zip` | Motifs : salles en parquet, murs en pierre, joueurs en laine, chat en parchemin, menus en laiton (textures faites avec Gemini). |
| `Volcan.zip` | Motifs : sols de basalte fissuré de lave, murs d'obsidienne, joueurs couverts de cendre, menus en cuivre (Gemini). |
| `Neon-carte.zip` | Les salles, murs, meubles et panneaux de **The Skeld** redessinés en néon (Gemini), objet par objet. D'autres cartes viendront. |
| `Coussins.zip` | Les **5 cartes** en tissu rembourré et capitonné avec coutures, joueurs en velours côtelé, chat en coton, menus en velours rose, boutons en coussins brodés (calculé, sans IA). |
| `Bonbons.zip` | Les **5 cartes** en sucre d'orge brillant (rose et lavande, couleurs acidulées, contours en chocolat, vermicelles), joueurs rayés, chat en sucre glace, boutons en bonbons (calculé, sans IA). |
| `Vitrail.zip` | Les **5 cartes** en verre coloré serti de plomb, joueurs sertis de plomb, chat en verre dépoli, menus en vitrail, boutons en médaillons de vitrail (calculé, sans IA). |
| `Futuriste.zip` | Les **5 cartes** en métal blanc et cyan à panneaux hexagonaux, joueurs en armure, chat en verre glacé, menus en acier, boutons holographiques (calculé, sans IA). |
| `Croquis.zip` | Les **5 cartes** dessinées au crayon sur papier crème, joueurs hachurés, chat sur cahier, menus en carton, boutons sur fiches (calculé, sans IA). |
| `Bande-dessinee.zip` | Les **5 cartes** en bande dessinée (couleurs franches, trames de points, encre noire), joueurs en trame d'imprimerie, chat en bulles, menus jaunes à points, boutons en cases de BD (calculé, sans IA). |
| `Aquarelle.zip` | Les **5 cartes** peintes à l'aquarelle sur papier (lavis, taches à bord net, bords plus foncés, encre sépia), joueurs en lavis, chat sur papier à grain, menus en lavis bleu, boutons en taches d'aquarelle (calculé, sans IA). |
| `Glace.zip` | Les **5 cartes** gelées (glace bleutée et fissurée, reflets, givre au bord des surfaces, neige sur le haut des objets), joueurs en couches de glace, chat en givre, menus en glace bleu nuit, boutons en glaçons enneigés (calculé, sans IA). |
| `Jungle.zip` | Les **5 cartes** envahies par la jungle (mousse dans les recoins et en plaques, lianes feuillues, couleurs vieillies), joueurs en tenue de camouflage rayée, chat sur feuille claire, menus en mousse, réglages en écorce, boutons en pierre moussue (calculé, sans IA). |
| `Palais.zip` | Les **5 cartes** en marbre et or (dalles de marbre veiné, marbre noir veiné d'or, moulures dorées), joueurs en satin rayé, chat sur marbre blanc, menus à la feuille d'or, réglages en marbre vert, boutons en médaillons de marbre cerclés d'or (calculé, sans IA). |

Les packs se combinent : par exemple `Neon-carte` pour la carte et `Neon` pour les boutons.

`Neon-carte`, l'interface de `Neon` (chat, écrans des tâches), et les cartes et les boutons du haut de l'écran de
`Coussins`, `Bonbons`, `Vitrail`, `Futuriste`, `Croquis`, `Bande-dessinee`, `Aquarelle`, `Glace`, `Jungle` et `Palais` sont faits d'après les images du jeu (chaque image redessinée) : ces images restent
celles d'Innersloth, redessinées par des fans ; ces packs sont partagés
gratuitement, sans but commercial, et seront retirés à la demande d'Innersloth. Les autres packs, les boutons de
`Neon` et les boutons d'action de ces dix packs ne contiennent aucune image du jeu.

## Choisir les packs dans le jeu

Au menu principal (**Réglages**) comme en partie (la **roue dentée** en haut à droite) : onglet **Graphismes**, bouton
**Packs de textures**, sous « Secousse de l'écran ». L'écran s'ouvre à la place des onglets, comme celui de Minecraft :

- **À gauche, les packs disponibles** : tous les dossiers et fichiers `.zip` du dossier des packs, avec leur icône
  (`pack.png`), leur nom et leur description (`pack.txt`). **Cliquer un pack le fait passer à droite.**
- **À droite, les packs sélectionnés**, appliqués dans cet ordre : celui du haut passe avant les autres. Un pack ajouté
  arrive en haut. Les **flèches ▲ ▼** changent l'ordre, et **cliquer un pack le renvoie à gauche**.
- **Ouvrir le dossier des packs** ouvre l'Explorateur sur le dossier : un `.zip` (ou un dossier) déposé dedans apparaît
  tout seul dans la liste de gauche, sans fermer l'écran.
- **Terminé** applique le choix et revient à l'onglet Graphismes : les images d'origine reviennent, puis les packs
  choisis sont appliqués (comme F3 + T). Fermer les réglages directement (la croix au menu principal ; en partie, un
  clic à côté du panneau ou la roue dentée) applique aussi le choix.

Le choix est enregistré dans `PacksActifs` (fichier de réglages, voir plus bas) : on peut aussi l'écrire à la main.

## Format d'un pack

```
BepInEx/packs-de-textures/
├── liste-des-sprites.txt        ← écrite par F3 + L : noms et tailles des sprites du jeu
├── MonPack/
│   ├── pack.txt                 ← facultatif : une ligne de description, affichée sous le nom du pack
│   ├── pack.png                 ← facultatif : icône du pack dans l'écran des packs (image carrée)
│   ├── motifs.txt               ← facultatif : motifs (voir plus bas)
│   ├── motifs/                  ← images des motifs
│   ├── room_cafeteria.png       ← remplace le sprite « room_cafeteria »
│   └── interface/               ← sous-dossiers libres, pour ranger les images
│       └── ...
└── AutrePack.zip                ← un pack peut aussi être une archive .zip (même contenu)
```

- **Nom de l'image** = nom du sprite + `.png` (majuscules et minuscules indifférentes). Les caractères interdits dans
  les noms de fichiers (`\ / : * ? " < > |`) s'écrivent `_`.
- **Taille libre** : le mod garde la taille à l'écran et le point d'attache (pivot) du sprite d'origine. Une image de
  64 x 64 à la place d'un sprite de 256 x 256 occupe la même place avec de gros pixels ; une image de 512 x 512, la même
  place en plus fin. Gardez les **proportions** du sprite (rapport largeur / hauteur) : sinon l'image est réduite pour
  tenir à sa place, et le journal le signale.
- **Forme** : les objets des cartes ne sont pas des rectangles (le jeu les découpe en polygones dans de grandes
  planches, et le rectangle d'un objet contient des morceaux de ses voisins). Pour ces objets, le mod dessine l'image du
  pack dans la forme du sprite d'origine (réglage `FormeDOrigine`) : ce qui dépasse de l'objet n'est pas dessiné. Un
  sprite seul dans son rectangle (une icône, un bouton) garde toute l'image du pack, même avec une autre silhouette.
- **Transparence** : les PNG avec canal alpha (transparence) sont gérés.
- **Cadres étirés** (sprites « en 9 parties », comme certains fonds de boutons) : leurs bords sont mis à l'échelle de
  l'image.
- **Texture entière** : une image nommée comme une *texture* (3e colonne de la liste) remplace d'un coup tous les sprites
  découpés dans cette texture, chacun à sa place dans l'image. L'image peut être plus grande ou plus petite que la
  texture d'origine, mais doit garder ses proportions : sinon elle ne remplace pas la texture (elle ne vaut que pour le
  sprite du même nom ; utile quand un sprite porte le nom d'une texture, comme `security`). Dans un même pack, l'image
  d'un sprite passe avant celle de sa texture.
- **Même nom dans plusieurs textures** : des sprites différents portent parfois le même nom (`room_storage` sur The
  Skeld et sur Polus, `dropship_panel` sur The Skeld et au salon...). Une image nommée `<sprite>@<texture>.png` (par
  exemple `room_storage@Admin-Comms-Elec-Engine-Halls-Shields-Storage.png`) ne remplace que le sprite de ce nom
  découpé dans cette texture ; elle passe avant `<sprite>.png`. La liste des sprites (F3 + L) montre la texture de
  chacun.
- **Ordre des packs** : comme dans Minecraft, le premier pack de la liste passe avant les autres ; les packs suivants
  complètent avec les images que les premiers n'ont pas.
- **Icône** : `pack.png`, à la racine du pack (ou dans son seul dossier, pour un `.zip` qui contient un dossier), est
  l'icône du pack dans l'écran des packs ; elle ne remplace aucun sprite. Une image carrée, par exemple 64 x 64 ou
  128 x 128. Sans `pack.png`, l'écran affiche la première lettre du nom sur un carré de couleur.

## Motifs : habiller la carte, les joueurs, le chat et les menus

Redessiner une salle entière à la bonne forme est difficile. Un pack peut donc aussi fournir des **motifs** : une
texture (bois, pierre, tissu, métal...) que le mod **répète sur la forme du dessin d'origine**. Le contour et la
transparence de l'original sont gardés, et selon le mode, ses ombres et ses traits aussi. Le mod lit la forme
directement dans le jeu.

Les motifs se rangent dans un dossier `motifs/` du pack (ces images ne remplacent aucun sprite par leur nom), et un
fichier `motifs.txt`, à la racine du pack, dit quoi habiller :

```
# cibles = image [teinter|remplacer|multiplier] [x2] [60%] [net]
room_* *_floor hallway_* = motifs/bois.png teinter
*_walls *_walltop = motifs/pierre.png teinter 85%
texture:PlayerAnimations = motifs/laine.png multiplier
chatBase chatBar chatTextBubble = motifs/parchemin.png
buttonEnterText buttonClick = motifs/laiton.png
```

- **Cibles** : noms de sprites, séparés par des espaces ; `*` remplace n'importe quelle suite de lettres (`room_*` =
  toutes les salles de The Skeld). `texture:Nom` vise tous les sprites d'une texture (`texture:PlayerAnimations` = le
  corps des joueurs : immobile, marche, échelles, aérations...).
- **Modes** :
  - `teinter` (par défaut) : les couleurs du motif, éclaircies ou assombries comme l'original. Les ombres, les traits
    et les dessins de l'original restent visibles. Pour les sols, les murs, les cadres.
  - `remplacer` : le motif seul, découpé à la forme de l'original.
  - `multiplier` : original × motif. Avec un motif **gris**, seule la lumière change : c'est le mode des **joueurs**,
    que le jeu continue de colorier (un motif coloré fausserait leurs couleurs).
- `60%` : force du motif (mélangé à 40 % d'original) ; `x2` : motif deux fois plus gros ; `net` : gros pixels nets.
- Le motif est répété depuis le coin bas gauche de chaque sprite : une image **raccordable** (le bord droit continue le
  bord gauche, le haut continue le bas) évite les coutures.
- La première règle qui vise un sprite l'emporte. Une image nommée comme le sprite passe avant un motif du même pack ;
  entre packs, l'ordre des packs décide.

## Faire un pack

- **F3 + L** écrit (ou complète) `BepInEx/packs-de-textures/liste-des-sprites.txt` avec les sprites chargés à ce
  moment-là. Appuyez dessus au menu, dans le salon, sur chaque carte, une tâche ouverte, pendant une réunion... : la
  liste s'allonge à chaque fois. Le fichier s'ouvre dans un tableur (colonnes séparées par des tabulations) : nom du
  sprite (nom à donner à l'image), taille en pixels, texture d'origine et sa taille, place dans la texture, pixels par
  unité, `affiché` (vu sur un objet visible), pack actif qui le remplace, scènes et cartes où il était chargé.
- **F3 + O** (seulement si `ExportDesOriginaux = true`) copie l'image d'origine de chaque objet de la carte en cours, et
  de ses étapes d'animation, dans `BepInEx/packs-de-textures/_originaux/<carte>/`, avec `objets.txt` (la liste) et
  `formes.txt` (le polygone de chaque sprite), puis celles de l'interface (fenêtres des tâches de la carte, chat) dans
  `_originaux/Interface/`. C'est le point de départ pour redessiner les objets à la main ou avec une IA d'images.
  **Ces images appartiennent à Innersloth** : elles servent à faire ses propres packs.
- Le dossier [`outils/`](outils) contient les scripts Python utilisés pour les packs d'exemple : planches d'objets à
  faire redessiner par une IA et découpe du résultat à la forme exacte de chaque objet, découpe d'une planche d'icônes,
  motifs raccordables, aperçu et `.zip` d'un pack.
- `JournalDetaille = true` écrit chaque remplacement dans `BepInEx/LogOutput.log`.
- Un outil peut aussi piloter le mod sans clavier : une ligne dans `BepInEx/packs-commandes.txt` (lu chaque seconde,
  réponse `PACKS|commande|résultat` dans le journal) : `recharger`, `liste`, `originaux [carte|interface]`,
  `photo <nom>` (vue 2D en JPG dans `BepInEx/packs-photos`), et en Entraînement seulement `aller <Salle> [dx dy]` ou
  `aller x y`, `tache <nom>` (ouvre la fenêtre d'une tâche) et `chat` (ouvre le chat avec quelques bulles d'essai,
  visibles seulement sur ton écran).

## Réglages (`BepInEx/config/fr.mods.amongus.packs.cfg`)

| Réglage | Par défaut | Rôle |
|---|---|---|
| `PacksActifs` | *(vide)* | Packs actifs, séparés par des virgules, dans l'ordre (le premier passe avant les autres). Exemple : `MonPack, AutrePack.zip`. Rempli par l'écran des packs. |
| `Filtrage` | `Auto` | `Auto` = net (pixels visibles) pour une image plus petite que le sprite d'origine, lisse sinon ; `Lisse` ; `Net`. |
| `RemplacerInterface` | `true` | Remplace aussi les images de l'interface faites avec Unity UI (composants `Image`). |
| `Recharger` | `F3 + T` | Recharge les packs et relit ce fichier de réglages. `None` = aucune touche. |
| `ListeDesSprites` | `F3 + L` | Écrit la liste des sprites. `None` = aucune touche. |
| `ImagesDOrigine` | `F3 + O` | Copie les images d'origine des objets de la carte et de l'interface (si `ExportDesOriginaux` est vrai). |
| `ListeAutomatique` | `false` | Complète la liste 5 s après chaque changement de scène, puis toutes les 30 s. |
| `ExportDesOriginaux` | `false` | Autorise F3 + O. |
| `JournalDetaille` | `false` | Écrit chaque remplacement et la durée des recherches dans le journal. |
| `IntervalleDeRecherche` | `2` | Secondes entre deux recherches des sprites apparus ou changés. |
| `FormeDOrigine` | `true` | Dessine dans la forme du sprite d'origine les images des sprites dont le rectangle empiète sur un voisin (objets des cartes). `false` = image entière partout (une lueur qui dépasse de l'objet reste visible, mais des morceaux d'objets voisins aussi). |

Les touches s'écrivent avec les noms de Unity, reliées par `+` : `F3 + T`, `Ctrl + R`, `F4`... La dernière est celle
qu'on presse, les autres sont tenues.

## En jeu

- Le mod affiche le **tampon des mods** en haut à droite de l'écran, comme l'exigent les
  [règles d'Innersloth pour les mods](https://www.innersloth.com/among-us-mod-policy/). Il ne change que l'affichage de
  ton jeu : rien n'est envoyé aux serveurs ni aux autres joueurs.

- **F3 + T** : remet les images d'origine, relit les réglages et les packs, puis remplace de nouveau. Pratique pour
  essayer un pack pendant qu'on le dessine : on enregistre l'image, F3 + T, et on voit le résultat. Dans le salon et en
  partie, un petit message le confirme à gauche de l'écran.
- Au chargement d'une scène, puis toutes les 2 secondes, le mod cherche les sprites apparus ou changés. La recherche est
  répartie sur plusieurs images pour ne pas ralentir le jeu : sur The Skeld, une recherche complète (environ 4 500
  sprites) prend 4 à 5 ms en tout, 1 ms au plus par image. Les objets créés d'après un modèle déjà chargé apparaissent
  directement avec les images du pack, et les sprites animés gardent leur image de pack à chaque étape de l'animation.
  Avec des motifs, la première pose prend un peu plus (environ 1 s au chargement d'une carte).
- **Avec AmongUs3D** : la vue 3D peint le sol, les murs et les meubles avec la carte 2D, donc les sprites remplacés
  apparaissent aussi en 3D. En vue 3D, la touche T d'AmongUs3D ouvre le chat quand il est disponible (salon, réunions) :
  F3 + T l'ouvre donc aussi à ces moments-là. Si c'est gênant, choisir une autre touche dans `Recharger`
  (par exemple `F3 + Y`).

## Limites

- Seuls les sprites (`SpriteRenderer`) et les images d'interface Unity UI (`Image`) sont remplacés : pas les textes, ni
  les effets de particules, ni les textures posées directement sur des maillages.
- Motifs : un sprite tourné ou découpé au plus près dans un atlas, ou pris dans un atlas réduit, n'est pas habillé.
- Le jeu compare parfois le sprite affiché à ses propres sprites (par exemple pour le chapeau sur une échelle) : un objet
  remplacé peut alors garder une autre pose que celle prévue.
- Le corps des personnages est colorié par le jeu d'après les couleurs du dessin (rouge = couleur du joueur, bleu =
  ombre, vert = visière) : une image de pack pour le corps doit suivre la même règle.
- Un sprite découpé au plus près (« tight ») ou tourné dans un atlas ne peut être remplacé que par sa propre image, pas
  par l'image de la texture entière.

## Compiler

```
dotnet build AmongUsPacks.csproj -c Release -p:GameDir="C:\XboxGames\Among Us\Content"
```

Le projet se compile contre les DLL du jeu installé (`BepInEx/core` et `BepInEx/interop`, créés au premier lancement
avec BepInEx) ; `GameDir` est le dossier du jeu. La DLL est copiée dans `BepInEx/plugins`, sauf avec `-p:AmongUs=""`.

## Licence

Code et outils : [MIT](LICENSE). Among Us et ses images appartiennent à Innersloth.
