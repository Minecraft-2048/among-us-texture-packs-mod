using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx.Unity.IL2CPP.Utils;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AmongUsPacks
{
    /// <summary>
    /// Commandes d'essai de l'interface (fichier BepInEx/packs-commandes.txt), sans souris ni clavier, pour vérifier un pack
    /// sur les fenêtres des tâches et le chat pendant que le jeu est derrière les autres fenêtres. Entraînement seulement.
    ///   tache liste              : les tâches du joueur (type et salle) ; « ok » dès que la carte est prête
    ///   tache toutes             : les types de tâches de la carte
    ///   tache &lt;TaskTypes&gt;        : va à la console de cette tâche (ajoutée au joueur s'il ne l'a pas, comme l'ordinateur de
    ///                              l'Entraînement) et l'ouvre comme le bouton Utiliser (FixWiring, SwipeCard...)
    ///   tache fermer             : ferme la fenêtre ouverte
    ///   tache photo &lt;nom&gt;        : photo de tout l'écran (toutes les caméras, interface comprise), JPG 1280 x 720
    ///   tache noter &lt;nom&gt;        : ce qui s'affiche dans la fenêtre ouverte, ou le chat (images, teintes, textes et couleurs),
    ///                              dans _originaux/Interface/fenetres/&lt;nom&gt;.txt
    ///   tache tour &lt;carte&gt; &lt;état&gt; : ouvre, note et photographie tour à tour chaque tâche, chaque ordinateur et le chat
    ///                              (photos &lt;carte&gt;-&lt;fenêtre&gt;-&lt;état&gt;) ; « TOUR|fin|... » dans le journal à la fin
    ///   tache menu               : quitte l'Entraînement et revient au menu principal (pour changer de carte sans relancer le jeu)
    ///   chat ouvrir | fermer     : ouvre ou ferme le chat ; chat message &lt;texte&gt; : une bulle du joueur dans le chat
    /// </summary>
    internal static class EssaisInterface
    {
        public static string Tache(string[] w)
        {
            if (!TutorialManager.InstanceExists) return "refusé hors de l'Entraînement";
            if (w.Length < 2) return "refusé : tache liste | toutes | <type> | fermer | photo <nom> | noter <nom> | tour <carte> <état> | menu";
            try { return TacheImpl(w); }
            catch (Exception e) { return "erreur : " + e.Message; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string TacheImpl(string[] w)
        {
            PlayerControl p = PlayerControl.LocalPlayer;
            ShipStatus ship = ShipStatus.Instance;
            if (p == null || ship == null) return "pas de partie";
            switch (w[1].ToLowerInvariant())
            {
                case "fermer":
                    Minigame m = Minigame.Instance;
                    if (m == null) return "aucune fenêtre ouverte";
                    m.Close();
                    return "ok";
                case "menu":
                    // quitte l'Entraînement comme le bouton « Quitter » des réglages (le pilote d'AmongUs3D peut alors changer de carte)
                    AmongUsClient client = AmongUsClient.Instance;
                    if (client == null) return "pas de partie";
                    client.ExitGame(DisconnectReasons.ExitGame);
                    return "ok";
                case "liste":
                    var noms = new List<string>();
                    foreach (PlayerTask t in p.myTasks)
                        if (t != null) noms.Add(t.TaskType + "(" + t.StartAt + (t.IsComplete ? ",faite" : "") + ")");
                    return "ok " + string.Join(" ", noms);
                case "toutes":
                    return "ok " + string.Join(" ", TypesDeLaCarte(ship));
                case "photo":
                    return Photo(w.Length > 2 ? w[2] : "ecran");
                case "noter":
                    return Noter(w.Length > 2 ? w[2] : null);
                case "tour":
                    if (_tour) return "un tour est déjà en cours";
                    _tour = true;
                    HudManager.Instance.StartCoroutine(Tour(w.Length > 2 ? w[2] : "carte", w.Length > 3 ? w[3] : "sans"));
                    return "ok tour lancé";
                default:
                    return Enum.TryParse(w[1], true, out TaskTypes type) ? Ouvrir(type) : "tâche inconnue";
            }
        }

        // ------------------------------------------------------------------------------------------------------------
        // Tâches
        // ------------------------------------------------------------------------------------------------------------

        private static List<NormalPlayerTask> TachesDeLaCarte(ShipStatus ship)
        {
            var l = new List<NormalPlayerTask>();
            void Ajouter(Il2CppReferenceArray<NormalPlayerTask> t)
            {
                for (int i = 0; t is not null && i < t.Length; i++)
                    if (t[i] != null) l.Add(t[i]);
            }
            Ajouter(ship.CommonTasks);
            Ajouter(ship.LongTasks);
            Ajouter(ship.ShortTasks);
            return l;
        }

        private static List<TaskTypes> TypesDeLaCarte(ShipStatus ship)
        {
            var l = new List<TaskTypes>();
            foreach (NormalPlayerTask t in TachesDeLaCarte(ship))
                if (!l.Contains(t.TaskType)) l.Add(t.TaskType);
            return l;
        }

        /// <summary>La tâche de ce type du joueur, sinon ajoutée d'après le modèle de la carte (comme l'ordinateur de l'Entraînement).</summary>
        private static PlayerTask TacheDuJoueur(TaskTypes type, PlayerControl p, ShipStatus ship)
        {
            foreach (PlayerTask t in p.myTasks)
                if (t != null && t.TaskType == type && !t.IsComplete) return t;
            foreach (NormalPlayerTask modele in TachesDeLaCarte(ship))
            {
                if (modele.TaskType != type) continue;
                NormalPlayerTask t = Object.Instantiate(modele, p.transform);
                t.Id = GameData.Instance.TutOnlyAddTask(p.PlayerId);
                t.Owner = p;
                t.Initialize();
                p.myTasks.Add(t);
                return t;
            }
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Ouvrir(TaskTypes type)
        {
            PlayerControl p = PlayerControl.LocalPlayer;
            ShipStatus ship = ShipStatus.Instance;
            if (Minigame.Instance != null) Minigame.Instance.Close();
            PlayerTask tache = TacheDuJoueur(type, p, ship);
            if (tache == null) return "pas de tâche de ce type sur cette carte";
            string echec = null;
            foreach (Console c in ship.AllConsoles)
            {
                if (c == null) continue;
                bool valide;
                try { valide = tache.ValidConsole(c); }
                catch { valide = false; }
                if (!valide) continue;
                AllerA(p, c.transform.position);
                try { c.Use(); }
                catch (Exception e) { echec = e.Message; }
                if (Minigame.Instance == null) echec = OuvrirFenetre(tache.GetMinigamePrefab(), c, tache) ?? echec;
                if (Minigame.Instance != null) return "ok " + Minigame.Instance.name;
            }
            return "pas de fenêtre ouverte" + (echec != null ? " (" + echec + ")" : "");
        }

        /// <summary>Ouvre une fenêtre comme le fait la console du jeu (utile si la console est refusée : mur, distance...).</summary>
        private static string OuvrirFenetre(Minigame modele, Console c, PlayerTask tache)
        {
            if (modele == null) return "pas de fenêtre pour cette tâche";
            try
            {
                Minigame m = Object.Instantiate(modele, Camera.main.transform, false);
                Vector3 pos = default;
                pos.z = -50f;
                m.transform.localPosition = pos;
                if (c != null) m.Console = c;
                m.Begin(tache);
                return null;
            }
            catch (Exception e) { return e.Message; }
        }

        private static void AllerA(PlayerControl p, Vector3 pos)
        {
            Vector2 v = default;
            v.x = pos.x;
            v.y = pos.y;
            p.NetTransform.SnapTo(v);
        }

        // ------------------------------------------------------------------------------------------------------------
        // Tour de toutes les fenêtres
        // ------------------------------------------------------------------------------------------------------------

        private static bool _tour;

        private static IEnumerator Tour(string carte, string etat)
        {
            int fenetres = 0;
            var ratees = new List<string>();
            foreach (TaskTypes type in TypesSansErreur())
            {
                string r = SansErreur(() => Ouvrir(type));
                for (float t = Time.unscaledTime + 1.6f; Time.unscaledTime < t;) yield return null;
                if (FenetreOuverte())
                {
                    fenetres++;
                    Releve(carte + "-" + type, etat);
                }
                else ratees.Add(type + " : " + r);
                Fermer();
                for (float t = Time.unscaledTime + 2f; Time.unscaledTime < t && FenetreOuverte();) yield return null;
                for (float t = Time.unscaledTime + 0.5f; Time.unscaledTime < t;) yield return null;
            }
            // ordinateurs de la carte (caméras, bouton d'urgence, registre des portes, signes vitaux...)
            foreach (SystemConsole s in Ordinateurs())
            {
                string nom = SansErreur(() => s.MinigamePrefab.name);
                string r = SansErreur(() => OuvrirOrdinateur(s));
                for (float t = Time.unscaledTime + 1.6f; Time.unscaledTime < t;) yield return null;
                if (FenetreOuverte())
                {
                    fenetres++;
                    Releve(carte + "-ordinateur-" + nom, etat);
                }
                else ratees.Add("ordinateur " + nom + " : " + r);
                Fermer();
                for (float t = Time.unscaledTime + 2f; Time.unscaledTime < t && FenetreOuverte();) yield return null;
                for (float t = Time.unscaledTime + 0.5f; Time.unscaledTime < t;) yield return null;
            }
            // chat : bulles du joueur et d'un autre, puis discussion rapide
            SansErreur(() => Chat(new[] { "chat", "ouvrir" }));
            for (float t = Time.unscaledTime + 1.2f; Time.unscaledTime < t;) yield return null;
            SansErreur(BullesDEssai);
            for (float t = Time.unscaledTime + 1.5f; Time.unscaledTime < t;) yield return null;
            fenetres++;
            Releve(carte + "-chat", etat);
            SansErreur(() => DiscussionRapide(true));
            for (float t = Time.unscaledTime + 1.5f; Time.unscaledTime < t;) yield return null;
            Releve(carte + "-chat-rapide", etat);
            SansErreur(() => DiscussionRapide(false));
            SansErreur(() => Chat(new[] { "chat", "fermer" }));
            for (float t = Time.unscaledTime + 1f; Time.unscaledTime < t;) yield return null;
            _tour = false;
            PacksPlugin.Journal.LogInfo($"TOUR|fin|{carte} {etat} : {fenetres} fenêtres" + (ratees.Count > 0 ? " ; ratées : " + string.Join(" ; ", ratees) : ""));
        }

        private static List<TaskTypes> TypesSansErreur()
        {
            try { return TypesDeLaCarte(ShipStatus.Instance); }
            catch (Exception e)
            {
                PacksPlugin.Journal.LogWarning("Tour : liste des tâches impossible : " + e.Message);
                return new List<TaskTypes>();
            }
        }

        private static List<SystemConsole> Ordinateurs()
        {
            var l = new List<SystemConsole>();
            try
            {
                var vus = new HashSet<string>();
                foreach (SystemConsole s in Object.FindObjectsOfType<SystemConsole>())
                    if (s != null && s.MinigamePrefab != null && vus.Add(s.MinigamePrefab.name)) l.Add(s);
            }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Tour : ordinateurs introuvables : " + e.Message); }
            return l;
        }

        private static string OuvrirOrdinateur(SystemConsole s)
        {
            if (Minigame.Instance != null) Minigame.Instance.Close();
            AllerA(PlayerControl.LocalPlayer, s.transform.position);
            try { s.Use(); }
            catch { }
            if (Minigame.Instance != null) return "ok";
            return OuvrirFenetre(s.MinigamePrefab, null, null) ?? "ok";
        }

        private static bool FenetreOuverte()
        {
            try { return Minigame.Instance != null; }
            catch { return false; }
        }

        private static void Fermer()
        {
            try { if (Minigame.Instance != null) Minigame.Instance.Close(); }
            catch (Exception e)
            {
                PacksPlugin.Journal.LogDebug("Tour : fermeture : " + e.Message);
                try { Minigame.Instance.ForceClose(); }
                catch { }
            }
        }

        private static void Releve(string nom, string etat)
        {
            string n = SansErreur(() => Noter(nom));
            string p = SansErreur(() => Photo(nom + "-" + etat));
            PacksPlugin.Journal.LogInfo($"TOUR|{nom}|{n}|{p}");
        }

        private static string SansErreur(Func<string> f)
        {
            try { return f(); }
            catch (Exception e) { return "erreur : " + e.Message; }
        }

        // ------------------------------------------------------------------------------------------------------------
        // Photo et relevé d'une fenêtre
        // ------------------------------------------------------------------------------------------------------------

        private static string NomDeFichier(string nom) => string.Concat((nom ?? "").Split(Path.GetInvalidFileNameChars()));

        /// <summary>Tout l'écran : toutes les caméras, dans leur ordre (la carte, puis l'interface), en JPG 1280 x 720.</summary>
        private static string Photo(string nom)
        {
            nom = NomDeFichier(nom);
            if (nom.Length == 0) nom = "ecran";
            const int L = 1280, H = 720;
            var cams = new List<Camera>();
            foreach (Camera c in Camera.allCameras)
                if (c != null && c.enabled && c.targetTexture == null) cams.Add(c);
            if (cams.Count == 0) return "refusé : pas de caméra";
            cams.Sort((a, b) => a.depth.CompareTo(b.depth));
            RenderTexture rt = RenderTexture.GetTemporary(L, H, 24, RenderTextureFormat.ARGB32);
            RenderTexture avant = RenderTexture.active;
            Texture2D tex = null;
            try
            {
                foreach (Camera c in cams)
                {
                    try
                    {
                        c.targetTexture = rt;
                        c.Render();
                    }
                    finally { c.targetTexture = null; }
                }
                RenderTexture.active = rt;
                tex = new Texture2D(L, H, TextureFormat.RGB24, false);
                Rect zone = default;
                zone.m_Width = L;
                zone.m_Height = H;
                tex.ReadPixels(zone, 0, 0, false);
                tex.Apply(false, false);
                var jpg = ImageConversion.EncodeToJPG(tex, 88);
                var octets = new byte[jpg.Length];
                for (int i = 0; i < octets.Length; i++) octets[i] = jpg[i];
                Directory.CreateDirectory(Essais.DossierPhotos);
                File.WriteAllBytes(Path.Combine(Essais.DossierPhotos, nom + ".jpg"), octets);
                return "ok " + cams.Count + " caméras";
            }
            finally
            {
                RenderTexture.active = avant;
                RenderTexture.ReleaseTemporary(rt);
                if (tex is not null) Object.Destroy(tex);
            }
        }

        /// <summary>
        /// Images et textes visibles de la fenêtre ouverte (sinon du chat ouvert), du fond vers l'avant : sprite d'origine,
        /// teinte, place et taille dans la fenêtre, dessin, et couleur des textes. Sert à savoir quelles images le jeu teinte
        /// et quels textes se trouvent sur quelles images.
        /// </summary>
        private static string Noter(string nom)
        {
            Transform racine;
            string fenetre;
            Minigame m = Minigame.Instance;
            if (m != null)
            {
                racine = m.transform;
                fenetre = m.name;
            }
            else
            {
                ChatController chat = HudManager.InstanceExists ? HudManager.Instance.Chat : null;
                if (chat == null || chat.IsClosedOrClosing) return "aucune fenêtre ouverte";
                racine = chat.transform;
                fenetre = "Chat";
            }
            fenetre = (fenetre ?? "").Replace("(Clone)", "").Trim();
            var inv = CultureInfo.InvariantCulture;
            Vector3 o = racine.position;
            var lignes = new List<(float z, int ordre, string ligne)>();
            int images = 0, textes = 0;
            string Couleur(Color c) => "#" + Octet(c.r) + Octet(c.g) + Octet(c.b) + Octet(c.a);
            string Place(Bounds b) => string.Format(inv, "{0:0.###},{1:0.###}\t{2:0.###} x {3:0.###}", b.center.x - o.x, b.center.y - o.y, b.size.x, b.size.y);
            foreach (SpriteRenderer r in racine.GetComponentsInChildren<SpriteRenderer>(false))
            {
                try
                {
                    if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                    Sprite s = r.sprite;
                    if (s is null) continue;
                    bool remplace = Remplaceur.EstANous(s.GetInstanceID());
                    s = Remplaceur.Original(s);
                    Texture2D t = s.texture;
                    Vector4 bord = s.border;
                    string dessin = r.drawMode.ToString();
                    if (r.drawMode != SpriteDrawMode.Simple)
                        dessin += string.Format(inv, " {0:0.##}x{1:0.##}", r.size.x, r.size.y);
                    lignes.Add((r.transform.position.z, r.sortingOrder, string.Join("\t", new[]
                    {
                        "image", Chemin(r.transform, racine), s.name, t is null ? "-" : t.name, Couleur(r.color), dessin,
                        string.Format(inv, "{0:0},{1:0},{2:0},{3:0}", bord.x, bord.y, bord.z, bord.w), Place(r.bounds),
                        r.transform.position.z.ToString("0.###", inv), r.sortingOrder.ToString(inv), r.maskInteraction.ToString(),
                        SansErreur(() => r.sharedMaterial.shader.name), remplace ? "pack" : "origine",
                    })));
                    images++;
                }
                catch { }
            }
            foreach (TMPro.TextMeshPro t in racine.GetComponentsInChildren<TMPro.TextMeshPro>(false))
            {
                try
                {
                    if (!t.enabled || !t.gameObject.activeInHierarchy || string.IsNullOrWhiteSpace(t.text)) continue;
                    MeshRenderer rendu = t.GetComponent<MeshRenderer>();
                    if (rendu == null || !rendu.enabled) continue;
                    string texte = t.text.Replace("\t", " ").Replace("\r", "").Replace("\n", " / ");
                    if (texte.Length > 60) texte = texte.Substring(0, 60);
                    lignes.Add((t.transform.position.z, rendu.sortingOrder, string.Join("\t", new[]
                    {
                        "texte", Chemin(t.transform, racine), texte, "-", Couleur(t.color), "taille " + t.fontSize.ToString("0.##", inv),
                        "-", Place(rendu.bounds), t.transform.position.z.ToString("0.###", inv), rendu.sortingOrder.ToString(inv), "-",
                        SansErreur(() => t.fontSharedMaterial.name), "-",
                    })));
                    textes++;
                }
                catch { }
            }
            var sb = new StringBuilder();
            sb.AppendLine("# Fenêtre « " + fenetre + " » : ce qui s'y affiche, du fond vers l'avant (commande « tache noter »).");
            sb.AppendLine("# genre\tchemin\tsprite ou texte\ttexture\tteinte\tdessin\tbords g,b,d,h\tcentre x,y\tlargeur x hauteur\tz\tordre\tmasque\tmatériau\tétat");
            foreach (var l in lignes.OrderBy(x => x.ordre).ThenByDescending(x => x.z)) sb.AppendLine(l.ligne);
            string dossier = Path.Combine(Export.Dossier, Export.Interface, "fenetres");
            Directory.CreateDirectory(dossier);
            string fichier = NomDeFichier(string.IsNullOrEmpty(nom) ? fenetre : nom);
            File.WriteAllText(Path.Combine(dossier, fichier + ".txt"), sb.ToString(), new UTF8Encoding(true));
            return $"ok {fenetre} : {images} images, {textes} textes";
        }

        private static string Octet(float v) => ((int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f)).ToString("X2", CultureInfo.InvariantCulture);

        private static string Chemin(Transform t, Transform racine)
        {
            var parts = new List<string>();
            for (Transform c = t; c is not null && c.Pointer != racine.Pointer; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts).Replace("\t", " ");
        }

        // ------------------------------------------------------------------------------------------------------------
        // Chat
        // ------------------------------------------------------------------------------------------------------------

        public static string Chat(string[] w)
        {
            if (!HudManager.InstanceExists) return "pas de HUD";
            try { return ChatImpl(w); }
            catch (Exception e) { return "erreur : " + e.Message; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ChatImpl(string[] w)
        {
            ChatController chat = HudManager.Instance.Chat;
            if (chat == null) return "pas de chat";
            string quoi = w.Length > 1 ? w[1].ToLowerInvariant() : "ouvrir";
            switch (quoi)
            {
                case "ouvrir":
                    chat.SetVisible(true);
                    if (chat.IsClosedOrClosing) chat.Toggle();
                    return "ok";
                case "fermer":
                    if (!chat.IsClosedOrClosing) chat.Toggle();
                    return "ok";
                case "message":
                    PlayerControl p = PlayerControl.LocalPlayer;
                    if (p == null) return "pas de joueur";
                    chat.AddChat(p, w.Length > 2 ? string.Join(" ", w, 2, w.Length - 2) : "Bonjour !", false);
                    return "ok";
                default:
                    return "refusé : chat ouvrir | fermer | message <texte>";
            }
        }

        /// <summary>Quelques bulles d'essai : un autre joueur (mannequin de l'Entraînement), le joueur, un avertissement.</summary>
        private static string BullesDEssai()
        {
            ChatController chat = HudManager.Instance.Chat;
            PlayerControl moi = PlayerControl.LocalPlayer;
            foreach (PlayerControl p in PlayerControl.AllPlayerControls)
            {
                if (p == null || p.PlayerId == moi.PlayerId) continue;
                chat.AddChat(p, "Salut, on fait les tâches ?", false);
                break;
            }
            chat.AddChat(moi, "Je vais réparer les fils en Électrique, puis je passe à Navigation.", false);
            try { chat.AddChatWarning("Avertissement du chat"); }
            catch { }
            return "ok";
        }

        private static string DiscussionRapide(bool ouvrir)
        {
            ChatController chat = HudManager.Instance.Chat;
            AmongUs.QuickChat.QuickChatMenu menu = chat.quickChatMenu;
            if (menu == null) return "pas de discussion rapide";
            if (ouvrir) chat.OpenQuickChat();
            else if (menu.IsOpen) menu.Close();
            return "ok";
        }
    }
}
