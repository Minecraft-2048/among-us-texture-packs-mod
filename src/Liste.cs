using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
    /// Outil pour faire des packs : écrit la liste des sprites chargés (nom, taille en pixels, texture d'origine...) dans
    /// BepInEx/packs-de-textures/liste-des-sprites.txt. Seulement des noms et des tailles : aucune image du jeu n'est
    /// copiée. La liste est complétée à chaque fois (les lignes des fois précédentes sont gardées).
    /// </summary>
    internal static class Liste
    {
        public static string Fichier => Path.Combine(Packs.Dossier, "liste-des-sprites.txt");

        private const string Colonnes = "sprite\ttaille (px)\ttexture d'origine\ttaille de la texture\tplace dans la texture (x, y)\t" +
                                        "pixels par unité\taffiché\tpack actif qui le remplace\tvu dans";

        private sealed class Ligne
        {
            public string Nom, Taille, Texture, TailleTexture, Place, Ppu;
            public bool Affiche;
            public readonly SortedSet<string> Vu = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            public string Cle => Nom + "\t" + Texture + "\t" + Taille;
        }

        private static Dictionary<string, Ligne> _lignes;
        private static readonly Dictionary<int, Ligne> _parId = new Dictionary<int, Ligne>(); // sprites déjà décrits pendant cette partie
        private static readonly Stopwatch Horloge = Stopwatch.StartNew();
        private static double _prochaineAuto = 5;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static void NouvelleScene()
        {
            if (Reglages.ListeAutomatique.Value) _prochaineAuto = Horloge.Elapsed.TotalSeconds + 5;
        }

        public static void Automatique()
        {
            if (!Reglages.ListeAutomatique.Value) return;
            double t = Horloge.Elapsed.TotalSeconds;
            if (t < _prochaineAuto) return;
            _prochaineAuto = t + 30;
            Ecrire(false);
        }

        public static void Ecrire(bool parLaTouche)
        {
            var chrono = Stopwatch.StartNew();
            try
            {
                Charger();
                string lieu = Lieu();
                HashSet<int> affiches = Affiches();
                int total = 0, nouveaux = 0, sansNom = 0;
                Il2CppReferenceArray<Object> tous = Resources.FindObjectsOfTypeAll(Il2CppType.Of<Sprite>());
                var sprites = tous is null ? null : new Il2CppReferenceArray<Sprite>(tous.Pointer);
                int n = sprites is null ? 0 : sprites.Length;
                for (int i = 0; i < n; i++)
                {
                    Sprite s = sprites[i];
                    if (s is null) continue;
                    int id;
                    try { id = s.GetInstanceID(); }
                    catch { continue; }
                    if (Remplaceur.EstANous(id)) continue; // sprites faits avec les packs
                    if (!_parId.TryGetValue(id, out Ligne l))
                    {
                        l = Decrire(s);
                        if (l != null)
                        {
                            if (_lignes.TryGetValue(l.Cle, out Ligne deja)) l = deja;
                            else
                            {
                                _lignes[l.Cle] = l;
                                nouveaux++;
                            }
                        }
                        _parId[id] = l;
                    }
                    if (l == null)
                    {
                        sansNom++;
                        continue;
                    }
                    total++;
                    l.Vu.Add(lieu);
                    if (affiches.Contains(id)) l.Affiche = true;
                }
                Enregistrer();
                string msg = $"Liste des sprites : {total} sprites chargés ici ({nouveaux} nouveaux), {_lignes.Count} en tout dans la liste";
                PacksPlugin.Journal.LogInfo(msg + $" ({Path.Combine(Packs.DossierReel, Path.GetFileName(Fichier))}, {chrono.Elapsed.TotalMilliseconds:0} ms" +
                                            (sansNom > 0 ? $", {sansNom} sprites sans nom ignorés" : "") + ").");
                if (parLaTouche) Notification.Afficher(msg);
            }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Liste des sprites impossible : " + e); }
        }

        /// <summary>Sprites affichés en ce moment par un objet actif d'une scène (sous leur identifiant d'origine).</summary>
        private static HashSet<int> Affiches()
        {
            var vus = new HashSet<int>();
            try
            {
                foreach (SpriteRenderer r in Object.FindObjectsByType<SpriteRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    try
                    {
                        Sprite s = r.sprite;
                        if (s is not null) vus.Add(Remplaceur.OrigineDe(s));
                    }
                    catch { /* détruit */ }
                }
                foreach (Image im in Object.FindObjectsByType<Image>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    try
                    {
                        Sprite s = im.sprite;
                        if (s is not null) vus.Add(Remplaceur.OrigineDe(s));
                    }
                    catch { /* détruit */ }
                }
            }
            catch (Exception e) { PacksPlugin.Journal.LogDebug("Objets affichés illisibles : " + e.Message); }
            return vus;
        }

        private static Ligne Decrire(Sprite s)
        {
            string nom = Propre(s.name);
            if (string.IsNullOrEmpty(nom) || nom.StartsWith(EcranDesPacks.PrefixeSprites, StringComparison.Ordinal)) return null;
            Rect r = s.rect;
            var l = new Ligne
            {
                Nom = nom,
                Taille = Ent(r.m_Width) + " x " + Ent(r.m_Height),
                Ppu = s.pixelsPerUnit.ToString("0.##", Inv),
                Texture = "-",
                TailleTexture = "-",
                Place = "-",
            };
            Texture2D t = null;
            try { t = s.texture; } catch { /* sans texture */ }
            if (t is not null)
            {
                l.Texture = Propre(t.name);
                if (string.IsNullOrEmpty(l.Texture)) l.Texture = "(sans nom)";
                l.TailleTexture = t.width + " x " + t.height;
                try
                {
                    bool atlas = s.packed;
                    Rect z = atlas ? s.textureRect : r;
                    l.Place = Ent(z.m_XMin) + ", " + Ent(z.m_YMin) + (atlas ? " (atlas)" : "");
                }
                catch { l.Place = "? (atlas)"; }
            }
            return l;
        }

        private static string Ent(float v) => MathF.Round(v).ToString("0", Inv);

        private static string Propre(string s) => s?.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

        /// <summary>Scène, et carte si une partie est en cours (« Tutorial / Skeld »).</summary>
        private static string Lieu()
        {
            string scene = Crochets.NomDeLaScene();
            string carte = null;
            try { carte = Carte(); } catch { /* pas de carte */ }
            return string.IsNullOrEmpty(carte) ? scene : scene + " / " + carte;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Carte()
        {
            ShipStatus ship = ShipStatus.Instance;
            if (ship == null) return null;
            string n = ship.name ?? "";
            return n.Replace("(Clone)", "").Replace("Ship", "").Trim();
        }

        /// <summary>Lit la liste déjà écrite (une fois par partie), pour la compléter.</summary>
        private static void Charger()
        {
            if (_lignes != null) return;
            _lignes = new Dictionary<string, Ligne>(StringComparer.Ordinal);
            if (!File.Exists(Fichier)) return;
            foreach (string brute in File.ReadAllLines(Fichier, Encoding.UTF8))
            {
                if (brute.Length == 0 || brute[0] == '#') continue;
                string[] c = brute.Split('\t');
                if (c.Length < 9) continue;
                var l = new Ligne
                {
                    Nom = c[0], Taille = c[1], Texture = c[2], TailleTexture = c[3], Place = c[4], Ppu = c[5],
                    Affiche = c[6].Trim().Equals("oui", StringComparison.OrdinalIgnoreCase),
                };
                foreach (string v in c[8].Split(','))
                    if (v.Trim().Length > 0) l.Vu.Add(v.Trim());
                if (!_lignes.ContainsKey(l.Cle)) _lignes[l.Cle] = l;
            }
        }

        private static void Enregistrer()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Sprites d'Among Us vus en jeu, pour faire des packs de textures (mod « Packs de textures »).");
            sb.AppendLine("# Noms et tailles seulement : aucune image du jeu n'est copiée.");
            sb.AppendLine("# Une image « <sprite>.png » dans un pack remplace ce sprite ; « <texture>.png » remplace tous les sprites de la texture.");
            sb.AppendLine("# La liste se complète à chaque fois (F3 + L) : passez par les menus, le salon, chaque carte, les tâches, les réunions...");
            sb.AppendLine("# « affiché » = vu sur un objet visible au moment d'une liste ; les autres sont chargés (animations, objets pas encore créés).");
            sb.AppendLine("# Colonnes séparées par des tabulations (le fichier s'ouvre dans un tableur) :");
            sb.AppendLine("# " + Colonnes);
            foreach (Ligne l in _lignes.Values
                         .OrderBy(x => x.Nom, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(x => x.Texture, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(x => x.Taille, StringComparer.Ordinal))
            {
                Source src = Packs.Chercher(l.Nom, l.Texture == "-" ? null : l.Texture);
                string pack = src.Image == null ? "-" : src.Image.Pack + (src.ParTexture ? " (texture entière)" : "");
                sb.Append(l.Nom).Append('\t').Append(l.Taille).Append('\t').Append(l.Texture).Append('\t').Append(l.TailleTexture).Append('\t')
                  .Append(l.Place).Append('\t').Append(l.Ppu).Append('\t').Append(l.Affiche ? "oui" : "non").Append('\t')
                  .Append(pack).Append('\t').Append(string.Join(", ", l.Vu)).AppendLine();
            }
            Directory.CreateDirectory(Packs.Dossier);
            string tmp = Fichier + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));
            File.Move(tmp, Fichier, true);
        }
    }
}
