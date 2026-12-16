using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AmongUsPacks
{
    /// <summary>
    /// Packs de textures à la manière de Minecraft : des images PNG rangées dans BepInEx/packs-de-textures/&lt;pack&gt;/ et
    /// nommées comme les sprites du jeu remplacent ces sprites à l'écran. Le joueur choisit les packs actifs et leur ordre
    /// dans les réglages (le premier passe avant les autres) ; F3 + T les recharge en jeu, F3 + L écrit la liste des
    /// sprites (noms et tailles seulement, jamais les images du jeu).
    /// </summary>
    [BepInPlugin(Id, Nom, Version)]
    public class PacksPlugin : BasePlugin
    {
        public const string Id = "fr.mods.amongus.packs";
        public const string Nom = "Packs de textures";
        public const string Version = "1.0.3";

        internal static ManualLogSource Journal;
        private Harmony _harmonie;

        public override void Load()
        {
            Journal = Log;
            Reglages.Lier(Config);
            Packs.Indexer();

            _harmonie = new Harmony(Id);
            foreach (Type p in new[] { typeof(PatchOngletGraphismes), typeof(PatchOuvertureDesReglages), typeof(PatchFermetureDesReglages) })
            {
                try { _harmonie.PatchAll(p); }
                catch (Exception e) { Log.LogWarning("Écran « Packs de textures » des réglages indisponible (" + p.Name + ") : " + e.Message); }
            }
            try { _harmonie.PatchAll(typeof(PatchMinigame)); }
            catch (Exception e)
            {
                Log.LogWarning("Fenêtres des tâches : remplacement immédiat indisponible (" + e.Message +
                               ") ; elles seront traitées par la recherche régulière.");
            }

            AddComponent<PacksBehaviour>();
            Log.LogInfo($"{Nom} {Version} chargé : {Reglages.Recharger} = recharger les packs, {Reglages.Lister} = liste des sprites. " +
                        $"Dossier des packs : {Packs.DossierReel} (bouton « Packs de textures » dans Réglages > Graphismes).");
        }
    }

    public enum Filtrage { Auto, Lisse, Net }

    internal static class Reglages
    {
        public static ConfigFile Fichier;
        public static ConfigEntry<string> PacksActifs, ToucheRecharger, ToucheListe, ToucheExport;
        public static ConfigEntry<Filtrage> FiltrageDesImages;
        public static ConfigEntry<bool> RemplacerInterface, ListeAutomatique, JournalDetaille, ExportDesOriginaux, FormeDOrigine;
        public static ConfigEntry<float> IntervalleDeRecherche;
        public static Combinaison Recharger = Combinaison.Aucune, Lister = Combinaison.Aucune, Exporter = Combinaison.Aucune;

        public static void Lier(ConfigFile cfg)
        {
            Fichier = cfg;
            const string P = "1. Packs", T = "2. Touches", F = "3. Fabriquer des packs", A = "4. Avance";
            PacksActifs = cfg.Bind(P, "PacksActifs", "",
                "Packs actifs, séparés par des virgules, dans l'ordre : le premier passe avant les autres (comme le pack du haut " +
                "de la liste dans Minecraft). Un pack = un dossier (ou un fichier .zip) de BepInEx/packs-de-textures. " +
                "Exemple : MonPack, AutrePack. Vide = aucun pack. Après une modification en jeu : F3 + T.");
            FiltrageDesImages = cfg.Bind(P, "Filtrage", Filtrage.Auto,
                "Lissage des images des packs. Auto = net (pixels visibles) pour une image plus petite que le sprite d'origine " +
                "(pack « pixel art »), lisse sinon. Lisse = toujours lisse. Net = toujours net.");
            RemplacerInterface = cfg.Bind(P, "RemplacerInterface", true,
                "Remplace aussi les images de l'interface faites avec Unity UI (composants Image), en plus des sprites.");
            ToucheRecharger = cfg.Bind(T, "Recharger", "F3 + T",
                "Recharge les packs (relit aussi ce fichier de réglages), comme F3 + T dans Minecraft. Forme : « F3 + T », " +
                "« Ctrl + R », « F4 »... (noms des touches de Unity). None = aucune touche.");
            ToucheListe = cfg.Bind(T, "ListeDesSprites", "F3 + L",
                "Écrit la liste des sprites chargés (nom, taille, texture) dans BepInEx/packs-de-textures/liste-des-sprites.txt. " +
                "La liste s'allonge à chaque fois : utile pour savoir comment nommer les images d'un pack. None = aucune touche.");
            ToucheExport = cfg.Bind(T, "ImagesDOrigine", "F3 + O",
                "Copie les images d'origine des objets de la carte en cours (si ExportDesOriginaux est vrai). None = aucune touche.");
            ListeAutomatique = cfg.Bind(F, "ListeAutomatique", false,
                "Complète la liste des sprites tout seul, 5 secondes après chaque changement de scène puis toutes les 30 secondes.");
            ExportDesOriginaux = cfg.Bind(F, "ExportDesOriginaux", false,
                "Autorise la touche ImagesDOrigine (F3 + O) : copie l'image d'origine de chaque objet de la carte en cours (et " +
                "de ses étapes d'animation) dans BepInEx/packs-de-textures/_originaux/<carte>, pour les refaire (à la main ou " +
                "avec une IA d'images). Ces images appartiennent à Innersloth : elles servent à faire ses propres packs, pas à " +
                "être partagées.");
            JournalDetaille = cfg.Bind(F, "JournalDetaille", false,
                "Écrit dans le journal de BepInEx chaque sprite remplacé (nom, image du pack) et la durée des recherches.");
            IntervalleDeRecherche = cfg.Bind(A, "IntervalleDeRecherche", 2f,
                "Secondes entre deux recherches des sprites apparus ou changés (la recherche est répartie sur plusieurs images " +
                "pour ne pas ralentir le jeu). Les objets créés d'après un modèle déjà traité apparaissent tout de suite avec " +
                "les images du pack ; juste après un changement de scène, la recherche est plus fréquente.");
            FormeDOrigine = cfg.Bind(A, "FormeDOrigine", true,
                "Dessine chaque image de pack dans la forme (le polygone) du sprite d'origine. Les objets des cartes sont " +
                "découpés en polygones dans des planches partagées : le rectangle d'un objet contient aussi des morceaux de ses " +
                "voisins, que le jeu ne dessine jamais. Une image refaite d'après ce rectangle les contient aussi ; sans ce " +
                "découpage, ils apparaissent au mauvais endroit, souvent devant le personnage. Seuls les sprites dont le " +
                "rectangle empiète sur un autre sprite de leur texture sont découpés : une icône redessinée (bouton Utiliser, " +
                "Signaler...) garde toute son image. Faux = image entière partout (une lueur qui dépasse de l'objet reste alors " +
                "visible).");
            LireTouches();
        }

        public static void LireTouches()
        {
            Recharger = Combinaison.Lire(ToucheRecharger.Value, "Recharger");
            Lister = Combinaison.Lire(ToucheListe.Value, "ListeDesSprites");
            Exporter = Combinaison.Lire(ToucheExport.Value, "ImagesDOrigine");
        }
    }

    /// <summary>Touche à presser pendant que d'autres sont tenues (« F3 + T » : F3 tenue, T pressée).</summary>
    internal sealed class Combinaison
    {
        public static readonly Combinaison Aucune = new Combinaison(Array.Empty<KeyCode[]>(), KeyCode.None, "aucune touche");

        private readonly KeyCode[][] _tenues;
        private readonly KeyCode _touche;
        private readonly string _texte;

        private Combinaison(KeyCode[][] tenues, KeyCode touche, string texte)
        {
            _tenues = tenues;
            _touche = touche;
            _texte = texte;
        }

        public static Combinaison Lire(string texte, string reglage)
        {
            string t = (texte ?? "").Trim();
            if (t.Length == 0 || t.Equals("None", StringComparison.OrdinalIgnoreCase) || t.Equals("Aucune", StringComparison.OrdinalIgnoreCase))
                return Aucune;
            string[] parts = t.Split('+');
            var tenues = new List<KeyCode[]>();
            KeyCode touche = KeyCode.None;
            for (int i = 0; i < parts.Length; i++)
            {
                KeyCode[] k = Touches(parts[i].Trim());
                if (k == null)
                {
                    PacksPlugin.Journal.LogWarning($"Réglage {reglage} : touche « {parts[i].Trim()} » inconnue dans « {t} » : raccourci désactivé.");
                    return Aucune;
                }
                if (i < parts.Length - 1) tenues.Add(k);
                else touche = k[0];
            }
            return new Combinaison(tenues.ToArray(), touche, t);
        }

        private static KeyCode[] Touches(string nom)
        {
            switch (nom.ToLowerInvariant())
            {
                case "ctrl": case "control": case "contrôle": return new[] { KeyCode.LeftControl, KeyCode.RightControl };
                case "alt": return new[] { KeyCode.LeftAlt, KeyCode.RightAlt, KeyCode.AltGr };
                case "shift": case "maj": return new[] { KeyCode.LeftShift, KeyCode.RightShift };
                case "entrée": case "entree": case "enter": return new[] { KeyCode.Return };
            }
            if (nom.Length == 1 && nom[0] >= '0' && nom[0] <= '9') return new[] { KeyCode.Alpha0 + (nom[0] - '0') };
            if (nom.Length > 0 && !char.IsDigit(nom[0]) && Enum.TryParse(nom, true, out KeyCode k) && Enum.IsDefined(typeof(KeyCode), k) && k != KeyCode.None)
                return new[] { k };
            return null;
        }

        /// <summary>Vrai à l'image où la dernière touche est pressée, si les autres sont tenues.</summary>
        public bool Appuyee()
        {
            if (_touche == KeyCode.None || !Input.GetKeyDown(_touche)) return false;
            foreach (KeyCode[] alternatives in _tenues)
            {
                bool tenue = false;
                foreach (KeyCode k in alternatives)
                    if (Input.GetKey(k)) { tenue = true; break; }
                if (!tenue) return false;
            }
            return true;
        }

        public override string ToString() => _texte;
    }

    /// <summary>Composant Unity injecté : touches, recherche répartie sur les images, et suivi des sprites animés.</summary>
    public class PacksBehaviour : MonoBehaviour
    {
        public PacksBehaviour(IntPtr ptr) : base(ptr) { }

        private static bool _pret;
        private static int _erreurs;

        private void Update()
        {
            try
            {
                if (!_pret)
                {
                    _pret = true;
                    Crochets.Installer();
                }
                Crochets.SurveillerLaScene();
                TamponDuMod.Tick();
                if (Reglages.Recharger.Appuyee()) Rechargement.Recharger();
                else if (Reglages.Lister.Appuyee()) Liste.Ecrire(true);
                else if (Reglages.Exporter.Appuyee()) Export.Ecrire();
                else if (Time.unscaledTime >= _prochaineCommande) Commandes();
                Liste.Automatique();
                EcranDesPacks.Tick();
                Remplaceur.Recherche();
            }
            catch (Exception e) { Erreur(e); }
        }

        private static float _prochaineCommande;

        /// <summary>Les mêmes actions que les touches, demandées par le fichier « BepInEx/packs-commandes.txt » (une par
        /// ligne : originaux, liste, recharger) : un outil peut les lancer sans clavier, le jeu en arrière-plan.</summary>
        private static void Commandes()
        {
            _prochaineCommande = Time.unscaledTime + 1f;
            string f = System.IO.Path.Combine(Paths.BepInExRootPath, "packs-commandes.txt");
            if (!System.IO.File.Exists(f)) return;
            string[] lignes = System.IO.File.ReadAllLines(f);
            System.IO.File.Delete(f);
            foreach (string l in lignes)
            {
                string[] w = l.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 0) continue;
                string resultat = "ok";
                switch (w[0].ToLowerInvariant())
                {
                    case "originaux": Export.Ecrire(w); break; // « originaux carte » / « originaux interface » (seul : les deux)
                    case "tache": resultat = EssaisInterface.Tache(w); break; // ouvre une tâche (Entraînement), pour les photos
                    case "chat": resultat = EssaisInterface.Chat(w); break;   // ouvre ou ferme le chat, ajoute une bulle
                    case "decharger": resultat = Remplaceur.Decharger(w); break; // le jeu décharge les images inutilisées
                    case "etat": resultat = Remplaceur.Etat(); break;            // images des packs affichées, originaux déchargés
                    case "liste": Liste.Ecrire(true); break;
                    case "recharger": Rechargement.Recharger(); break;
                    case "photo": resultat = Essais.Photo(w); break;  // vue 2D en JPG (pour vérifier un pack sans regarder l'écran)
                    case "aller": resultat = Essais.Aller(w); break;  // Entraînement seulement
                    default: resultat = "inconnue"; break;
                }
                PacksPlugin.Journal.LogInfo($"PACKS|{l.Trim()}|{resultat}");
            }
        }

        private void LateUpdate()
        {
            try { Remplaceur.FinDImage(); }
            catch (Exception e) { Erreur(e); }
        }

        internal static void Erreur(Exception e)
        {
            _erreurs++;
            if (_erreurs <= 5) PacksPlugin.Journal.LogError("Erreur : " + e);
            if (_erreurs == 200)
            {
                Remplaceur.Suspendu = true;
                PacksPlugin.Journal.LogError("Trop d'erreurs : remplacement des sprites arrêté jusqu'au prochain rechargement (F3 + T).");
            }
        }

        internal static void RemettreLesErreurs()
        {
            _erreurs = 0;
            Remplaceur.Suspendu = false;
        }
    }

    internal static class Rechargement
    {
        /// <summary>F3 + T : remet les images d'origine, relit les réglages et les packs, puis remplace de nouveau.</summary>
        public static void Recharger()
        {
            var chrono = System.Diagnostics.Stopwatch.StartNew();
            int remis = Remplaceur.ToutRemettre();
            Packs.Liberer();
            try { Reglages.Fichier.Reload(); }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Réglages illisibles, anciens réglages gardés : " + e.Message); }
            Reglages.LireTouches();
            PacksBehaviour.RemettreLesErreurs();
            Packs.Indexer();
            Remplaceur.Relancer();
            PacksPlugin.Journal.LogInfo($"Rechargement : {remis} images d'origine remises, packs relus en {chrono.Elapsed.TotalMilliseconds:0} ms.");
            Notification.Afficher(Packs.Vide ? "Packs de textures rechargés : aucun pack actif" : "Packs de textures rechargés : " + Packs.Resume);
        }
    }

    /// <summary>Événements du jeu : changement de scène, moment juste avant le rendu.</summary>
    internal static class Crochets
    {
        private static bool _parEvenement;
        private static int _scene = int.MinValue;
        private static Action<Scene, LoadSceneMode> _surScene;
        private static Action _avantRendu;

        public static void Installer()
        {
            try
            {
                _surScene = SurScene;
                SceneManager.add_sceneLoaded(_surScene);
                _parEvenement = true;
            }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Événement « scène chargée » indisponible, scène surveillée à chaque image : " + e.Message); }
            try
            {
                // Après les LateUpdate du jeu (qui changent par exemple le dessin des chapeaux), juste avant le rendu.
                _avantRendu = AvantRendu;
                Canvas.add_willRenderCanvases(_avantRendu);
            }
            catch (Exception e) { PacksPlugin.Journal.LogDebug("Canvas.willRenderCanvases indisponible : " + e.Message); }
            NouvelleScene(NomDeLaScene());
        }

        private static void SurScene(Scene scene, LoadSceneMode mode)
        {
            try { NouvelleScene(scene.name); }
            catch (Exception e) { PacksBehaviour.Erreur(e); }
        }

        public static void SurveillerLaScene()
        {
            if (_parEvenement) return;
            int h = SceneManager.GetActiveScene().m_Handle;
            if (h == _scene) return;
            _scene = h;
            NouvelleScene(NomDeLaScene());
        }

        private static void NouvelleScene(string nom)
        {
            Remplaceur.NouvelleScene();
            Liste.NouvelleScene();
            if (Reglages.JournalDetaille.Value) PacksPlugin.Journal.LogInfo("Scène : " + nom);
        }

        public static string NomDeLaScene()
        {
            try { return SceneManager.GetActiveScene().name; }
            catch { return "?"; }
        }

        private static void AvantRendu()
        {
            try { Remplaceur.AvantRendu(); }
            catch (Exception e) { PacksBehaviour.Erreur(e); }
        }
    }

    /// <summary>Fenêtre d'une tâche ouverte : ses sprites sont regardés tout de suite (avant son premier rendu).</summary>
    [HarmonyPatch(typeof(Minigame), nameof(Minigame.Begin))]
    internal static class PatchMinigame
    {
        [HarmonyPostfix]
        private static void Apres(Minigame __instance)
        {
            try
            {
                if (__instance != null) Remplaceur.Bientot(__instance.gameObject);
            }
            catch { /* la recherche régulière s'en chargera */ }
        }
    }

    /// <summary>Petit message à gauche de l'écran (celui des changements de réglages du jeu), quand le jeu l'affiche.</summary>
    internal static class Notification
    {
        public static void Afficher(string texte)
        {
            PacksPlugin.Journal.LogInfo(texte);
            try { AfficherImpl(texte); }
            catch (Exception e) { PacksPlugin.Journal.LogDebug("Message à l'écran impossible : " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfficherImpl(string texte)
        {
            if (!HudManager.InstanceExists) return;
            NotificationPopper pop = HudManager.Instance.Notifier;
            if (pop == null) return;
            LobbyNotificationMessage msg = UnityEngine.Object.Instantiate(pop.notificationMessageOrigin, pop.transform);
            Vector3 p = default;
            p.z = -2f;
            msg.transform.localPosition = p;
            msg.SetUp(texte, pop.settingsChangeSprite, pop.settingsChangeColor, (Action)(() => pop.OnMessageDestroy(msg)));
            pop.ShiftMessages();
            pop.AddMessageToQueue(msg);
        }
    }
}
