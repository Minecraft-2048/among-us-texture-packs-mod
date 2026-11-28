using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AmongUsPacks
{
    /// <summary>Onglet Graphismes des réglages affiché : on y ajoute le bouton « Packs de textures ».</summary>
    [HarmonyPatch(typeof(ResolutionSlider), nameof(ResolutionSlider.OnEnable))]
    internal static class PatchOngletGraphismes
    {
        [HarmonyPostfix]
        private static void Apres(ResolutionSlider __instance)
        {
            try { EcranDesPacks.AjouterBouton(__instance); }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Bouton « Packs de textures » impossible à ajouter : " + e); }
        }
    }

    /// <summary>Menu des réglages ouvert : place de l'onglet Graphismes dans le journal (essais automatiques).</summary>
    [HarmonyPatch(typeof(OptionsMenuBehaviour), nameof(OptionsMenuBehaviour.Open))]
    internal static class PatchOuvertureDesReglages
    {
        [HarmonyPostfix]
        private static void Apres(OptionsMenuBehaviour __instance)
        {
            try { EcranDesPacks.MenuOuvert(__instance); }
            catch (Exception e) { PacksPlugin.Journal.LogDebug("Réglages : " + e.Message); }
        }
    }

    /// <summary>Menu des réglages fermé alors que l'écran des packs est ouvert : on applique, comme Échap dans Minecraft.</summary>
    [HarmonyPatch(typeof(OptionsMenuBehaviour), nameof(OptionsMenuBehaviour.OnDisable))]
    internal static class PatchFermetureDesReglages
    {
        [HarmonyPrefix]
        private static void Avant(OptionsMenuBehaviour __instance)
        {
            try { EcranDesPacks.MenuFerme(__instance); }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Écran des packs : " + e.Message); }
        }
    }

    /// <summary>
    /// Écran « Packs de textures » à la manière de Minecraft, ouvert depuis Réglages > Graphismes : les packs du dossier à
    /// gauche, les packs sélectionnés à droite (le premier de la liste passe avant les autres). Cliquer un pack le fait
    /// passer de l'autre côté ; les flèches changent l'ordre ; « Ouvrir le dossier des packs » ouvre l'Explorateur ;
    /// « Terminé » applique (comme F3 + T). L'écran est fait avec les boutons et la police du menu des réglages.
    /// Les clics ne font que changer l'état : l'écran est refait à l'image suivante (jamais pendant le clic lui-même).
    /// </summary>
    internal static class EcranDesPacks
    {
        private const string NomBouton = "PacksDeTextures_Bouton";
        private const string NomEcran = "PacksDeTextures_Ecran";
        public const string PrefixeSprites = "PacksEcran_";

        private static OptionsMenuBehaviour _menu;
        private static GameObject _ecran, _contenu;
        private static GameObject _modeleBouton;
        private static string _nomFondModele;
        private static TextMeshPro _modeleTexte;
        private static readonly List<GameObject> _caches = new List<GameObject>();
        private static List<string> _disponibles = new List<string>();
        private static readonly List<string> _selection = new List<string>();
        private static readonly Dictionary<string, InfoPack> _infos = new Dictionary<string, InfoPack>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Sprite> _icones = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Object> _aDetruire = new List<Object>();
        private static int _debutG, _debutD;
        private static bool _aRefaire, _aFermer, _modifie;
        private static double _prochaineVerif;
        private static readonly Stopwatch Horloge = Stopwatch.StartNew();
        private static Sprite _carre, _fleche;

        // ------------------------------------------------------------------ bouton dans l'onglet Graphismes

        private static ToggleButtonBehaviour Modele(ResolutionSlider rs)
        {
            if (rs.Screenshake is not null) return rs.Screenshake;
            if (rs.VSync is not null) return rs.VSync;
            return rs.Fullscreen;
        }

        public static void AjouterBouton(ResolutionSlider rs)
        {
            ToggleButtonBehaviour modele = Modele(rs);
            if (modele is null) return;
            Transform parent = modele.transform.parent;
            Transform deja = parent.Find(NomBouton);
            if (deja is not null)
            {
                SignalerBientot("bouton", deja); // déjà ajouté
                return;
            }
            GameObject b = Object.Instantiate(modele.gameObject, parent);
            b.name = NomBouton;
            Nettoyer(b);
            b.transform.localPosition = PlaceSous(rs, modele);
            TextMeshPro t = b.GetComponentInChildren<TextMeshPro>(true);
            if (t is not null) t.text = "Packs de textures";
            Clic(b, () => Ouvrir(rs));
            b.SetActive(true);
            SignalerBientot("bouton", b.transform);
        }

        /// <summary>Sous le plus bas des boutons de l'onglet, au même écart qu'entre eux.</summary>
        private static Vector3 PlaceSous(ResolutionSlider rs, ToggleButtonBehaviour modele)
        {
            var ys = new List<Transform>();
            foreach (ToggleButtonBehaviour t in new[] { rs.Fullscreen, rs.VSync, rs.Screenshake })
                if (t is not null && t.transform.parent.Pointer == modele.transform.parent.Pointer) ys.Add(t.transform);
            Transform bas = ys.OrderBy(t => t.localPosition.y).First();
            float ecart = 0f;
            var tri = ys.Select(t => t.localPosition.y).OrderByDescending(y => y).ToList();
            for (int i = 1; i < tri.Count; i++)
            {
                float d = tri[i - 1] - tri[i];
                if (d > 0.05f && (ecart == 0f || d < ecart)) ecart = d;
            }
            if (ecart == 0f)
            {
                BoxCollider2D c = modele.GetComponent<BoxCollider2D>();
                ecart = c is not null ? c.size.y * modele.transform.localScale.y * 1.3f : 0.6f;
            }
            Vector3 p = bas.localPosition;
            return V3(p.x, p.y - ecart, p.z);
        }

        /// <summary>
        /// Copie d'un bouton du jeu, rendue neutre : plus de texte traduit ni d'action d'origine, et blanche (un bouton
        /// à bascule activé est vert, et son survol le remet à cette couleur).
        /// </summary>
        private static void Nettoyer(GameObject go)
        {
            foreach (ToggleButtonBehaviour t in go.GetComponentsInChildren<ToggleButtonBehaviour>(true)) Object.DestroyImmediate(t);
            foreach (TextTranslatorTMP t in go.GetComponentsInChildren<TextTranslatorTMP>(true)) Object.DestroyImmediate(t);
            foreach (PassiveButton pb in go.GetComponentsInChildren<PassiveButton>(true)) pb.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
            Color blanc = Blanc();
            foreach (ButtonRolloverHandler r in go.GetComponentsInChildren<ButtonRolloverHandler>(true))
            {
                try
                {
                    r.ChangeOutColor(blanc);
                    if (r.Target is not null) r.Target.color = blanc;
                }
                catch (Exception e) { PacksPlugin.Journal.LogDebug("Couleur du bouton : " + e.Message); }
            }
        }

        private static void Clic(GameObject b, Action action)
        {
            PassiveButton pb = b.GetComponent<PassiveButton>();
            if (pb is null) return;
            pb.OnClick.AddListener((Action)(() =>
            {
                try { action(); }
                catch (Exception e) { PacksPlugin.Journal.LogWarning("Écran des packs : " + e); }
            }));
        }

        private static OptionsMenuBehaviour MenuDe(Transform t)
        {
            for (; t is not null; t = t.parent)
            {
                OptionsMenuBehaviour m = t.GetComponent<OptionsMenuBehaviour>();
                if (m is not null) return m;
            }
            return null;
        }

        public static void MenuOuvert(OptionsMenuBehaviour menu)
        {
            if (!Reglages.JournalDetaille.Value) return;
            Il2CppReferenceArray<TabGroup> onglets = menu.Tabs;
            if (onglets is null) return;
            for (int i = 0; i < onglets.Length; i++)
            {
                TabGroup g = onglets[i];
                if (g is null || g.Content is null) continue;
                if (g.Content.GetComponentInChildren<ResolutionSlider>(true) is not null)
                    SignalerBientot("onglet-graphismes", g.Button is not null ? g.Button.transform : g.transform);
            }
            if (menu.BackButton is not null) SignalerBientot("fermer-reglages", menu.BackButton.transform);
        }

        // ------------------------------------------------------------------ ouverture et fermeture de l'écran

        private static void Ouvrir(ResolutionSlider rs)
        {
            if (_ecran is not null) return;
            OptionsMenuBehaviour menu = MenuDe(rs.transform);
            ToggleButtonBehaviour modele = Modele(rs);
            if (menu is null || modele is null) return;
            _menu = menu;
            _modeleBouton = modele.gameObject;
            _nomFondModele = modele.Background is not null ? modele.Background.gameObject.name : null;
            _modeleTexte = rs.Display is not null ? rs.Display : modele.Text;
            if (_modeleTexte is null) return;

            _disponibles = Packs.Disponibles();
            _selection.Clear();
            foreach (string n in Packs.NomsActifs())
            {
                string d = Trouver(n);
                if (d != null && !_selection.Contains(d, StringComparer.OrdinalIgnoreCase)) _selection.Add(d);
            }
            _modifie = false;
            _debutG = _debutD = 0;
            Masquer();
            _ecran = new GameObject(NomEcran) { layer = menu.gameObject.layer };
            _ecran.transform.SetParent(menu.transform, false);
            _ecran.transform.localPosition = V3(0f, 0f, -1f);
            _prochaineVerif = Horloge.Elapsed.TotalSeconds + 1.5;
            Construire();
            PacksPlugin.Journal.LogInfo($"Écran des packs ouvert : {_disponibles.Count} packs dans le dossier, {_selection.Count} sélectionnés.");
        }

        /// <summary>Nom du pack du dossier qui correspond à un nom des réglages (avec ou sans « .zip »).</summary>
        private static string Trouver(string n)
        {
            string d = _disponibles.FirstOrDefault(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
            return d ?? _disponibles.FirstOrDefault(x => x.Equals(n + ".zip", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Masque le contenu du menu (onglets), sauf son fond et son bouton de fermeture.</summary>
        private static void Masquer()
        {
            _caches.Clear();
            Transform racine = _menu.transform;
            var garder = new HashSet<IntPtr>();
            Garder(racine, _menu.Background is not null ? _menu.Background.transform : null, garder);
            Garder(racine, _menu.BackButton is not null ? _menu.BackButton.transform : null, garder);
            for (int i = 0; i < racine.childCount; i++)
            {
                GameObject c = racine.GetChild(i).gameObject;
                if (!c.activeSelf || garder.Contains(c.Pointer) || c.name == NomEcran || Decor(c)) continue;
                c.SetActive(false);
                _caches.Add(c);
            }
        }

        /// <summary>Décor du menu (voile sombre « Tint » sur le jeu...) : ni bouton ni texte dedans, il reste affiché.</summary>
        private static bool Decor(GameObject c) =>
            c.GetComponentsInChildren<PassiveUiElement>(true).Length == 0 && c.GetComponentsInChildren<TextMeshPro>(true).Length == 0;

        private static void Garder(Transform racine, Transform t, HashSet<IntPtr> garder)
        {
            for (; t is not null && t.parent is not null; t = t.parent)
                if (t.parent.Pointer == racine.Pointer)
                {
                    garder.Add(t.gameObject.Pointer);
                    return;
                }
        }

        public static void MenuFerme(OptionsMenuBehaviour menu)
        {
            if (_ecran is null || _menu is null || menu.Pointer != _menu.Pointer) return;
            AppliquerPuisFermer();
        }

        /// <summary>Applique le choix, puis ferme l'écran : les onglets du menu reviennent même si l'application échoue
        /// (sinon le menu des réglages restait vide).</summary>
        private static void AppliquerPuisFermer()
        {
            try { Appliquer(); }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Packs choisis non appliqués : " + e); }
            finally { FermerMaintenant(); }
        }

        private static void FermerMaintenant()
        {
            try { if (_ecran != null) Object.DestroyImmediate(_ecran); } catch { /* déjà détruit */ }
            foreach (GameObject c in _caches)
            {
                try { if (c != null) c.SetActive(true); } catch { /* détruit */ }
            }
            Oublier();
        }

        private static void Oublier()
        {
            _caches.Clear();
            _ecran = null;
            _contenu = null;
            _menu = null;
            _aRefaire = _aFermer = false;
            foreach (Object o in _aDetruire)
            {
                try { if (o != null) Object.Destroy(o); } catch { /* déjà détruit */ }
            }
            _aDetruire.Clear();
            _icones.Clear();
            _infos.Clear();
        }

        private static void Appliquer()
        {
            if (!_modifie) return;
            _modifie = false;
            Reglages.PacksActifs.Value = string.Join(", ", _selection); // enregistré tout de suite dans le fichier de réglages
            PacksPlugin.Journal.LogInfo("Écran des packs : packs choisis = " + (_selection.Count == 0 ? "aucun" : string.Join(", ", _selection)));
            Rechargement.Recharger();
        }

        /// <summary>À chaque image (Update) : fermeture ou mise à jour demandées par un clic, et surveillance du dossier.</summary>
        public static void Tick()
        {
            Signaux();
            if (_ecran is null) return;
            if (_ecran == null)
            {
                // détruit avec le menu (changement de scène)
                Oublier();
                return;
            }
            if (_aFermer)
            {
                _aFermer = false;
                AppliquerPuisFermer();
                return;
            }
            double t = Horloge.Elapsed.TotalSeconds;
            if (t >= _prochaineVerif)
            {
                // Un .zip déposé dans le dossier pendant que l'écran est ouvert apparaît tout seul, comme dans Minecraft.
                _prochaineVerif = t + 1.5;
                List<string> d = Packs.Disponibles();
                if (!d.SequenceEqual(_disponibles, StringComparer.OrdinalIgnoreCase))
                {
                    _disponibles = d;
                    int avant = _selection.Count;
                    _selection.RemoveAll(s => !_disponibles.Contains(s, StringComparer.OrdinalIgnoreCase));
                    if (_selection.Count != avant) _modifie = true;
                    _aRefaire = true;
                }
            }
            if (_aRefaire)
            {
                _aRefaire = false;
                Construire();
            }
        }

        // ------------------------------------------------------------------ actions (par clic)

        private static void Ajouter(string nom)
        {
            if (_selection.Contains(nom, StringComparer.OrdinalIgnoreCase)) return;
            _selection.Insert(0, nom); // en haut de la liste, comme dans Minecraft
            _debutD = 0;
            _modifie = _aRefaire = true;
        }

        private static void Retirer(string nom)
        {
            _selection.RemoveAll(s => s.Equals(nom, StringComparison.OrdinalIgnoreCase));
            _modifie = _aRefaire = true;
        }

        private static void Deplacer(string nom, int sens)
        {
            int i = _selection.FindIndex(s => s.Equals(nom, StringComparison.OrdinalIgnoreCase));
            int j = i + sens;
            if (i < 0 || j < 0 || j >= _selection.Count) return;
            (_selection[i], _selection[j]) = (_selection[j], _selection[i]);
            _modifie = _aRefaire = true;
        }

        private static void OuvrirLeDossier()
        {
            string d = Packs.DossierReel;
            try
            {
                Directory.CreateDirectory(Packs.Dossier);
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = "\"" + d + "\"", UseShellExecute = true });
                PacksPlugin.Journal.LogInfo("Dossier des packs ouvert : " + d);
            }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Dossier des packs impossible à ouvrir (" + d + ") : " + e.Message); }
        }

        // ------------------------------------------------------------------ construction de l'écran

        private static void Construire()
        {
            if (_contenu is not null)
            {
                try { Object.DestroyImmediate(_contenu); } catch { /* déjà détruit */ }
            }
            _contenu = new GameObject("Contenu") { layer = _ecran.layer };
            _contenu.transform.SetParent(_ecran.transform, false);

            // Zone : le fond du menu des réglages (repère local de l'écran).
            float x0 = -4f, x1 = 4f, y0 = -2.6f, y1 = 2.6f;
            if (_menu.Background is not null)
            {
                Bounds b = _menu.Background.bounds;
                Vector3 bas = _ecran.transform.InverseTransformPoint(b.min), haut = _ecran.transform.InverseTransformPoint(b.max);
                x0 = Math.Min(bas.x, haut.x);
                x1 = Math.Max(bas.x, haut.x);
                y0 = Math.Min(bas.y, haut.y);
                y1 = Math.Max(bas.y, haut.y);
            }
            float w = x1 - x0, h = y1 - y0;
            float hb = HauteurModele();                          // hauteur d'un bouton du menu
            float rh = Math.Max(hb * 1.5f, 0.6f);              // hauteur d'une ligne de pack (nom + 2 lignes de description)
            float marge = Math.Max(0.25f, w * 0.035f);
            float cw = w / 2f - marge * 1.5f;                  // largeur d'une colonne
            float xg = x0 + marge + cw / 2f, xd = x1 - marge - cw / 2f;
            Color clair = _modeleTexte.color;
            Color pale = Teinte(clair, 0.7f);

            float yTitre = y1 - Math.Max(hb, 0.4f) * 0.95f;
            Texte(_contenu.transform, "Titre", "Packs de textures", (x0 + x1) / 2f, yTitre, 1.35f, clair, TextAlignmentOptions.Center, w * 0.8f, true);
            float yEntetes = yTitre - Math.Max(hb, 0.4f) * 1.15f;
            Texte(_contenu.transform, "Disponibles", "Disponibles", xg, yEntetes, 1f, pale, TextAlignmentOptions.Center, cw, true);
            Texte(_contenu.transform, "Selectionnes", "Sélectionnés", xd, yEntetes, 1f, pale, TextAlignmentOptions.Center, cw, true);

            float yBoutons = y0 + hb * 0.95f;
            float yAide = yBoutons + hb * 1.35f;
            float yHaut = yEntetes - hb * 0.6f, yBasLignes = yAide + hb * 0.55f;
            float pas = rh * 1.1f;
            int n = Math.Max(1, (int)Math.Floor((yHaut - yBasLignes + (pas - rh)) / pas));

            var gauche = _disponibles.Where(d => !_selection.Contains(d, StringComparer.OrdinalIgnoreCase)).ToList();
            Colonne(gauche, false, ref _debutG, xg, yHaut, yEntetes, n, pas, rh, cw);
            Colonne(_selection, true, ref _debutD, xd, yHaut, yEntetes, n, pas, rh, cw);

            TextMeshPro aide = Texte(_contenu.transform, "Aide",
                                     "Cliquez sur un pack pour le changer de côté ; à droite, celui du haut passe avant les autres. " +
                                     "Les packs (fichiers .zip ou dossiers) se mettent dans le dossier des packs.",
                                     (x0 + x1) / 2f, yAide, 0.55f, pale, TextAlignmentOptions.Center, w - marge * 2f, false, null, hb * 1.2f);
            // deux lignes : si elles ne tiennent pas (police, langue...), le texte rapetisse un peu avant d'être coupé
            aide.fontSizeMax = aide.fontSize;
            aide.fontSizeMin = aide.fontSize * 0.75f;
            aide.enableAutoSizing = true;
            GameObject dossier = Bouton(_contenu.transform, "OuvrirLeDossier", "Ouvrir le dossier des packs", xg, yBoutons, Math.Min(cw, hb * 7f), hb, OuvrirLeDossier);
            GameObject fini = Bouton(_contenu.transform, "Termine", "Terminé", xd, yBoutons, Math.Min(cw, hb * 7f), hb, () => _aFermer = true);
            MemeTaille(dossier, fini);
            Signaler("ouvrir-le-dossier", dossier.transform);
            Signaler("termine", fini.transform);
        }

        /// <summary>Même taille de texte pour des boutons voisins (le jeu réduit un texte trop long pour son bouton, pas les autres).</summary>
        private static void MemeTaille(params GameObject[] boutons)
        {
            var textes = new List<TextMeshPro>();
            float min = float.MaxValue;
            foreach (GameObject b in boutons)
            {
                TextMeshPro t = b.GetComponentInChildren<TextMeshPro>(true);
                if (t is null) continue;
                try
                {
                    t.ForceMeshUpdate(true, true);
                    min = Math.Min(min, t.fontSize);
                    textes.Add(t);
                }
                catch (Exception e) { PacksPlugin.Journal.LogDebug("Taille du texte : " + e.Message); }
            }
            if (textes.Count < 2 || min <= 0f || min == float.MaxValue) return;
            foreach (TextMeshPro t in textes)
            {
                t.enableAutoSizing = false;
                t.fontSize = min;
            }
        }

        private static void Colonne(List<string> liste, bool selection, ref int debut, float xc, float yHaut, float yEntete,
                                    int n, float pas, float rh, float cw)
        {
            debut = Math.Max(0, Math.Min(debut, Math.Max(0, liste.Count - n)));
            int premier = debut;
            if (liste.Count == 0)
            {
                Texte(_contenu.transform, selection ? "VideD" : "VideG",
                      selection ? "Aucun pack sélectionné" : "Aucun autre pack",
                      xc, yHaut - rh * 0.5f, 0.75f, Teinte(_modeleTexte.color, 0.55f), TextAlignmentOptions.Center, cw, false);
            }
            for (int i = 0; i < n && premier + i < liste.Count; i++)
                Ligne(liste[premier + i], selection, premier + i, liste.Count, xc, yHaut - i * pas - rh / 2f, cw, rh);
            if (liste.Count > n)
            {
                // pages : petites flèches à droite de l'en-tête
                float xf = xc + cw / 2f - rh * 0.35f, fl = rh * 0.62f, fh = rh * 0.5f;
                bool d = selection;
                if (premier > 0)
                    Fleche(_contenu.transform, d ? "PageHautD" : "PageHautG", xf - rh * 0.75f, yEntete, fl, fh, true,
                           () => { if (d) _debutD -= n; else _debutG -= n; _aRefaire = true; });
                if (premier + n < liste.Count)
                    Fleche(_contenu.transform, d ? "PageBasD" : "PageBasG", xf, yEntete, fl, fh, false,
                           () => { if (d) _debutD += n; else _debutG += n; _aRefaire = true; });
            }
        }

        private static void Ligne(string nom, bool selection, int rang, int total, float xc, float y, float cw, float rh)
        {
            InfoPack info = Info(nom);
            float lFleches = selection ? rh * 0.75f : 0f;
            float l = cw - lFleches;
            float x = xc - lFleches / 2f;
            Action clic = selection ? () => Retirer(nom) : () => Ajouter(nom);
            GameObject b = Bouton(_contenu.transform, "Pack_" + nom, "", x, y, l, rh, clic);
            Signaler((selection ? "selectionne|" : "disponible|") + nom, b.transform);

            // icône à gauche, puis le nom et 2 lignes de description (repère du contenu)
            float g = x - l / 2f;
            float tailleIcone = rh * 0.74f;
            Icone(nom, info, g + rh * 0.48f, y, tailleIcone, b);
            float xt = g + rh * 0.94f, lt = l - rh * 1.04f;
            Color c = TexteDe(b);
            Texte(_contenu.transform, "Nom_" + nom, info.Affiche, xt, y + rh * 0.24f, 0.85f, c, TextAlignmentOptions.Left, lt, true, b);
            string desc = !string.IsNullOrEmpty(info.Description) ? info.Description : (info.Zip ? "Archive .zip" : "Dossier");
            Texte(_contenu.transform, "Desc_" + nom, desc, xt, y + rh * 0.08f, 0.5f, Teinte(c, 0.72f), TextAlignmentOptions.TopLeft, lt, false, b,
                  rh * 0.48f);

            if (selection)
            {
                float xf = xc + cw / 2f - lFleches / 2f, fl = lFleches * 0.92f, fh = rh * 0.44f;
                if (rang > 0) Fleche(_contenu.transform, "Monter_" + nom, xf, y + rh * 0.25f, fl, fh, true, () => Deplacer(nom, -1));
                if (rang < total - 1) Fleche(_contenu.transform, "Descendre_" + nom, xf, y - rh * 0.25f, fl, fh, false, () => Deplacer(nom, +1));
            }
        }

        private static InfoPack Info(string nom)
        {
            if (!_infos.TryGetValue(nom, out InfoPack i))
            {
                i = Packs.Info(nom);
                _infos[nom] = i;
            }
            return i;
        }

        // ------------------------------------------------------------------ éléments (copiés du menu)

        private static float HauteurModele()
        {
            BoxCollider2D c = _modeleBouton.GetComponent<BoxCollider2D>();
            if (c is null) return 0.5f;
            // hauteur du bouton modèle, ramenée au repère de l'écran
            float monde = c.size.y * c.transform.lossyScale.y;
            return monde / Math.Max(0.0001f, _ecran.transform.lossyScale.y);
        }

        /// <summary>Copie du bouton modèle, à la taille voulue (en unités du repère de l'écran).</summary>
        private static GameObject Bouton(Transform parent, string nom, string texte, float x, float y, float l, float h, Action clic)
        {
            GameObject b = Object.Instantiate(_modeleBouton, parent);
            b.name = nom;
            Nettoyer(b);
            Transform t = b.transform;
            t.localScale = EchelleComme(_modeleBouton.transform, parent);
            t.localPosition = V3(x, y, -0.05f);
            Dimensionner(b, l, h);
            TextMeshPro txt = b.GetComponentInChildren<TextMeshPro>(true);
            if (txt is not null)
            {
                txt.text = texte;
                txt.enableWordWrapping = false;
                txt.overflowMode = TextOverflowModes.Ellipsis;
            }
            Clic(b, clic);
            b.SetActive(true);
            return b;
        }

        /// <summary>Petite flèche (bouton du menu, sans texte, avec un triangle) : vers le haut ou vers le bas.</summary>
        private static void Fleche(Transform parent, string nom, float x, float y, float l, float h, bool haut, Action clic)
        {
            GameObject b = Bouton(parent, nom, "", x, y, l, h, clic);
            Signaler("fleche|" + nom, b.transform);
            SpriteRenderer fond = Fond(b);
            GameObject f = new GameObject("Triangle") { layer = b.layer };
            f.transform.SetParent(parent, false);
            float s = Math.Min(l, h) * 0.62f;
            f.transform.localPosition = V3(x, y, -0.12f);
            f.transform.localScale = V3(s, haut ? s : -s, 1f);
            SpriteRenderer sr = f.AddComponent<SpriteRenderer>();
            sr.sprite = SpriteFleche();
            sr.color = TexteDe(b);
            if (fond is not null)
            {
                sr.sortingLayerID = fond.sortingLayerID;
                sr.sortingOrder = fond.sortingOrder + 2;
            }
        }

        private static Color TexteDe(GameObject b)
        {
            TextMeshPro t = b.GetComponentInChildren<TextMeshPro>(true);
            return t is not null ? t.color : _modeleTexte.color;
        }

        private static SpriteRenderer Fond(GameObject b)
        {
            if (_nomFondModele != null)
            {
                if (b.name == _nomFondModele || b.transform.Find(_nomFondModele) is null)
                {
                    SpriteRenderer r = b.GetComponent<SpriteRenderer>();
                    if (r is not null) return r;
                }
                Transform f = b.transform.Find(_nomFondModele);
                if (f is not null) return f.GetComponent<SpriteRenderer>();
            }
            return b.GetComponentInChildren<SpriteRenderer>(true);
        }

        /// <summary>Taille d'un bouton copié : son fond, sa zone de clic et la largeur de son texte.</summary>
        private static void Dimensionner(GameObject b, float l, float h)
        {
            Vector3 p = b.transform.parent.lossyScale;
            float lw = l * p.x, hw = h * p.y; // taille voulue, en unités du monde
            SpriteRenderer fond = Fond(b);
            if (fond is not null)
            {
                Vector3 fl = fond.transform.lossyScale;
                if (fond.drawMode != SpriteDrawMode.Simple) fond.size = V2(lw / fl.x, hw / fl.y);
                else
                {
                    Vector3 taille = fond.bounds.size;
                    Vector3 e = fond.transform.localScale;
                    if (taille.x > 0.0001f && taille.y > 0.0001f) fond.transform.localScale = V3(e.x * lw / taille.x, e.y * hw / taille.y, e.z);
                }
            }
            BoxCollider2D c = b.GetComponent<BoxCollider2D>();
            if (c is not null)
            {
                Vector3 cl = c.transform.lossyScale;
                c.size = V2(lw / cl.x, hw / cl.y);
                c.offset = default;
            }
            TextMeshPro t = b.GetComponentInChildren<TextMeshPro>(true);
            if (t is not null)
            {
                Vector3 tl = t.transform.lossyScale;
                t.rectTransform.sizeDelta = V2(lw * 0.9f / tl.x, hw / tl.y);
            }
        }

        /// <summary>
        /// Texte copié du menu. Si « sur » est donné, il est dessiné juste au-dessus de ce bouton. Avec une hauteur, le texte
        /// passe à la ligne dans cette hauteur (sinon une seule ligne) ; aligné en haut, (x, y) est le haut de sa boîte.
        /// </summary>
        private static TextMeshPro Texte(Transform parent, string nom, string texte, float x, float y, float taille, Color couleur,
                                         TextAlignmentOptions alignement, float largeur, bool gras, GameObject sur = null, float hauteur = 0f)
        {
            GameObject g = Object.Instantiate(_modeleTexte.gameObject, parent);
            g.name = nom;
            foreach (TextTranslatorTMP tr in g.GetComponentsInChildren<TextTranslatorTMP>(true)) Object.DestroyImmediate(tr);
            for (int i = g.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(g.transform.GetChild(i).gameObject);
            g.transform.localScale = EchelleComme(_modeleTexte.transform, parent);
            TextMeshPro t = g.GetComponent<TextMeshPro>();
            t.text = texte;
            t.enableAutoSizing = false;
            t.fontSize = _modeleTexte.fontSize * taille;
            t.color = couleur;
            t.fontStyle = gras ? FontStyles.Bold : FontStyles.Normal;
            t.alignment = alignement;
            t.enableWordWrapping = hauteur > 0f;
            t.overflowMode = TextOverflowModes.Ellipsis;
            bool gauche = alignement == TextAlignmentOptions.Left || alignement == TextAlignmentOptions.TopLeft;
            bool haut = alignement == TextAlignmentOptions.TopLeft || alignement == TextAlignmentOptions.Top;
            Vector2 pivot = default;
            pivot.x = gauche ? 0f : 0.5f;
            pivot.y = haut ? 1f : 0.5f;
            t.rectTransform.pivot = pivot;
            Vector3 echelle = g.transform.localScale;
            t.rectTransform.sizeDelta = V2(largeur / Math.Max(0.0001f, echelle.x), (hauteur > 0f ? hauteur : 1f) / Math.Max(0.0001f, echelle.y));
            g.transform.localPosition = V3(x, y, -0.2f);
            if (sur is not null)
            {
                SpriteRenderer fond = Fond(sur);
                if (fond is not null) t.sortingOrder = fond.sortingOrder + 3;
            }
            g.SetActive(true);
            return t;
        }

        /// <summary>Icône du pack : son pack.png, sinon un carré de couleur avec la première lettre de son nom.</summary>
        private static void Icone(string nom, InfoPack info, float x, float y, float taille, GameObject sur)
        {
            SpriteRenderer fond = Fond(sur);
            GameObject g = new GameObject("Icone_" + nom) { layer = _contenu.layer };
            g.transform.SetParent(_contenu.transform, false);
            g.transform.localPosition = V3(x, y, -0.15f);
            g.transform.localScale = V3(taille, taille, 1f);
            SpriteRenderer sr = g.AddComponent<SpriteRenderer>();
            if (fond is not null)
            {
                sr.sortingLayerID = fond.sortingLayerID;
                sr.sortingOrder = fond.sortingOrder + 2;
            }
            Sprite s = IconeDe(nom, info);
            if (s is not null)
            {
                sr.sprite = s;
                return;
            }
            sr.sprite = Carre();
            sr.color = CouleurDe(nom);
            string lettre = info.Affiche.Length > 0 ? info.Affiche.Substring(0, 1).ToUpperInvariant() : "?";
            Texte(_contenu.transform, "Lettre_" + nom, lettre, x, y, 1.2f, Blanc(), TextAlignmentOptions.Center, taille, true, sur);
        }

        private static Sprite IconeDe(string nom, InfoPack info)
        {
            if (_icones.TryGetValue(nom, out Sprite deja)) return deja;
            Sprite s = null;
            if (info.Icone != null)
            {
                try
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = PrefixeSprites + "icone_" + nom };
                    if (ImageConversion.LoadImage(tex, info.Icone, true) && tex.width > 0)
                    {
                        tex.filterMode = tex.width <= 64 ? FilterMode.Point : FilterMode.Bilinear;
                        tex.wrapMode = TextureWrapMode.Clamp;
                        float cote = Math.Max(tex.width, tex.height);
                        s = Sprite.Create(tex, Rectangle(tex.width, tex.height), V2(0.5f, 0.5f), cote, 0u, SpriteMeshType.FullRect,
                                          default, false);
                        s.name = PrefixeSprites + "icone_" + nom;
                        _aDetruire.Add(s);
                    }
                    _aDetruire.Add(tex);
                }
                catch (Exception e) { PacksPlugin.Journal.LogWarning($"Icône du pack « {nom} » illisible : {e.Message}"); }
            }
            _icones[nom] = s;
            return s;
        }

        // ------------------------------------------------------------------ petits sprites dessinés par le mod

        private static Sprite Carre() => _carre ??= Dessiner("carre", 64, (x, y) =>
        {
            // carré aux coins arrondis
            float r = 10f, cx = Math.Max(Math.Abs(x + 0.5f - 32f) - (32f - r), 0f), cy = Math.Max(Math.Abs(y + 0.5f - 32f) - (32f - r), 0f);
            return Math.Clamp(r + 0.5f - MathF.Sqrt(cx * cx + cy * cy), 0f, 1f);
        });

        private static Sprite SpriteFleche() => _fleche ??= Dessiner("fleche", 64, (x, y) =>
        {
            // triangle pointe en haut (y compté du bas)
            float fx = x + 0.5f, fy = y + 0.5f;
            if (fy < 10f || fy > 54f) return 0f;
            float demi = (54f - fy) / 44f * 26f;
            return Math.Clamp(demi + 0.5f - Math.Abs(fx - 32f), 0f, 1f);
        });

        private static Sprite Dessiner(string nom, int taille, Func<int, int, float> alpha)
        {
            var tex = new Texture2D(taille, taille, TextureFormat.RGBA32, false) { name = PrefixeSprites + nom };
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            var px = new Color32[taille * taille];
            for (int y = 0; y < taille; y++)
                for (int x = 0; x < taille; x++)
                {
                    Color32 c = default;
                    c.r = c.g = c.b = 255;
                    c.a = (byte)Math.Round(255f * alpha(x, y));
                    px[y * taille + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            Sprite s = Sprite.Create(tex, Rectangle(taille, taille), V2(0.5f, 0.5f), taille, 0u, SpriteMeshType.FullRect, default, false);
            s.name = PrefixeSprites + nom;
            s.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return s;
        }

        // ------------------------------------------------------------------ petits outils

        /// <summary>Échelle locale (sous « parent ») qui donne à l'écran la même échelle que « modele ».</summary>
        private static Vector3 EchelleComme(Transform modele, Transform parent)
        {
            Vector3 m = modele.lossyScale, p = parent.lossyScale;
            return V3(m.x / Math.Max(0.0001f, p.x), m.y / Math.Max(0.0001f, p.y), 1f);
        }

        /// <summary>Couleur de l'icône d'un pack sans pack.png : des noms proches (« Essai-A », « Essai-B ») ont des couleurs éloignées.</summary>
        private static Color CouleurDe(string nom)
        {
            uint h = 2166136261u;
            foreach (char ch in nom.ToLowerInvariant()) h = (h ^ ch) * 16777619u;
            h ^= h >> 16;
            h *= 0x7feb352du;
            h ^= h >> 15;
            h *= 0x846ca68bu;
            h ^= h >> 16;
            return Color.HSVToRGB(h % 360u / 360f, 0.55f, 0.85f);
        }

        private static Color Teinte(Color c, float f)
        {
            Color r = c;
            r.a = c.a * f;
            return r;
        }

        private static Color Blanc()
        {
            Color c = default;
            c.r = c.g = c.b = c.a = 1f;
            return c;
        }

        private static Rect Rectangle(float w, float h)
        {
            Rect r = default;
            r.m_Width = w;
            r.m_Height = h;
            return r;
        }

        private static Vector2 V2(float x, float y)
        {
            Vector2 v = default;
            v.x = x;
            v.y = y;
            return v;
        }

        private static Vector3 V3(float x, float y, float z)
        {
            Vector3 v = default;
            v.x = x;
            v.y = y;
            v.z = z;
            return v;
        }

        private sealed class SignalEnAttente
        {
            public string Quoi;
            public Transform T;
            public double Quand, Fin;
            public float Echelle = -1f;
        }

        private static readonly List<SignalEnAttente> _signaux = new List<SignalEnAttente>();

        /// <summary>
        /// Comme Signaler, mais une fois le menu ouvert pour de bon : à son ouverture, le menu des réglages grandit depuis
        /// une taille nulle (tout serait au centre de l'écran). On attend que sa taille ne change plus.
        /// </summary>
        private static void SignalerBientot(string quoi, Transform t)
        {
            if (!Reglages.JournalDetaille.Value || t is null) return;
            double maintenant = Horloge.Elapsed.TotalSeconds;
            _signaux.Add(new SignalEnAttente { Quoi = quoi, T = t, Quand = maintenant + 0.2, Fin = maintenant + 5 });
        }

        private static void Signaux()
        {
            if (_signaux.Count == 0) return;
            double maintenant = Horloge.Elapsed.TotalSeconds;
            for (int i = _signaux.Count - 1; i >= 0; i--)
            {
                SignalEnAttente s = _signaux[i];
                if (maintenant < s.Quand) continue;
                try
                {
                    if (s.T != null && maintenant < s.Fin)
                    {
                        float e = s.T.lossyScale.x;
                        if (e < 0.0001f || Math.Abs(e - s.Echelle) > 0.0005f)
                        {
                            // le menu grandit encore (ou n'est pas encore affiché)
                            s.Echelle = e;
                            s.Quand = maintenant + 0.1;
                            continue;
                        }
                        if (s.T.gameObject.activeInHierarchy) Signaler(s.Quoi, s.T);
                    }
                }
                catch (Exception e) { PacksPlugin.Journal.LogDebug("Place à l'écran : " + e.Message); }
                _signaux.RemoveAt(i);
            }
        }

        /// <summary>Essais automatiques (JournalDetaille) : place d'un élément à l'écran, en fractions de la fenêtre.</summary>
        private static void Signaler(string quoi, Transform t)
        {
            if (!Reglages.JournalDetaille.Value) return;
            try
            {
                Camera cam = null;
                foreach (Camera c in Camera.allCameras)
                    if (c.targetTexture is null && (c.cullingMask & (1 << t.gameObject.layer)) != 0 && (cam is null || c.depth > cam.depth)) cam = c;
                if (cam is null) return;
                Vector3 s = cam.WorldToScreenPoint(t.position);
                float fx = s.x / Math.Max(1, Screen.width), fy = 1f - s.y / Math.Max(1, Screen.height);
                PacksPlugin.Journal.LogInfo(FormattableString.Invariant($"ECRAN|{quoi}|{fx:0.0000}|{fy:0.0000}"));
            }
            catch (Exception e) { PacksPlugin.Journal.LogDebug("Place à l'écran : " + e.Message); }
        }
    }
}
