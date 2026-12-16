using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AmongUsPacks
{
    /// <summary>
    /// Remplace à l'écran les sprites qui ont une image dans un pack actif.
    /// - Une recherche régulière, répartie sur plusieurs images (budget de temps par image), passe sur tous les
    ///   SpriteRenderer et toutes les Image chargés : ceux des scènes, actifs ou non, et ceux des modèles (prefabs) en
    ///   mémoire, pour que les objets créés ensuite d'après ces modèles naissent déjà avec les images du pack.
    /// - Les objets dont le sprite change tout seul (animations, code du jeu) sont ensuite suivis à chaque image, après les
    ///   LateUpdate et juste avant le rendu.
    /// Chaque sprite d'origine n'est examiné qu'une fois (cache par identifiant Unity) : les passes suivantes ne coûtent
    /// presque rien.
    /// </summary>
    internal static class Remplaceur
    {
        private sealed class Cible
        {
            public SpriteRenderer R;
            public Image I;
            public int Id;
            public Sprite Vu;       // dernier sprite constaté (gardé pour comparer les pointeurs sans appel au jeu)
            public bool Anime, DansUneScene;

            public Sprite Lire() => R is not null ? R.sprite : I.sprite;

            public void Ecrire(Sprite s)
            {
                if (R is not null) R.sprite = s;
                else I.sprite = s;
            }
        }

        // sprite d'origine (identifiant Unity) -> sprite fait avec l'image du pack (null : aucun pack ne le remplace)
        private static readonly Dictionary<int, Sprite> _remplacement = new Dictionary<int, Sprite>();
        // sprite fait avec l'image du pack -> sprite d'origine (pour remettre les originaux au rechargement)
        private static readonly Dictionary<int, Sprite> _origine = new Dictionary<int, Sprite>();
        private static readonly List<Sprite> _crees = new List<Sprite>();
        private static readonly Dictionary<int, Cible> _cibles = new Dictionary<int, Cible>();
        private static readonly List<Cible> _animees = new List<Cible>();
        private static readonly List<GameObject> _bientot = new List<GameObject>();
        private static readonly HashSet<string> _echecs = new HashSet<string>();
        // Sprites faits avec les packs, gardés toute la partie et réutilisés si le même pack revient (clé : original +
        // image ou motif). Des objets du jeu en gardent parfois une copie (taille du chat, masques, boutons...) : les
        // détruire au rechargement laissait ces objets invisibles ou en erreur (chat tout petit, réglages invisibles).
        private static readonly Dictionary<string, Sprite> _conserves = new Dictionary<string, Sprite>();
        // sprites faits avec les packs actifs (les autres viennent de packs d'avant un rechargement)
        private static readonly HashSet<int> _actifs = new HashSet<int>();
        // sprite fait avec l'image du pack -> identifiant de son original (connu même si le jeu a déchargé l'original)
        private static readonly Dictionary<int, int> _idOrigine = new Dictionary<int, int>();
        // Originaux remplacés à l'écran, gardés chargés (drapeau DontUnloadUnusedAsset) tant qu'un objet affiche leur image
        // de pack. Sinon le jeu les déchargeait (plus rien ne les affichait) et, au changement de pack suivant, le mod
        // remettait un sprite détruit : fond du chat, barre de saisie, boutons du haut restaient vides, et le chat
        // plantait à l'ouverture (AspectSize.CalculateSize). Identifiant de l'original -> l'original.
        private static readonly Dictionary<int, Sprite> _gardes = new Dictionary<int, Sprite>();
        private static readonly HashSet<int> _dejaDrapeau = new HashSet<int>(); // originaux qui avaient déjà ce drapeau
        // sprites faits avec les packs dont l'original est introuvable (pas de nouvel essai avant le prochain rechargement)
        private static readonly HashSet<int> _introuvables = new HashSet<int>();
        private static int _retrouves, _orphelins;

        private static readonly Stopwatch Horloge = Stopwatch.StartNew();
        private static double Maintenant => Horloge.Elapsed.TotalSeconds;

        private static Il2CppReferenceArray<SpriteRenderer> _lotR;
        private static Il2CppReferenceArray<Image> _lotI;
        private static int _nR, _iR, _nI, _iI, _imagesDeLaPasse;
        private static double _prochaine, _rafaleJusqua;
        private static int _nouveaux;
        private static bool _resume, _passeResumee;
        private static readonly Stopwatch _dureePasse = new Stopwatch();

        public static bool Suspendu;

        /// <summary>Ce sprite est-il un de ceux faits avec une image de pack ?</summary>
        public static bool EstANous(int id) => _origine.ContainsKey(id);

        /// <summary>Identifiant du sprite d'origine (lui-même s'il n'a pas été remplacé).</summary>
        public static int OrigineDe(Sprite s)
        {
            int id = s.GetInstanceID();
            return _idOrigine.TryGetValue(id, out int o) ? o : id;
        }

        /// <summary>Le sprite d'origine (lui-même s'il n'a pas été remplacé par un pack).</summary>
        public static Sprite Original(Sprite s)
        {
            int id = s.GetInstanceID();
            if (!_origine.TryGetValue(id, out Sprite o) || o is null) return s;
            return OriginalVivant(id, true) ?? o;
        }

        private static bool Vivant(Object o)
        {
            try { return o is not null && o != null; }
            catch { return false; }
        }

        /// <summary>
        /// L'original, vivant, d'un sprite fait avec un pack : celui noté à sa fabrication, sinon le même retrouvé d'après
        /// son identifiant (rechargé si charger : le jeu décharge les images que plus rien n'affiche). Null s'il n'existe plus.
        /// </summary>
        private static Sprite OriginalVivant(int idPack, bool charger)
        {
            if (!_origine.TryGetValue(idPack, out Sprite o)) return null;
            if (Vivant(o)) return o;
            if (_introuvables.Contains(idPack) || !_idOrigine.TryGetValue(idPack, out int idO)) return null;
            Sprite r = null;
            try
            {
                Object x = charger ? Object.ForceLoadFromInstanceID(idO) : Object.FindObjectFromInstanceID(idO);
                if (x is not null) r = x.TryCast<Sprite>();
            }
            catch { r = null; }
            if (!Vivant(r))
            {
                if (charger) _introuvables.Add(idPack);
                return null;
            }
            _origine[idPack] = r;
            _retrouves++;
            return r;
        }

        /// <summary>Garde l'original chargé tant qu'un objet affiche son image de pack (voir _gardes).</summary>
        private static void Garder(Sprite original)
        {
            try
            {
                int id = original.GetInstanceID();
                if (_gardes.ContainsKey(id)) return;
                HideFlags f = original.hideFlags;
                if ((f & HideFlags.DontUnloadUnusedAsset) != 0) _dejaDrapeau.Add(id);
                else original.hideFlags = f | HideFlags.DontUnloadUnusedAsset;
                _gardes[id] = original;
            }
            catch { /* original détruit entre-temps */ }
        }

        /// <summary>Rend au jeu les originaux qui ne sont plus remplacés nulle part (tous si encoreUtiles est null).</summary>
        private static void Relacher(HashSet<int> encoreUtiles)
        {
            var finis = new List<int>();
            foreach (KeyValuePair<int, Sprite> kv in _gardes)
            {
                if (encoreUtiles is not null && encoreUtiles.Contains(kv.Key)) continue;
                finis.Add(kv.Key);
                if (_dejaDrapeau.Contains(kv.Key) || !Vivant(kv.Value)) continue;
                try { kv.Value.hideFlags &= ~HideFlags.DontUnloadUnusedAsset; }
                catch { /* détruit */ }
            }
            foreach (int id in finis)
            {
                _gardes.Remove(id);
                _dejaDrapeau.Remove(id);
            }
        }

        /// <summary>
        /// Écrit un sprite sur l'objet. Si c'est une image de pack : son original (vivant, celui qu'on vient de lire) est
        /// noté à la place d'un original déchargé entre-temps, et gardé chargé pour pouvoir le remettre.
        /// </summary>
        private static void Afficher(Cible c, Sprite n, Sprite original)
        {
            c.Ecrire(n);
            c.Vu = n;
            if (original is null || n.Pointer == original.Pointer) return;
            int idn = n.GetInstanceID();
            if (_origine.TryGetValue(idn, out Sprite o) && !Vivant(o))
            {
                _origine[idn] = original;
                _introuvables.Remove(idn);
            }
            Garder(original);
        }

        // ------------------------------------------------------------------ recherche régulière

        /// <summary>À chaque image (Update) : avance la passe en cours dans la limite du budget, ou en commence une.</summary>
        public static void Recherche()
        {
            if (Suspendu || Packs.Vide) return;
            double t = Maintenant;
            if (_lotR is null && _lotI is null)
            {
                if (t < _prochaine) return;
                Commencer();
            }
            // Juste après un changement de scène, on accepte un peu plus de travail par image (écran de chargement).
            double budget = t < _rafaleJusqua ? 4.0 : 1.0;
            var chrono = Stopwatch.StartNew();
            _dureePasse.Start();
            _imagesDeLaPasse++;
            try
            {
                while (_lotR is not null && _iR < _nR)
                {
                    SpriteRenderer r = _lotR[_iR++];
                    if (r is not null) Examiner(r, null);
                    if ((_iR & 15) == 0 && chrono.Elapsed.TotalMilliseconds > budget) return;
                }
                _lotR = null;
                while (_lotI is not null && _iI < _nI)
                {
                    Image im = _lotI[_iI++];
                    if (im is not null) Examiner(null, im);
                    if ((_iI & 15) == 0 && chrono.Elapsed.TotalMilliseconds > budget) return;
                }
                _lotI = null;
            }
            finally { _dureePasse.Stop(); }
            FinDePasse(t);
        }

        private static void Commencer()
        {
            _passeResumee = _resume;
            _nouveaux = 0;
            _imagesDeLaPasse = 0;
            _dureePasse.Reset();
            _lotR = Tous<SpriteRenderer>();
            _nR = _lotR is null ? 0 : _lotR.Length;
            _iR = 0;
            _lotI = Reglages.RemplacerInterface.Value ? Tous<Image>() : null;
            _nI = _lotI is null ? 0 : _lotI.Length;
            _iI = 0;
        }

        /// <summary>Tous les composants de ce type chargés : ceux des scènes (même inactifs) et ceux des modèles en mémoire.</summary>
        private static Il2CppReferenceArray<T> Tous<T>() where T : Object
        {
            Il2CppReferenceArray<Object> a = Resources.FindObjectsOfTypeAll(Il2CppType.Of<T>());
            return a is null ? null : new Il2CppReferenceArray<T>(a.Pointer);
        }

        private static void FinDePasse(double t)
        {
            bool rafale = t < _rafaleJusqua;
            _prochaine = t + (rafale ? 0.25 : Math.Max(0.25, Reglages.IntervalleDeRecherche.Value));
            double ms = _dureePasse.Elapsed.TotalMilliseconds;
            string detail = $"passe sur {_nR} sprites et {_nI} images d'interface : {ms:0.0} ms répartis sur {_imagesDeLaPasse} image(s) du jeu";
            if (_resume)
            {
                _resume = false;
                PacksPlugin.Journal.LogInfo($"Packs de textures : {_cibles.Count} objets affichent une image de pack " +
                                            $"({_animees.Count} suivis à chaque image), {_crees.Count} sprites faits avec les packs ; {detail}.");
            }
            else if (Reglages.JournalDetaille.Value)
                PacksPlugin.Journal.LogInfo($"Recherche : {_nouveaux} remplacés ; {detail}.");
        }

        /// <summary>Regarde le sprite d'un objet, et le remplace si un pack a une image pour lui.</summary>
        private static void Examiner(SpriteRenderer r, Image im)
        {
            try
            {
                Sprite s = r is not null ? r.sprite : im.sprite;
                if (s is null) return;
                int sid = s.GetInstanceID();
                bool ancien = false;
                if (_origine.ContainsKey(sid))
                {
                    if (_actifs.Contains(sid)) return; // affiche déjà une image d'un pack actif
                    // image d'un pack d'avant, remise par le jeu (il en gardait une copie) : on repart de l'original
                    Sprite o = OriginalVivant(sid, true);
                    if (o is null) return; // original disparu : l'image du pack d'avant reste, plutôt qu'un objet vide
                    s = o;
                    sid = o.GetInstanceID();
                    ancien = true;
                }
                Sprite n = Remplacement(s, sid);
                if (n is null)
                {
                    if (ancien)
                    {
                        if (r is not null) r.sprite = s;
                        else im.sprite = s;
                    }
                    return;
                }
                int id = r is not null ? r.GetInstanceID() : im.GetInstanceID();
                bool nouveau = !_cibles.TryGetValue(id, out Cible c);
                // Déjà suivi à chaque image (le jeu remet son sprite sans cesse) : la passe d'avant le rendu s'en charge.
                if (!nouveau && c.Anime) return;
                c = Suivre(c, id, r, im);
                Afficher(c, n, s);
                _nouveaux++;
                // Après la première passe d'une scène, chaque remplacement est un objet apparu ou changé : utile pour le réglage fin.
                if (Reglages.JournalDetaille.Value && !_passeResumee)
                    PacksPlugin.Journal.LogInfo($"Remplacé sur « {NomObjet(r, im)} » : « {s.name} » (" +
                                                (nouveau ? "objet nouveau" : "objet déjà remplacé une fois") +
                                                (c.DansUneScene ? ", dans une scène" : ", modèle hors scène") +
                                                (c.Anime ? ", suivi à chaque image" : "") + ").");
            }
            catch (Exception e)
            {
                // objet détruit entre la liste et son examen
                if (Reglages.JournalDetaille.Value) PacksPlugin.Journal.LogDebug("Objet ignoré : " + e.Message);
            }
        }

        private static string NomObjet(SpriteRenderer r, Image im)
        {
            try
            {
                GameObject go = r is not null ? r.gameObject : im.gameObject;
                Transform p = go.transform.parent;
                return (p is not null ? p.name + "/" : "") + go.name;
            }
            catch { return "?"; }
        }

        private static Cible Suivre(Cible c, int id, SpriteRenderer r, Image im)
        {
            if (c is not null)
            {
                // Remplacé une fois et revenu à une image d'origine : quelque chose le change (animation, code du jeu).
                if (!c.Anime && c.DansUneScene) Animer(c);
                return c;
            }
            c = new Cible { R = r, I = im, Id = id };
            GameObject go = r is not null ? r.gameObject : im.gameObject;
            c.DansUneScene = go.scene.m_Handle != 0; // un modèle (prefab) n'est dans aucune scène et ne s'anime pas
            if (c.DansUneScene && r is not null && r.GetComponent<Animator>() is not null) Animer(c);
            _cibles[id] = c;
            return c;
        }

        private static void Animer(Cible c)
        {
            c.Anime = true;
            _animees.Add(c);
        }

        // ------------------------------------------------------------------ suivi à chaque image

        /// <summary>LateUpdate : fenêtres de tâches ouvertes cette image, puis objets animés.</summary>
        public static void FinDImage()
        {
            if (Suspendu) return;
            if (_bientot.Count > 0)
            {
                foreach (GameObject go in _bientot)
                {
                    try
                    {
                        foreach (SpriteRenderer r in go.GetComponentsInChildren<SpriteRenderer>(true)) Examiner(r, null);
                        if (Reglages.RemplacerInterface.Value)
                            foreach (Image im in go.GetComponentsInChildren<Image>(true)) Examiner(null, im);
                    }
                    catch { /* fenêtre déjà fermée */ }
                }
                _bientot.Clear();
            }
            PasseRapide();
        }

        /// <summary>Juste avant le rendu, après tous les LateUpdate du jeu.</summary>
        public static void AvantRendu()
        {
            if (!Suspendu) PasseRapide();
        }

        /// <summary>Une fenêtre de tâche vient de s'ouvrir : ses sprites seront regardés à la fin de cette image.</summary>
        public static void Bientot(GameObject go)
        {
            if (!Packs.Vide && go is not null && _bientot.Count < 64) _bientot.Add(go);
        }

        private static void PasseRapide()
        {
            for (int k = _animees.Count - 1; k >= 0; k--)
            {
                Cible c = _animees[k];
                Sprite s;
                try { s = c.Lire(); }
                catch
                {
                    // objet détruit
                    _animees.RemoveAt(k);
                    _cibles.Remove(c.Id);
                    continue;
                }
                if (s is null || (c.Vu is not null && s.Pointer == c.Vu.Pointer)) continue;
                int sid = s.GetInstanceID();
                Sprite n, original;
                if (_origine.ContainsKey(sid))
                {
                    // image d'un pack actif : rien à faire ; d'un pack d'avant : celle du pack actif, sinon l'original
                    // (s'il a disparu, l'image du pack d'avant reste)
                    original = _actifs.Contains(sid) ? null : OriginalVivant(sid, true);
                    n = original is null ? null : (Remplacement(original, original.GetInstanceID()) ?? original);
                }
                else
                {
                    original = s;
                    n = Remplacement(s, sid);
                }
                if (n is null)
                {
                    c.Vu = s;
                    continue;
                }
                Afficher(c, n, original);
            }
        }

        // ------------------------------------------------------------------ fabrication des sprites

        private static Sprite Remplacement(Sprite s, int sid)
        {
            if (_remplacement.TryGetValue(sid, out Sprite n)) return n;
            n = null;
            try { n = Creer(s); }
            catch (Exception e)
            {
                string nom = SansErreur(() => s.name);
                if (_echecs.Add(nom)) PacksPlugin.Journal.LogWarning($"Sprite « {nom} » : remplacement impossible ({e.Message}).");
            }
            _remplacement[sid] = n;
            return n;
        }

        private static string SansErreur(Func<string> f)
        {
            try { return f(); } catch { return "?"; }
        }

        /// <summary>
        /// Sprite fait avec l'image du pack : même pivot et même taille en unités que l'original, donc même place à l'écran,
        /// quelle que soit la taille de l'image en pixels (un pack peut être plus fin, ou plus grossier, que le jeu).
        /// </summary>
        private static Sprite Creer(Sprite s)
        {
            string nom;
            try { nom = s.name; }
            catch { return null; } // sprite détruit, ou référence vers un sprite absent : rien à remplacer
            if (string.IsNullOrEmpty(nom)) return null;
            Texture2D t = null;
            string nomTexture = null;
            try
            {
                t = s.texture;
                if (t is not null) nomTexture = t.name;
            }
            catch { /* sprite sans texture */ }
            Source src = Packs.Chercher(nom, nomTexture);
            Motif motif = Packs.ChercherMotif(nom, nomTexture);
            // un motif d'un pack placé avant l'image l'emporte ; dans un même pack, l'image passe avant le motif
            if (motif != null && (src.Image == null || motif.Rang < src.Image.Rang)) return CreerMotif(s, nom, t, nomTexture, motif);
            if (src.Image == null) return null;
            Texture2D img = src.Image.Charger();
            if (img is null) return null;
            string cle = s.GetInstanceID() + "|" + img.GetInstanceID();
            Sprite deja = Conserve(cle);
            if (deja is not null) return deja;
            int W = src.Image.Largeur, H = src.Image.Hauteur;

            Rect r = s.rect;
            float w = r.m_Width, h = r.m_Height, ppu = s.pixelsPerUnit;
            if (w <= 0f || h <= 0f || ppu <= 0f || W <= 0 || H <= 0) return null;
            Vector2 piv = s.pivot;
            Vector4 bord = s.border;
            Geometrie.Resultat g;
            bool plusPetite;
            if (!src.ParTexture)
            {
                g = Geometrie.ImageEntiere(w, h, piv.x, piv.y, ppu, bord.x, bord.y, bord.z, bord.w, W, H);
                plusPetite = W < w - 0.5f || H < h - 0.5f;
                if (!src.Image.ProportionsSignalees && !Geometrie.MemesProportions(w, h, W, H))
                {
                    src.Image.ProportionsSignalees = true;
                    PacksPlugin.Journal.LogWarning($"{src.Image.Nom} ({W} x {H}) n'a pas les proportions du sprite « {nom} » " +
                                                   $"({w:0} x {h:0}) : elle est réduite pour tenir à sa place.");
                }
            }
            else
            {
                // Texture entière remplacée : même place dans la texture, à l'échelle de l'image du pack.
                int tw = t.width, th = t.height;
                if (tw <= 0 || th <= 0) return null;
                Rect zone = r;
                float ox = 0f, oy = 0f, atlas = 1f;
                if (s.packed)
                {
                    if (s.packingRotation != SpritePackingRotation.None) return null; // tourné dans l'atlas : pas pris en charge
                    zone = s.textureRect; // lève une exception pour un sprite découpé au plus près (« tight ») dans un atlas
                    Vector2 off = s.textureRectOffset;
                    ox = off.x;
                    oy = off.y;
                    atlas = s.spriteAtlasTextureScale;
                    if (atlas <= 0f) atlas = 1f;
                }
                if (!Geometrie.MemesProportions(tw, th, W, H))
                {
                    // Pas une image de cette texture : sans doute l'image d'un sprite qui porte le même nom qu'une texture
                    // (« security.png » pour le bouton Sécurité, alors que « Security » est aussi la texture de la salle).
                    if (!src.Image.ProportionsSignalees)
                    {
                        src.Image.ProportionsSignalees = true;
                        PacksPlugin.Journal.LogInfo($"{src.Image.Nom} ({W} x {H}) n'a pas les proportions de la texture « {nomTexture} » " +
                                                    $"({tw} x {th}) : elle ne remplace pas cette texture, seulement le sprite du même nom.");
                    }
                    return null;
                }
                g = Geometrie.DansLaTexture(zone.m_XMin, zone.m_YMin, zone.m_Width, zone.m_Height, ox, oy, atlas, piv.x, piv.y, ppu,
                                            bord.x, bord.y, bord.z, bord.w, (float)W / tw, (float)H / th, W, H);
                plusPetite = W < tw;
            }

            if (!src.Image.FiltreChoisi)
            {
                src.Image.FiltreChoisi = true;
                Filtrage f = Reglages.FiltrageDesImages.Value;
                bool net = f == Filtrage.Net || (f == Filtrage.Auto && plusPetite);
                img.filterMode = net ? FilterMode.Point : FilterMode.Bilinear;
            }

            Sprite n = FaireSprite(s, img, g, nom);
            if (n is not null) _conserves[cle] = n;
            if (n is not null && Reglages.JournalDetaille.Value)
                PacksPlugin.Journal.LogInfo($"Remplacé : « {nom} » ({w:0} x {h:0}, texture « {nomTexture} ») <- {src.Image.Nom} ({W} x {H}" +
                                            (src.ParTexture ? ", texture entière" : "") + ").");
            return n;
        }

        /// <summary>Le sprite fait avec une image : rectangle, pivot, échelle et bords calculés ; même nom que l'original.</summary>
        private static Sprite FaireSprite(Sprite s, Texture2D img, Geometrie.Resultat g, string nom)
        {
            Rect rect = default;
            rect.m_XMin = g.X;
            rect.m_YMin = g.Y;
            rect.m_Width = g.L;
            rect.m_Height = g.H;
            Vector2 pivot = default;
            pivot.x = g.PivotX;
            pivot.y = g.PivotY;
            Vector4 bords = default;
            bords.x = g.BordG;
            bords.y = g.BordB;
            bords.z = g.BordD;
            bords.w = g.BordH;
            // Les sprites des cartes sont découpés en polygones dans des planches partagées : leur rectangle contient aussi des
            // morceaux des objets voisins (tuyaux du réacteur, dossier d'un siège qu'un mannequin cache, caisses...), que le
            // jeu ne dessine jamais, puisqu'il ne dessine que l'intérieur du polygone. Une image de pack refaite d'après ce
            // rectangle les contient aussi : le sprite du pack reprend donc le polygone de l'original (MemeForme), sinon ces
            // morceaux apparaissent, au mauvais endroit et souvent devant le personnage. Seulement si le rectangle empiète
            // sur un autre sprite de la texture (Voisins) : une icône redessinée (bouton Utiliser...) garde toute son
            // image, même si sa silhouette n'est pas celle de l'original. Rectangle plein pour les sprites à bords (étirés
            // « en 9 parties » : le jeu leur fait alors son propre maillage).
            bool aBords = bords.x + bords.y + bords.z + bords.w > 0f;
            bool decouper = !aBords && Reglages.FormeDOrigine.Value && Voisins.Chevauche(s);
            SpriteMeshType maillage = aBords || decouper ? SpriteMeshType.FullRect : SpriteMeshType.Tight;
            Sprite n = Sprite.Create(img, rect, pivot, g.Ppu, 0u, maillage, bords, false);
            if (n is null) return null;
            if (decouper) MemeForme(s, n, g, nom);
            n.name = nom; // même nom que l'original : le code du jeu qui cherche un sprite par son nom le retrouve
            n.hideFlags = HideFlags.DontUnloadUnusedAsset;
            _origine[n.GetInstanceID()] = s;
            _idOrigine[n.GetInstanceID()] = s.GetInstanceID();
            _actifs.Add(n.GetInstanceID());
            _crees.Add(n);
            return n;
        }

        /// <summary>Sprite déjà fait (avant un rechargement) pour ce même original et cette même image, encore vivant.</summary>
        private static Sprite Conserve(string cle)
        {
            if (!_conserves.TryGetValue(cle, out Sprite n)) return null;
            bool vivant;
            try { vivant = n != null; }
            catch { vivant = false; }
            if (!vivant)
            {
                _conserves.Remove(cle);
                return null;
            }
            _actifs.Add(n.GetInstanceID());
            return n;
        }

        private static readonly HashSet<string> _echecsForme = new HashSet<string>();

        /// <summary>
        /// Donne au sprite du pack le maillage du sprite d'origine : mêmes triangles, sommets mis à l'échelle de l'image du
        /// pack. Seul l'intérieur de ces triangles est dessiné, comme pour l'original.
        /// </summary>
        private static void MemeForme(Sprite s, Sprite n, Geometrie.Resultat g, string nom)
        {
            try
            {
                Il2CppStructArray<Vector2> v = s.vertices;
                Il2CppStructArray<ushort> t = s.triangles;
                if (v is null || t is null || v.Length < 3 || t.Length < 3 || t.Length % 3 != 0) return;
                var xy = new float[v.Length * 2];
                for (int i = 0; i < v.Length; i++)
                {
                    Vector2 p = v[i];
                    xy[2 * i] = p.x;
                    xy[2 * i + 1] = p.y;
                }
                Geometrie.VersPixels(xy, g);
                var nv = new Vector2[v.Length];
                for (int i = 0; i < nv.Length; i++)
                {
                    nv[i].x = xy[2 * i];
                    nv[i].y = xy[2 * i + 1];
                }
                var nt = new ushort[t.Length];
                for (int i = 0; i < nt.Length; i++) nt[i] = t[i];
                n.OverrideGeometry(nv, nt);
            }
            catch (Exception e)
            {
                if (_echecsForme.Add(nom))
                    PacksPlugin.Journal.LogWarning($"Sprite « {nom} » : forme d'origine impossible à reprendre ({e.Message}) ; image entière affichée.");
            }
        }

        // ------------------------------------------------------------------ motifs (motifs.txt)

        // sprite fait avec un motif -> sa texture (à détruire avec lui)
        private static readonly Dictionary<int, Texture2D> _texMotif = new Dictionary<int, Texture2D>();

        /// <summary>
        /// Sprite habillé d'un motif : la forme du sprite d'origine (lue sur la carte graphique, jamais enregistrée), et le
        /// motif répété dedans, selon le mode de la règle. Même taille, même pivot, mêmes bords que l'original.
        /// </summary>
        private static Sprite CreerMotif(Sprite s, string nom, Texture2D t, string nomTexture, Motif m)
        {
            if (t is null) return null;
            string cle = s.GetInstanceID() + "|motif|" + m.Pack + "|" + m.Texte + "|" + m.Image.Cle;
            Sprite deja = Conserve(cle);
            if (deja is not null) return deja;
            Color32[] motif = m.Pixels(out int mw, out int mh);
            if (motif is null || mw <= 0 || mh <= 0) return null;
            Rect r = s.rect;
            int w = (int)MathF.Round(r.m_Width), h = (int)MathF.Round(r.m_Height);
            float ppu = s.pixelsPerUnit;
            if (w <= 0 || h <= 0 || ppu <= 0f) return null;
            Rect zone = r;
            int ox = 0, oy = 0;
            if (s.packed)
            {
                if (s.packingRotation != SpritePackingRotation.None) return null; // tourné dans l'atlas : pas pris en charge
                float atlas = s.spriteAtlasTextureScale;
                if (atlas > 0f && MathF.Abs(atlas - 1f) > 0.001f) return null; // atlas réduit : pas pris en charge
                zone = s.textureRect; // lève une exception pour un sprite découpé au plus près (« tight »)
                Vector2 off = s.textureRectOffset;
                ox = (int)MathF.Round(off.x);
                oy = (int)MathF.Round(off.y);
            }
            int zx = (int)MathF.Round(zone.m_XMin), zy = (int)MathF.Round(zone.m_YMin);
            int zw = (int)MathF.Round(zone.m_Width), zh = (int)MathF.Round(zone.m_Height);
            if (zw <= 0 || zh <= 0 || zx < 0 || zy < 0 || zx + zw > t.width || zy + zh > t.height) return null;

            Color32[] original = LireZone(t, zx, zy, zw, zh);
            if (original is null) return null;
            Color32[] px = Poseur.Poser(original, zw, zh, ox, oy, w, h, motif, mw, mh, m.Mode, m.Force, m.Echelle);
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.name = "Motif " + nom;
            Il2CppStructArray<Color32> donnees = px;
            tex.SetPixels32(donnees);
            tex.Apply(false, true);
            tex.filterMode = m.Net ? FilterMode.Point : FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;

            Vector2 piv = s.pivot;
            Vector4 bord = s.border;
            Geometrie.Resultat g = Geometrie.ImageEntiere(w, h, piv.x, piv.y, ppu, bord.x, bord.y, bord.z, bord.w, w, h);
            Sprite n = FaireSprite(s, tex, g, nom);
            if (n is null)
            {
                Object.Destroy(tex);
                return null;
            }
            _texMotif[n.GetInstanceID()] = tex;
            _conserves[cle] = n;
            if (Reglages.JournalDetaille.Value)
                PacksPlugin.Journal.LogInfo($"Motif : « {nom} » ({w} x {h}, texture « {nomTexture} ») <- {m.Image.Nom}, {m.Mode.ToString().ToLowerInvariant()}" +
                                            (m.Force < 1f ? $" {m.Force * 100f:0} %" : "") + (m.Echelle != 1f ? $" x{m.Echelle:0.##}" : "") + ".");
            return n;
        }

        /// <summary>
        /// Pixels d'une zone d'une texture du jeu, rangée par rangée de bas en haut. Les textures du jeu ne sont pas lisibles
        /// directement : la carte graphique la recopie dans une texture de rendu, d'où on lit la zone.
        /// </summary>
        private static Color32[] LireZone(Texture2D t, int x, int y, int w, int h)
        {
            RenderTexture rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            RenderTexture avant = RenderTexture.active;
            Texture2D lu = null;
            try
            {
                Graphics.Blit(t, rt);
                RenderTexture.active = rt;
                lu = new Texture2D(w, h, TextureFormat.RGBA32, false);
                Rect zone = default;
                zone.m_XMin = x;
                zone.m_YMin = y;
                zone.m_Width = w;
                zone.m_Height = h;
                lu.ReadPixels(zone, 0, 0, false);
                lu.Apply(false, false);
                Il2CppStructArray<Color32> a = lu.GetPixels32();
                var px = new Color32[a.Length];
                for (int i = 0; i < px.Length; i++) px[i] = a[i];
                return px;
            }
            finally
            {
                RenderTexture.active = avant;
                RenderTexture.ReleaseTemporary(rt);
                if (lu is not null) Object.Destroy(lu);
            }
        }

        private static void DetruireTextureMotif(int idSprite)
        {
            if (!_texMotif.TryGetValue(idSprite, out Texture2D tx)) return;
            _texMotif.Remove(idSprite);
            try { Object.Destroy(tx); } catch { /* déjà détruite */ }
        }

        // ------------------------------------------------------------------ scènes et rechargement

        public static void NouvelleScene()
        {
            _lotR = null;
            _lotI = null;
            _bientot.Clear();
            Elaguer();
            Voisins.Oublier();
            _prochaine = 0;
            _rafaleJusqua = Maintenant + 6;
            _resume = !Packs.Vide;
        }

        public static void Relancer()
        {
            _prochaine = 0;
            _rafaleJusqua = Maintenant + 2;
            _resume = !Packs.Vide;
        }

        /// <summary>
        /// Changement de scène : oublie les objets détruits, rend au jeu les originaux qui ne sont plus remplacés nulle part,
        /// et détruit les sprites faits avec un motif (ils ont leur propre texture) dont l'original n'existe plus et que plus
        /// rien n'affiche. Les autres sprites des packs restent (petits : l'image du pack reste chargée de toute façon), car le
        /// jeu en garde parfois une copie.
        /// </summary>
        private static void Elaguer()
        {
            var morts = new List<int>();
            foreach (KeyValuePair<int, Cible> kv in _cibles)
            {
                bool vivant;
                try { vivant = kv.Value.R is not null ? kv.Value.R != null : kv.Value.I != null; }
                catch { vivant = false; }
                if (!vivant) morts.Add(kv.Key);
            }
            foreach (int id in morts) _cibles.Remove(id);
            _animees.RemoveAll(c => !_cibles.ContainsKey(c.Id));
            _introuvables.Clear();
            if (_origine.Count == 0) return;

            HashSet<int> affiches = SpritesAffiches();
            var utiles = new HashSet<int>();
            foreach (int idn in affiches)
                if (_idOrigine.TryGetValue(idn, out int io)) utiles.Add(io);
            Relacher(utiles);

            var detruire = new HashSet<int>();
            foreach (KeyValuePair<int, Texture2D> kv in _texMotif)
                if (!affiches.Contains(kv.Key) && OriginalVivant(kv.Key, false) is null) detruire.Add(kv.Key);
            if (detruire.Count == 0) return;
            var garder = new List<Sprite>(_crees.Count);
            foreach (Sprite n in _crees)
            {
                int id;
                try { id = n.GetInstanceID(); }
                catch { continue; }
                if (!detruire.Contains(id)) { garder.Add(n); continue; }
                try { Object.Destroy(n); } catch { /* déjà détruit */ }
                DetruireTextureMotif(id);
            }
            _crees.Clear();
            _crees.AddRange(garder);
            foreach (int id in detruire)
            {
                _origine.Remove(id);
                _idOrigine.Remove(id);
            }
            _actifs.ExceptWith(detruire);
            var morts2 = new List<string>();
            foreach (KeyValuePair<string, Sprite> kv in _conserves)
                if (detruire.Contains(SansErreurId(kv.Value))) morts2.Add(kv.Key);
            foreach (string k in morts2) _conserves.Remove(k);
            var cles = new List<int>();
            foreach (KeyValuePair<int, Sprite> kv in _remplacement)
                if (kv.Value is not null && detruire.Contains(SansErreurId(kv.Value))) cles.Add(kv.Key);
            foreach (int k in cles) _remplacement.Remove(k);
        }

        private static int SansErreurId(Sprite s)
        {
            try { return s.GetInstanceID(); } catch { return 0; }
        }

        /// <summary>
        /// Commande d'essai « decharger [brut] » : le jeu décharge les images que plus rien n'utilise
        /// (Resources.UnloadUnusedAssets, ce qu'il fait lui-même de temps en temps) ; « brut » rend d'abord au jeu les
        /// originaux gardés, comme avant la version 1.0.3.
        /// </summary>
        public static string Decharger(string[] w)
        {
            bool brut = w.Length > 1 && w[1].Equals("brut", StringComparison.OrdinalIgnoreCase);
            int gardes = _gardes.Count;
            if (brut) Relacher(null);
            Resources.UnloadUnusedAssets();
            return brut ? $"lancé ({gardes} originaux rendus au jeu avant)" : $"lancé ({gardes} originaux gardés)";
        }

        /// <summary>Commande d'essai « etat » : images des packs affichées, et leurs originaux déchargés par le jeu.</summary>
        public static string Etat()
        {
            HashSet<int> affiches = SpritesAffiches();
            int decharges = 0;
            var noms = new List<string>();
            foreach (Sprite n in _crees)
            {
                int id = SansErreurId(n);
                if (id == 0 || !affiches.Contains(id) || !_origine.TryGetValue(id, out Sprite o) || Vivant(o)) continue;
                decharges++;
                string nom = SansErreur(() => n.name);
                if (noms.Count < 15 && !noms.Contains(nom)) noms.Add(nom);
            }
            return $"{affiches.Count} images de pack affichées, {decharges} dont l'original a été déchargé" +
                   (noms.Count > 0 ? " (" + string.Join(" ", noms) + ")" : "") + $", {_gardes.Count} originaux gardés";
        }

        /// <summary>Identifiants des sprites des packs affichés par un objet chargé (scènes, et modèles en mémoire).</summary>
        private static HashSet<int> SpritesAffiches()
        {
            var vus = new HashSet<int>();
            Il2CppReferenceArray<SpriteRenderer> rs = Tous<SpriteRenderer>();
            if (rs is not null)
                for (int i = 0; i < rs.Length; i++)
                {
                    try
                    {
                        SpriteRenderer r = rs[i];
                        Sprite s = r is not null ? r.sprite : null;
                        if (s is not null && _origine.ContainsKey(s.GetInstanceID())) vus.Add(s.GetInstanceID());
                    }
                    catch { /* détruit */ }
                }
            Il2CppReferenceArray<Image> ims = Tous<Image>();
            if (ims is not null)
                for (int i = 0; i < ims.Length; i++)
                {
                    try
                    {
                        Image im = ims[i];
                        Sprite s = im is not null ? im.sprite : null;
                        if (s is not null && _origine.ContainsKey(s.GetInstanceID())) vus.Add(s.GetInstanceID());
                    }
                    catch { /* détruit */ }
                }
            return vus;
        }

        /// <summary>
        /// Remet les images d'origine partout (objets des scènes et modèles). Les sprites faits avec les packs sont gardés
        /// (réutilisés si le même pack revient), jamais détruits : le jeu en garde parfois une copie.
        /// Renvoie le nombre d'objets remis.
        /// </summary>
        public static int ToutRemettre()
        {
            _lotR = null;
            _lotI = null;
            _bientot.Clear();
            _introuvables.Clear();
            _retrouves = _orphelins = 0;
            int remis = 0;
            if (_crees.Count > 0)
            {
                Il2CppReferenceArray<SpriteRenderer> rs = Tous<SpriteRenderer>();
                if (rs is not null)
                    for (int i = 0; i < rs.Length; i++) remis += Remettre(rs[i], null);
                Il2CppReferenceArray<Image> ims = Tous<Image>();
                if (ims is not null)
                    for (int i = 0; i < ims.Length; i++) remis += Remettre(null, ims[i]);
            }
            // Les sprites faits avec les packs et leurs textures ne sont PAS détruits (voir _conserves) : le jeu en garde
            // parfois une copie ailleurs que sur l'objet qui l'affiche. Ils resservent si le même pack revient.
            // Les originaux sont de nouveau affichés : le jeu peut les gérer lui-même.
            Relacher(null);
            if (_retrouves > 0 || _orphelins > 0)
                PacksPlugin.Journal.LogInfo($"Rechargement : {_retrouves} images d'origine rechargées (le jeu les avait libérées)" +
                                            (_orphelins > 0 ? $", {_orphelins} introuvables (l'image du pack d'avant reste sur ces objets)." : "."));
            _actifs.Clear();
            _remplacement.Clear();
            _cibles.Clear();
            _animees.Clear();
            _echecs.Clear();
            Voisins.Oublier();
            return remis;
        }

        private static int Remettre(SpriteRenderer r, Image im)
        {
            if (r is null && im is null) return 0;
            try
            {
                Sprite s = r is not null ? r.sprite : im.sprite;
                if (s is null) return 0;
                int id = s.GetInstanceID();
                if (!_origine.ContainsKey(id)) return 0;
                Sprite o = OriginalVivant(id, true);
                if (o is null)
                {
                    // Original introuvable : remettre un sprite détruit laisserait l'objet vide (et le chat plantait à
                    // l'ouverture). L'image du pack d'avant reste sur cet objet.
                    _orphelins++;
                    return 0;
                }
                if (r is not null) r.sprite = o;
                else im.sprite = o;
                return 1;
            }
            catch { return 0; }
        }
    }

    /// <summary>Calculs de taille et de pivot (purs : aucun appel au jeu).</summary>
    internal static class Geometrie
    {
        public struct Resultat
        {
            public float X, Y, L, H;               // zone de l'image du pack, en pixels
            public float PivotX, PivotY;           // pivot, de 0 à 1 dans la zone
            public float Ppu;                      // pixels de l'image du pack par unité du jeu
            public float BordG, BordB, BordD, BordH; // bords des sprites étirés « en 9 parties », en pixels de l'image
        }

        /// <summary>Les proportions sont-elles les mêmes (à 2 % près) ?</summary>
        public static bool MemesProportions(float w, float h, float W, float H) =>
            w > 0f && h > 0f && W > 0f && H > 0f && MathF.Abs(W * h / (H * w) - 1f) <= 0.02f;

        /// <summary>
        /// L'image entière (W x H pixels) à la place d'un sprite de w x h pixels : l'échelle k (pixels de l'image par pixel
        /// d'origine) fait tenir l'image dans la place du sprite ; avec les mêmes proportions, la taille est exactement la même.
        /// </summary>
        public static Resultat ImageEntiere(float w, float h, float pivX, float pivY, float ppu,
                                            float bG, float bB, float bD, float bH, int W, int H)
        {
            float k = MathF.Max(W / w, H / h);
            var g = new Resultat { X = 0f, Y = 0f, L = W, H = H, PivotX = pivX / w, PivotY = pivY / h, Ppu = ppu * k };
            Bords(ref g, bG * k, bB * k, bD * k, bH * k);
            return g;
        }

        /// <summary>
        /// Texture entière remplacée par une image W x H (échelles sx, sy) : le sprite garde sa place dans la texture.
        /// (x, y, l, h) = sa zone dans la texture d'origine ; (ox, oy) = décalage de cette zone dans le sprite (atlas) ;
        /// atlas = échelle de l'atlas (1 hors atlas).
        /// </summary>
        public static Resultat DansLaTexture(float x, float y, float l, float h, float ox, float oy, float atlas,
                                             float pivX, float pivY, float ppu, float bG, float bB, float bD, float bH,
                                             float sx, float sy, int W, int H)
        {
            float x0 = Borne(MathF.Round(x * sx), 0f, W), y0 = Borne(MathF.Round(y * sy), 0f, H);
            float x1 = Borne(MathF.Round((x + l) * sx), 0f, W), y1 = Borne(MathF.Round((y + h) * sy), 0f, H);
            var g = new Resultat { X = x0, Y = y0, L = MathF.Max(1f, x1 - x0), H = MathF.Max(1f, y1 - y0) };
            if (g.X + g.L > W) g.X = W - g.L;
            if (g.Y + g.H > H) g.Y = H - g.H;
            // Taille en unités de la zone d'origine : (l / atlas) / ppu ; la nouvelle zone doit garder cette taille.
            float lOrig = l / atlas, hOrig = h / atlas;
            g.Ppu = ppu * g.L / lOrig;
            g.PivotX = (pivX - ox) / lOrig;
            g.PivotY = (pivY - oy) / hOrig;
            float k = g.L / lOrig;
            Bords(ref g, bG * k, bB * k, bD * k, bH * k);
            return g;
        }

        /// <summary>
        /// Sommets d'un maillage de sprite (en unités du jeu depuis le pivot ; x et y à la suite) mis en pixels du rectangle
        /// de l'image du pack (0, 0 = coin bas gauche), comme les attend Sprite.OverrideGeometry, et bornés à ce rectangle.
        /// </summary>
        public static void VersPixels(float[] xy, Resultat g)
        {
            float px = g.PivotX * g.L, py = g.PivotY * g.H;
            for (int i = 0; i + 1 < xy.Length; i += 2)
            {
                xy[i] = Borne(xy[i] * g.Ppu + px, 0f, g.L);
                xy[i + 1] = Borne(xy[i + 1] * g.Ppu + py, 0f, g.H);
            }
        }

        private static void Bords(ref Resultat g, float bG, float bB, float bD, float bH)
        {
            if (bG + bD > g.L) { float f = g.L / (bG + bD); bG *= f; bD *= f; }
            if (bB + bH > g.H) { float f = g.H / (bB + bH); bB *= f; bH *= f; }
            g.BordG = MathF.Round(bG);
            g.BordB = MathF.Round(bB);
            g.BordD = MathF.Round(bD);
            g.BordH = MathF.Round(bH);
        }

        private static float Borne(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    }
}
