using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AmongUsPacks
{
    /// <summary>
    /// Outil pour refaire les images du jeu (avec une IA d'images, par exemple) : copie l'image d'origine de chaque sprite
    /// de la carte en cours, ou de l'interface (fenêtres des tâches, chat), et des autres sprites des mêmes textures (étapes
    /// d'animation...), dans BepInEx/packs-de-textures/_originaux/&lt;carte&gt;/ ou _originaux/Interface/, avec la liste
    /// objets.txt et les formes formes.txt. Seulement si le réglage ExportDesOriginaux est vrai : ces images appartiennent à
    /// Innersloth, elles servent à faire ses propres packs et ne doivent pas être partagées.
    /// </summary>
    internal static class Export
    {
        public static string Dossier => Path.Combine(Packs.Dossier, "_originaux");

        /// <summary>Dossier de l'export de l'interface (à côté de ceux des cartes).</summary>
        public const string Interface = "Interface";

        private sealed class Element
        {
            public Sprite S;
            public string Nom, Texture, Fichier, Premier;
            public int Objets, Affiches;
            // interface seulement : teintes et dessins de ses rendus, fenêtres où il sert (rendus.txt)
            public readonly Dictionary<string, int> Teintes = new Dictionary<string, int>(), Dessins = new Dictionary<string, int>();
            public readonly List<string> Fenetres = new List<string>();
        }

        /// <summary>F3 + O, ou la commande « originaux » seule : la carte en cours (s'il y en a une), puis l'interface.</summary>
        public static void Ecrire() => Ecrire(null);

        /// <summary>
        /// Commande « originaux [carte|interface] » de BepInEx/packs-commandes.txt (w = ses mots) : « carte » = seulement les
        /// objets de la carte, « interface » = seulement les fenêtres des tâches et le chat, rien = les deux.
        /// </summary>
        public static void Ecrire(string[] w)
        {
            if (!Reglages.ExportDesOriginaux.Value)
            {
                string m = "Export des images d'origine désactivé (réglage ExportDesOriginaux).";
                PacksPlugin.Journal.LogInfo(m);
                Notification.Afficher(m);
                return;
            }
            string quoi = w != null && w.Length > 1 ? w[1].Trim().ToLowerInvariant() : "";
            if (quoi != "interface") EcrireCarte();
            if (quoi != "carte") EcrireInterface();
        }

        // ------------------------------------------------------------------------------------------------------------
        // Carte
        // ------------------------------------------------------------------------------------------------------------

        private static void EcrireCarte()
        {
            var chrono = Stopwatch.StartNew();
            try
            {
                string carte = Carte();
                if (carte == null)
                {
                    PacksPlugin.Journal.LogInfo("Export des images d'origine : pas de carte chargée (lancez une partie ou l'Entraînement).");
                    return;
                }
                string dossier = Path.Combine(Dossier, Packs.NomDeFichier(carte));
                Directory.CreateDirectory(dossier);

                // 1. les objets de la carte (actifs ou non) et leurs sprites d'origine
                var parId = new Dictionary<int, Element>();
                Transform racine = ShipStatus.Instance.transform;
                foreach (SpriteRenderer r in racine.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    Sprite s;
                    try { s = r.sprite; }
                    catch { continue; }
                    if (s is null) continue;
                    s = Remplaceur.Original(s);
                    int id = s.GetInstanceID();
                    if (!parId.TryGetValue(id, out Element e))
                    {
                        e = new Element { S = s, Premier = Chemin(r.transform, racine) };
                        parId[id] = e;
                    }
                    e.Objets++;
                    if (r.enabled && r.gameObject.activeInHierarchy) e.Affiches++;
                }
                // 2. les autres sprites des mêmes textures : étapes d'animation, objets pas encore affichés
                var textures = new HashSet<IntPtr>();
                foreach (Element e in parId.Values)
                {
                    Texture2D t = Texture(e.S);
                    if (t is not null) textures.Add(t.Pointer);
                }
                AjouterLesAutresSprites(parId, textures);

                // 3. noms de fichiers (sans doublons), puis lecture texture par texture
                var pris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Element e in parId.Values.OrderByDescending(x => x.Affiches).ThenByDescending(x => x.Objets))
                {
                    e.Nom = SansErreur(() => e.S.name);
                    e.Texture = SansErreur(() => Texture(e.S)?.name ?? "-");
                    string baseNom = Packs.NomDeFichier(e.Nom);
                    if (string.IsNullOrEmpty(baseNom)) baseNom = "sans-nom";
                    e.Fichier = Libre(baseNom, pris) + ".png";
                }
                int ecrits = EcrireLesImages(parId.Values, dossier, out int sautes);

                // 4. la liste, 5. les formes
                var entete = new[]
                {
                    "# Images d'origine des objets de la carte « " + carte + " » (mod « Packs de textures », F3 + O).",
                    "# Elles appartiennent à Innersloth : pour faire ses propres packs, pas pour être partagées.",
                    "# Une image refaite se nomme comme le sprite (2e colonne) + .png, et garde ses proportions.",
                };
                EcrireLaListe(parId.Values, dossier, entete, null);
                EcrireLesFormes(parId.Values, dossier, null);
                string msg = $"Images d'origine de « {carte} » : {ecrits} copiées" + (sautes > 0 ? $" ({sautes} impossibles à lire)" : "");
                PacksPlugin.Journal.LogInfo($"{msg}, dans {Path.Combine(Packs.DossierReel, "_originaux", Packs.NomDeFichier(carte))} ({chrono.Elapsed.TotalMilliseconds:0} ms).");
                Notification.Afficher(msg);
            }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Export des images d'origine impossible : " + e); }
        }

        // ------------------------------------------------------------------------------------------------------------
        // Interface : fenêtres des tâches (modèles Minigame chargés avec la carte) et chat (ChatController du HUD)
        // ------------------------------------------------------------------------------------------------------------

        private static void EcrireInterface()
        {
            var chrono = Stopwatch.StartNew();
            try
            {
                // 1. les fenêtres et leurs sprites d'origine. Une fenêtre fermée (modèle) n'est pas « affichée » au sens de la
                // carte : ici « affichés » = objets qui se voient quand la fenêtre s'ouvre (rendu actif, objets actifs jusqu'à
                // la racine de la fenêtre). Les personnages (icônes des bulles du chat, signes vitaux...) sont laissés de côté.
                var racines = new List<(Transform t, string nom)>();
                int fenetres = 0;
                foreach (Transform t in Trouver<Minigame>())
                {
                    racines.Add((t, SansClone(SansErreur(() => t.name))));
                    fenetres++;
                }
                int chat = racines.Count;
                RacinesDuChat(racines);
                chat = racines.Count - chat;
                if (racines.Count == 0)
                {
                    PacksPlugin.Journal.LogInfo("Export de l'interface : aucune fenêtre de tâche ni chat chargés (lancez une partie, l'Entraînement ou un salon).");
                    return;
                }

                var parId = new Dictionary<int, Element>();
                var rendus = new HashSet<int>();
                var texturesDesCartes = TexturesDeLaCarte();
                var textures = new HashSet<IntPtr>();
                foreach ((Transform racine, string nom) in racines)
                {
                    Parcourir(racine, nom, parId, rendus, textures, texturesDesCartes);
                }
                if (parId.Count == 0)
                {
                    PacksPlugin.Journal.LogInfo("Export de l'interface : aucun sprite trouvé.");
                    return;
                }
                // 2. les autres sprites des mêmes textures (boutons survolés, étapes, morceaux posés par le code...) ; pas ceux
                // des textures de la carte (une fenêtre qui reprend un objet de la carte n'emporte pas toute la planche)
                AjouterLesAutresSprites(parId, textures);

                // 3. noms de fichiers : « sprite@texture.png » quand ce nom de sprite existe dans plusieurs textures (dans le
                // jeu chargé, la liste F3 + L ou les exports des cartes), sinon « sprite.png » ; complète l'export précédent
                string dossier = Path.Combine(Dossier, Interface);
                Directory.CreateDirectory(dossier);
                foreach (Element e in parId.Values)
                {
                    e.Nom = SansErreur(() => e.S.name);
                    e.Texture = SansErreur(() => Texture(e.S)?.name ?? "-");
                }
                HashSet<string> partages = NomsPartages(parId.Values);
                Dictionary<string, string[]> avant = LireLaListe(Path.Combine(dossier, "objets.txt"));
                var pris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                // un sprite déjà exporté garde son fichier (même nom et même texture) ; sinon un nom libre
                var dejaParCle = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string[] c in avant.Values)
                    dejaParCle[c[1] + "\t" + c[3] + "\t" + c[2]] = c[0];
                foreach (string f in avant.Keys) pris.Add(Path.GetFileNameWithoutExtension(f));
                var gardes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var clesFaites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Element e in parId.Values.OrderByDescending(x => x.Affiches).ThenByDescending(x => x.Objets).ThenBy(x => x.Nom, StringComparer.OrdinalIgnoreCase))
                {
                    string cle = e.Nom + "\t" + e.Texture + "\t" + Taille(e.S);
                    if (!clesFaites.Add(cle)) { e.Fichier = null; continue; } // la même image, chargée deux fois par le jeu
                    if (dejaParCle.TryGetValue(cle, out string ancien) && !gardes.Contains(ancien) &&
                        (!partages.Contains(e.Nom) || ancien.Contains('@')))
                    {
                        e.Fichier = ancien;
                        gardes.Add(ancien);
                        continue;
                    }
                    string baseNom = Packs.NomDeFichier(partages.Contains(e.Nom) ? e.Nom + "@" + e.Texture : e.Nom);
                    if (string.IsNullOrEmpty(baseNom)) baseNom = "sans-nom";
                    e.Fichier = Libre(baseNom, pris) + ".png";
                    gardes.Add(e.Fichier);
                }
                // anciennes lignes gardées (fenêtres d'une autre carte...) : un nom devenu partagé passe en « sprite@texture » ;
                // l'ancien fichier d'un sprite exporté de nouveau sous un autre nom est retiré
                var cles = new HashSet<string>(parId.Values.Select(e => e.Nom + "\t" + e.Texture + "\t" + Taille(e.S)), StringComparer.OrdinalIgnoreCase);
                var anciennes = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                var renommes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, string[]> kv in avant)
                {
                    if (gardes.Contains(kv.Key)) continue;
                    if (cles.Contains(kv.Value[1] + "\t" + kv.Value[3] + "\t" + kv.Value[2]))
                    {
                        try { File.Delete(Path.Combine(dossier, kv.Key)); }
                        catch { }
                        continue;
                    }
                    string[] c = (string[])kv.Value.Clone();
                    if (partages.Contains(c[1]) && !c[0].Contains('@'))
                    {
                        string nouveau = Libre(Packs.NomDeFichier(c[1] + "@" + c[3]), pris) + ".png";
                        try
                        {
                            string de = Path.Combine(dossier, c[0]), vers = Path.Combine(dossier, nouveau);
                            if (File.Exists(de) && !File.Exists(vers)) File.Move(de, vers);
                            renommes[c[0]] = nouveau;
                            c[0] = nouveau;
                        }
                        catch { /* garde l'ancien nom */ }
                    }
                    anciennes[c[0]] = c;
                }
                int ecrits = EcrireLesImages(parId.Values, dossier, out int sautes);

                // 4. la liste, 5. les formes (avec les lignes gardées de l'export précédent)
                var entete = new[]
                {
                    "# Images d'origine de l'interface : fenêtres des tâches (mini-jeux) et chat (mod « Packs de textures », F3 + O,",
                    "# ou commande « originaux interface »). Les exports faits sur d'autres cartes s'ajoutent à cette liste.",
                    "# Elles appartiennent à Innersloth : pour faire ses propres packs, pas pour être partagées.",
                    "# Une image refaite porte le nom du fichier (1re colonne) et garde ses proportions. « sprite@texture.png » = ce",
                    "# nom de sprite existe aussi dans d'autres textures : l'image ne remplace que celui de cette texture.",
                    "# « affichés » = objets visibles quand la fenêtre s'ouvre ; « premier objet » commence par le nom de la fenêtre.",
                };
                EcrireLaListe(parId.Values, dossier, entete, anciennes.Values);
                EcrireLesFormes(parId.Values, dossier, renommes);
                EcrireLesRendus(parId.Values, dossier, renommes);
                string msg = $"Images d'origine de l'interface ({fenetres} fenêtres de tâches" + (chat > 0 ? ", chat" : "") + $") : {ecrits} copiées" +
                             (sautes > 0 ? $" ({sautes} impossibles à lire)" : "");
                PacksPlugin.Journal.LogInfo($"{msg}, dans {Path.Combine(Packs.DossierReel, "_originaux", Interface)} ({chrono.Elapsed.TotalMilliseconds:0} ms).");
                Notification.Afficher(msg);
            }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Export de l'interface impossible : " + e); }
        }

        /// <summary>
        /// Racines du chat, des plus précises aux plus larges (un rendu est compté pour la première racine qui le contient) :
        /// bulles, champ de saisie, discussion rapide, liste d'exclusion, notification, écran du chat, bouton, puis le reste.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RacinesDuChat(List<(Transform t, string nom)> racines)
        {
            void Ajouter(IEnumerable<Transform> l, string nom)
            {
                foreach (Transform t in l) racines.Add((t, "Chat/" + nom));
            }
            Ajouter(Trouver<ChatBubble>(), "bulle");
            Ajouter(Trouver<FreeChatInputField>(), "saisie");
            Ajouter(Trouver<AmongUs.QuickChat.QuickChatMenu>(), "discussion-rapide");
            Ajouter(Trouver<BanMenu>(), "exclure");
            Ajouter(Trouver<ChatNotification>(), "notification");
            if (!HudManager.InstanceExists) return;
            ChatController chat = HudManager.Instance.Chat;
            if (chat == null) return;
            try
            {
                GameObject ecran = chat.chatScreen;
                if (ecran != null) racines.Add((ecran.transform, "Chat/ecran"));
            }
            catch { /* champ absent dans cette version du jeu */ }
            try
            {
                PassiveButton bouton = chat.chatButton;
                if (bouton != null) racines.Add((bouton.transform, "Chat/bouton"));
            }
            catch { }
            racines.Add((chat.transform, "Chat"));
        }

        /// <summary>Sprites des rendus (SpriteRenderer et Image) d'une fenêtre, sauf ceux des personnages.</summary>
        private static void Parcourir(Transform racine, string nom, Dictionary<int, Element> parId, HashSet<int> rendus,
                                      HashSet<IntPtr> textures, HashSet<IntPtr> texturesDesCartes)
        {
            void Noter(Component r, Sprite s, bool actif, Color teinte, string dessin)
            {
                if (s is null) return;
                int rid;
                try { rid = r.GetInstanceID(); }
                catch { return; }
                if (!rendus.Add(rid)) return;
                if (DUnPersonnage(r.transform, racine)) return;
                s = Remplaceur.Original(s);
                int id = s.GetInstanceID();
                if (!parId.TryGetValue(id, out Element e))
                {
                    e = new Element { S = s, Premier = nom + "/" + Chemin(r.transform, racine) };
                    parId[id] = e;
                    Texture2D t = Texture(s);
                    if (t is not null && !texturesDesCartes.Contains(t.Pointer)) textures.Add(t.Pointer);
                }
                e.Objets++;
                if (actif && ActifDansLaFenetre(r.transform, racine)) e.Affiches++;
                Compter(e.Teintes, Couleur(teinte));
                Compter(e.Dessins, dessin);
                if (!e.Fenetres.Contains(nom)) e.Fenetres.Add(nom);
            }
            foreach (SpriteRenderer r in racine.GetComponentsInChildren<SpriteRenderer>(true))
            {
                Sprite s;
                bool actif;
                Color teinte;
                string dessin;
                try { s = r.sprite; actif = r.enabled; teinte = r.color; dessin = r.drawMode.ToString(); }
                catch { continue; }
                Noter(r, s, actif, teinte, dessin);
            }
            foreach (Image r in racine.GetComponentsInChildren<Image>(true))
            {
                Sprite s;
                bool actif;
                Color teinte;
                string dessin;
                try { s = r.sprite; actif = r.enabled; teinte = r.color; dessin = "Image " + r.type; }
                catch { continue; }
                Noter(r, s, actif, teinte, dessin);
            }
        }

        private static void Compter(Dictionary<string, int> d, string cle)
        {
            d.TryGetValue(cle, out int n);
            d[cle] = n + 1;
        }

        private static string Couleur(Color c)
        {
            string Octet(float v) => ((int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f)).ToString("X2");
            return "#" + Octet(c.r) + Octet(c.g) + Octet(c.b) + Octet(c.a);
        }

        /// <summary>
        /// rendus.txt (interface) : bords « 9 tranches » de chaque sprite, dessin et teinte de ses rendus, fenêtres où il sert.
        /// Un sprite teinté par le jeu (blanc ou gris, coloré par le code) ne se redessine pas comme un autre.
        /// </summary>
        private static void EcrireLesRendus(IEnumerable<Element> elements, string dossier, Dictionary<string, string> renommes)
        {
            string f = Path.Combine(dossier, "rendus.txt");
            var lignes = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(f))
            {
                try
                {
                    foreach (string l in File.ReadLines(f))
                    {
                        if (l.StartsWith("#") || l.Trim().Length == 0) continue;
                        int tab = l.IndexOf('\t');
                        if (tab <= 0) continue;
                        string fichier = l.Substring(0, tab);
                        if (renommes.TryGetValue(fichier, out string nouveau)) fichier = nouveau;
                        if (File.Exists(Path.Combine(dossier, fichier))) lignes[fichier] = fichier + l.Substring(tab);
                    }
                }
                catch { }
            }
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (Element e in elements.Where(x => x.Fichier != null))
            {
                string bords = SansErreur(() =>
                {
                    Vector4 b = e.S.border;
                    return string.Format(inv, "{0:0},{1:0},{2:0},{3:0}", b.x, b.y, b.z, b.w);
                });
                string Liste(Dictionary<string, int> d) => d.Count == 0 ? "-" : string.Join(" ", d.OrderByDescending(x => x.Value).Select(x => x.Key + "*" + x.Value));
                string ppu = SansErreur(() => e.S.pixelsPerUnit.ToString("0.##", inv));
                // un sprite jamais posé sur un objet (étape, état...) ne remplace pas la ligne d'un export précédent
                if (e.Teintes.Count == 0 && lignes.ContainsKey(e.Fichier)) continue;
                lignes[e.Fichier] = e.Fichier + "\t" + bords + "\t" + ppu + "\t" + Liste(e.Dessins) + "\t" + Liste(e.Teintes) + "\t" +
                                    (e.Fenetres.Count == 0 ? "-" : string.Join(" | ", e.Fenetres));
            }
            var sb = new StringBuilder();
            sb.AppendLine("# Rendus de chaque sprite de l'interface, dans les modèles des fenêtres (avant que le code du jeu ne les change).");
            sb.AppendLine("# fichier\tbords g,b,d,h (px)\tpixels par unité\tdessins*nombre\tteintes*nombre\tfenêtres");
            foreach (string l in lignes.Values) sb.AppendLine(l);
            File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
        }

        /// <summary>Vrai si l'objet et ses parents sont actifs jusqu'à la racine de la fenêtre (la racine elle-même exceptée).</summary>
        private static bool ActifDansLaFenetre(Transform t, Transform racine)
        {
            try
            {
                for (Transform c = t; c is not null && c.Pointer != racine.Pointer; c = c.parent)
                    if (!c.gameObject.activeSelf) return false;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Vrai si le rendu fait partie d'un personnage (corps, chapeau, visière, animal...).</summary>
        private static bool DUnPersonnage(Transform t, Transform racine)
        {
            try
            {
                for (Transform c = t; c is not null; c = c.parent)
                {
                    if (c.GetComponent<PoolablePlayer>() != null || c.GetComponent<CosmeticsLayer>() != null ||
                        c.GetComponent<PlayerControl>() != null) return true;
                    if (c.Pointer == racine.Pointer) break;
                }
            }
            catch { /* type inconnu : on garde */ }
            return false;
        }

        /// <summary>Textures des objets de la carte chargée (aucune si pas de carte).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static HashSet<IntPtr> TexturesDeLaCarte()
        {
            var l = new HashSet<IntPtr>();
            ShipStatus ship = ShipStatus.Instance;
            if (ship == null) return l;
            foreach (SpriteRenderer r in ship.GetComponentsInChildren<SpriteRenderer>(true))
            {
                try
                {
                    Sprite s = r.sprite;
                    if (s is null) continue;
                    Texture2D t = Texture(Remplaceur.Original(s));
                    if (t is not null) l.Add(t.Pointer);
                }
                catch { }
            }
            return l;
        }

        /// <summary>Composants chargés d'un type (modèles compris), par leur Transform.</summary>
        private static List<Transform> Trouver<T>() where T : Component
        {
            var l = new List<Transform>();
            try
            {
                Il2CppReferenceArray<Object> tous = Resources.FindObjectsOfTypeAll(Il2CppType.Of<T>());
                for (int i = 0; tous is not null && i < tous.Length; i++)
                {
                    Object o = tous[i];
                    if (o is null) continue;
                    try
                    {
                        Component c = o.TryCast<Component>();
                        if (c is not null) l.Add(c.transform);
                    }
                    catch { }
                }
            }
            catch (Exception e) { PacksPlugin.Journal.LogDebug($"Recherche des {typeof(T).Name} impossible : {e.Message}"); }
            return l;
        }

        /// <summary>
        /// Noms de sprites présents dans plusieurs textures : sprites chargés, liste F3 + L (toutes les cartes vues) et listes
        /// des exports des cartes.
        /// </summary>
        private static HashSet<string> NomsPartages(IEnumerable<Element> elements)
        {
            var textures = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            void Noter(string nom, string texture)
            {
                if (string.IsNullOrEmpty(nom) || string.IsNullOrEmpty(texture) || texture == "-" || texture == "?") return;
                if (!textures.TryGetValue(nom, out HashSet<string> h))
                    textures[nom] = h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                h.Add(texture);
            }
            foreach (Element e in elements) Noter(e.Nom, e.Texture);
            try
            {
                Il2CppReferenceArray<Object> tous = Resources.FindObjectsOfTypeAll(Il2CppType.Of<Sprite>());
                var sprites = tous is null ? null : new Il2CppReferenceArray<Sprite>(tous.Pointer);
                for (int i = 0; sprites is not null && i < sprites.Length; i++)
                {
                    Sprite s = sprites[i];
                    if (s is null) continue;
                    try
                    {
                        if (Remplaceur.EstANous(s.GetInstanceID())) continue;
                        Noter(s.name, Texture(s)?.name);
                    }
                    catch { }
                }
            }
            catch { }
            // liste-des-sprites.txt : sprite, taille, texture d'origine, ...
            try
            {
                if (File.Exists(Liste.Fichier))
                    foreach (string l in File.ReadLines(Liste.Fichier))
                    {
                        if (l.StartsWith("#")) continue;
                        string[] c = l.Split('\t');
                        if (c.Length >= 3) Noter(c[0], c[2]);
                    }
            }
            catch { }
            // objets.txt des exports des cartes : fichier, sprite, taille, texture, ...
            try
            {
                if (Directory.Exists(Dossier))
                    foreach (string d in Directory.EnumerateDirectories(Dossier))
                    {
                        if (string.Equals(Path.GetFileName(d), Interface, StringComparison.OrdinalIgnoreCase)) continue;
                        foreach (string[] c in LireLaListe(Path.Combine(d, "objets.txt")).Values) Noter(c[1], c[3]);
                    }
            }
            catch { }
            var partages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, HashSet<string>> kv in textures)
                if (kv.Value.Count > 1) partages.Add(kv.Key);
            return partages;
        }

        /// <summary>Lignes d'un objets.txt (fichier -> colonnes), vide si absent.</summary>
        private static Dictionary<string, string[]> LireLaListe(string f)
        {
            var d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(f)) return d;
                foreach (string l in File.ReadLines(f))
                {
                    if (l.StartsWith("#") || l.Trim().Length == 0) continue;
                    string[] c = l.TrimStart('﻿').Split('\t');
                    if (c.Length >= 7) d[c[0]] = c;
                }
            }
            catch { }
            return d;
        }

        private static string SansClone(string n) => (n ?? "").Replace("(Clone)", "").Trim();

        // ------------------------------------------------------------------------------------------------------------
        // Commun
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>Ajoute les autres sprites chargés de ces textures (étapes d'animation, objets pas encore affichés).</summary>
        private static void AjouterLesAutresSprites(Dictionary<int, Element> parId, HashSet<IntPtr> textures)
        {
            Il2CppReferenceArray<Object> tous = Resources.FindObjectsOfTypeAll(Il2CppType.Of<Sprite>());
            var sprites = tous is null ? null : new Il2CppReferenceArray<Sprite>(tous.Pointer);
            for (int i = 0; sprites is not null && i < sprites.Length; i++)
            {
                Sprite s = sprites[i];
                if (s is null) continue;
                int id;
                try { id = s.GetInstanceID(); }
                catch { continue; }
                if (parId.ContainsKey(id) || Remplaceur.EstANous(id)) continue;
                Texture2D t = Texture(s);
                if (t is null || !textures.Contains(t.Pointer)) continue;
                parId[id] = new Element { S = s };
            }
        }

        /// <summary>Nom libre (« nom », sinon « nom~2 », « nom~3 »...), noté comme pris.</summary>
        private static string Libre(string baseNom, HashSet<string> pris)
        {
            string f = baseNom;
            for (int k = 2; pris.Contains(f); k++) f = baseNom + "~" + k;
            pris.Add(f);
            return f;
        }

        private static string Taille(Sprite s)
        {
            try
            {
                Rect r = s.rect;
                return MathF.Round(r.m_Width).ToString("0") + " x " + MathF.Round(r.m_Height).ToString("0");
            }
            catch { return "?"; }
        }

        /// <summary>Écrit les images, texture par texture. Les éléments illisibles perdent leur fichier.</summary>
        private static int EcrireLesImages(IEnumerable<Element> elements, string dossier, out int sautes)
        {
            int ecrits = 0;
            sautes = 0;
            foreach (IGrouping<IntPtr, Element> groupe in elements.Where(e => e.Fichier != null).GroupBy(e => Texture(e.S)?.Pointer ?? IntPtr.Zero))
            {
                if (groupe.Key == IntPtr.Zero)
                {
                    foreach (Element e in groupe) e.Fichier = null;
                    sautes += groupe.Count();
                    continue;
                }
                Texture2D t = Texture(groupe.First().S);
                ecrits += EcrireTexture(t, groupe.ToList(), dossier, ref sautes);
            }
            return ecrits;
        }

        private static void EcrireLaListe(IEnumerable<Element> elements, string dossier, string[] entete, IEnumerable<string[]> anciennes)
        {
            var sb = new StringBuilder();
            foreach (string l in entete) sb.AppendLine(l);
            sb.AppendLine("# fichier\tsprite\ttaille (px)\ttexture\tobjets\taffichés\tpremier objet");
            var lignes = new List<(int affiches, string nom, string ligne)>();
            var faits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Element e in elements.Where(x => x.Fichier != null))
            {
                faits.Add(e.Fichier);
                lignes.Add((e.Affiches, e.Nom, e.Fichier + "\t" + e.Nom + "\t" + Taille(e.S) + "\t" + e.Texture + "\t" + e.Objets + "\t" +
                                                e.Affiches + "\t" + (e.Premier ?? "-")));
            }
            if (anciennes != null)
                foreach (string[] c in anciennes)
                {
                    if (faits.Contains(c[0]) || !File.Exists(Path.Combine(dossier, c[0]))) continue;
                    int.TryParse(c[5], out int a);
                    lignes.Add((a, c[1], string.Join("\t", c)));
                }
            foreach (var l in lignes.OrderByDescending(x => x.affiches).ThenBy(x => x.nom, StringComparer.OrdinalIgnoreCase))
                sb.AppendLine(l.ligne);
            File.WriteAllText(Path.Combine(dossier, "objets.txt"), sb.ToString(), new UTF8Encoding(true));
        }

        /// <summary>
        /// formes.txt : le jeu ne dessine que l'intérieur du polygone de chaque sprite ; le reste de son rectangle peut
        /// contenir des morceaux des objets voisins de la planche (à ne pas redessiner). Avec « renommes » (interface), les
        /// lignes des exports précédents sont gardées (et suivent les fichiers renommés).
        /// </summary>
        private static void EcrireLesFormes(IEnumerable<Element> elements, string dossier, Dictionary<string, string> renommes)
        {
            string f = Path.Combine(dossier, "formes.txt");
            var lignes = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (renommes != null && File.Exists(f))
            {
                try
                {
                    foreach (string l in File.ReadLines(f))
                    {
                        if (l.StartsWith("#") || l.Trim().Length == 0) continue;
                        int tab = l.IndexOf('\t');
                        if (tab <= 0) continue;
                        string fichier = l.Substring(0, tab).TrimStart('﻿');
                        if (renommes.TryGetValue(fichier, out string nouveau)) fichier = nouveau;
                        if (File.Exists(Path.Combine(dossier, fichier))) lignes[fichier] = fichier + l.Substring(tab);
                    }
                }
                catch { }
            }
            foreach (Element e in elements.Where(x => x.Fichier != null))
            {
                string ligne = LigneDeForme(e);
                if (ligne != null) lignes[e.Fichier] = ligne;
            }
            var fb = new StringBuilder();
            fb.AppendLine("# Forme de chaque sprite (seul l'intérieur des triangles est dessiné), en pixels de son image, 0,0 = coin bas gauche.");
            fb.AppendLine("# fichier\tlargeur hauteur\tsommets x,y ...\ttriangles (3 indices de sommets par triangle)");
            foreach (string l in lignes.Values) fb.AppendLine(l);
            File.WriteAllText(f, fb.ToString(), new UTF8Encoding(true));
        }

        private static string LigneDeForme(Element e)
        {
            try
            {
                Sprite s = e.S;
                Rect r = s.rect;
                float ppu = s.pixelsPerUnit;
                Vector2 piv = s.pivot;
                Il2CppStructArray<Vector2> v = s.vertices;
                Il2CppStructArray<ushort> t = s.triangles;
                if (v is null || t is null || ppu <= 0f) return null;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.Append(e.Fichier).Append('\t').Append(MathF.Round(r.m_Width).ToString("0", inv)).Append(' ')
                  .Append(MathF.Round(r.m_Height).ToString("0", inv)).Append('\t');
                for (int i = 0; i < v.Length; i++)
                {
                    Vector2 p = v[i];
                    if (i > 0) sb.Append(' ');
                    sb.Append((p.x * ppu + piv.x).ToString("0.##", inv)).Append(',').Append((p.y * ppu + piv.y).ToString("0.##", inv));
                }
                sb.Append('\t');
                for (int i = 0; i < t.Length; i++)
                {
                    if (i > 0) sb.Append(' ');
                    sb.Append(t[i].ToString(inv));
                }
                return sb.ToString();
            }
            catch { return null; }
        }

        /// <summary>Une copie de la texture par la carte graphique, puis chaque sprite lu dans cette copie et écrit en PNG.</summary>
        private static int EcrireTexture(Texture2D t, List<Element> elements, string dossier, ref int sautes)
        {
            int ecrits = 0;
            RenderTexture rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            RenderTexture avant = RenderTexture.active;
            try
            {
                Graphics.Blit(t, rt);
                RenderTexture.active = rt;
                foreach (Element e in elements)
                {
                    Texture2D lu = null, image = null;
                    try
                    {
                        Sprite s = e.S;
                        Rect r = s.rect;
                        int w = (int)MathF.Round(r.m_Width), h = (int)MathF.Round(r.m_Height);
                        Rect zone = r;
                        int ox = 0, oy = 0;
                        if (s.packed)
                        {
                            if (s.packingRotation != SpritePackingRotation.None) { sautes++; e.Fichier = null; continue; }
                            zone = s.textureRect;
                            Vector2 off = s.textureRectOffset;
                            ox = (int)MathF.Round(off.x);
                            oy = (int)MathF.Round(off.y);
                        }
                        int zx = (int)MathF.Round(zone.m_XMin), zy = (int)MathF.Round(zone.m_YMin);
                        int zw = (int)MathF.Round(zone.m_Width), zh = (int)MathF.Round(zone.m_Height);
                        if (w <= 0 || h <= 0 || zw <= 0 || zh <= 0 || zx < 0 || zy < 0 || zx + zw > t.width || zy + zh > t.height)
                        {
                            sautes++;
                            e.Fichier = null;
                            continue;
                        }
                        lu = new Texture2D(zw, zh, TextureFormat.RGBA32, false);
                        Rect z = default;
                        z.m_XMin = zx;
                        z.m_YMin = zy;
                        z.m_Width = zw;
                        z.m_Height = zh;
                        lu.ReadPixels(z, 0, 0, false);
                        lu.Apply(false, false);
                        image = lu;
                        if (zw != w || zh != h || ox != 0 || oy != 0)
                        {
                            // sprite rogné dans un atlas : remis dans son rectangle entier (bords transparents)
                            Il2CppStructArray<Color32> src = lu.GetPixels32();
                            var px = new Color32[w * h];
                            for (int y = 0; y < zh; y++)
                            {
                                int ty = y + oy;
                                if (ty < 0 || ty >= h) continue;
                                for (int x = 0; x < zw; x++)
                                {
                                    int tx = x + ox;
                                    if (tx >= 0 && tx < w) px[ty * w + tx] = src[y * zw + x];
                                }
                            }
                            image = new Texture2D(w, h, TextureFormat.RGBA32, false);
                            Il2CppStructArray<Color32> d = px;
                            image.SetPixels32(d);
                            image.Apply(false, false);
                        }
                        Il2CppStructArray<byte> png = ImageConversion.EncodeToPNG(image);
                        var octets = new byte[png.Length];
                        for (int i = 0; i < octets.Length; i++) octets[i] = png[i];
                        File.WriteAllBytes(Path.Combine(dossier, e.Fichier), octets);
                        ecrits++;
                    }
                    catch (Exception ex)
                    {
                        sautes++;
                        e.Fichier = null;
                        PacksPlugin.Journal.LogDebug($"Export de « {e.Nom} » impossible : {ex.Message}");
                    }
                    finally
                    {
                        if (image is not null && image.Pointer != (lu?.Pointer ?? IntPtr.Zero)) Object.Destroy(image);
                        if (lu is not null) Object.Destroy(lu);
                    }
                }
            }
            finally
            {
                RenderTexture.active = avant;
                RenderTexture.ReleaseTemporary(rt);
            }
            return ecrits;
        }

        private static Texture2D Texture(Sprite s)
        {
            try { return s.texture; }
            catch { return null; }
        }

        private static string SansErreur(Func<string> f)
        {
            try { return f(); }
            catch { return "?"; }
        }

        private static string Chemin(Transform t, Transform racine)
        {
            var parts = new List<string>();
            for (Transform c = t; c is not null && c.Pointer != racine.Pointer; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Carte()
        {
            ShipStatus ship = ShipStatus.Instance;
            if (ship == null) return null;
            string n = ship.name ?? "";
            n = n.Replace("(Clone)", "").Replace("Ship", "").Trim();
            return n.Length == 0 ? "carte" : n;
        }
    }
}
