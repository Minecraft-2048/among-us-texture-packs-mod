using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AmongUsPacks
{
    /// <summary>Une image d'un pack : fichier PNG d'un dossier, ou entrée d'une archive .zip. Chargée au premier besoin.</summary>
    internal sealed class ImagePack
    {
        public string Pack;     // nom du pack
        public int Rang;        // place du pack dans la liste des packs actifs (0 = le premier, qui passe avant les autres)
        public string Chemin;   // fichier PNG, ou archive .zip
        public string Entree;   // entrée de l'archive (null pour un fichier)
        public string Relatif; // chemin dans le pack (pour le journal)
        public int Largeur, Hauteur;
        public bool FiltreChoisi, ProportionsSignalees;

        private Texture2D _tex;
        private bool _essaye;
        private string _cle;

        // Textures déjà lues, gardées toute la partie (jamais détruites) : un sprite fait avec l'une d'elles peut rester
        // gardé par le jeu après un rechargement (taille du chat, masques...). Le même fichier relu redonne la même.
        private static readonly Dictionary<string, Texture2D> _lues = new Dictionary<string, Texture2D>();

        public string Nom => Pack + "/" + Relatif;

        /// <summary>Le fichier et sa version (date et taille) : une image modifiée dans le pack est relue.</summary>
        public string Cle
        {
            get
            {
                if (_cle != null) return _cle;
                try
                {
                    var f = new FileInfo(Chemin);
                    _cle = Chemin + "|" + Entree + "|" + f.LastWriteTimeUtc.Ticks + "|" + f.Length;
                }
                catch { _cle = Chemin + "|" + Entree; }
                return _cle;
            }
        }

        public Texture2D Charger()
        {
            if (_essaye) return _tex;
            _essaye = true;
            if (_lues.TryGetValue(Cle, out Texture2D gardee))
            {
                bool vivante;
                try { vivante = gardee != null; }
                catch { vivante = false; }
                if (vivante)
                {
                    Largeur = gardee.width;
                    Hauteur = gardee.height;
                    _tex = gardee;
                    return gardee;
                }
                _lues.Remove(Cle);
            }
            byte[] octets;
            try { octets = Lire(); }
            catch (Exception e)
            {
                PacksPlugin.Journal.LogWarning($"Image illisible : {Nom} ({e.Message}).");
                return null;
            }
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            bool ok;
            try { ok = ImageConversion.LoadImage(t, octets, true); }
            catch (Exception e)
            {
                ok = false;
                PacksPlugin.Journal.LogWarning($"Image illisible : {Nom} ({e.Message}).");
            }
            if (!ok)
            {
                PacksPlugin.Journal.LogWarning($"{Nom} n'est pas une image PNG valide : ignorée.");
                Object.Destroy(t);
                return null;
            }
            t.name = "Pack " + Nom;
            t.wrapMode = TextureWrapMode.Clamp;
            // Gardée tant que le pack est actif, même quand aucun objet ne l'affiche (sinon le jeu la libère entre deux scènes).
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            Largeur = t.width;
            Hauteur = t.height;
            _tex = t;
            _lues[Cle] = t;
            return t;
        }

        private byte[] Lire()
        {
            if (Entree == null) return File.ReadAllBytes(Chemin);
            using ZipArchive z = ZipFile.OpenRead(Chemin);
            ZipArchiveEntry e = z.GetEntry(Entree) ?? throw new FileNotFoundException("entrée absente de l'archive", Entree);
            using Stream st = e.Open();
            using var ms = new MemoryStream();
            st.CopyTo(ms);
            return ms.ToArray();
        }

        /// <summary>Oublie l'image (rechargement). Sa texture reste gardée (voir _lues) : jamais détruite pendant la partie.</summary>
        public void Liberer()
        {
            _tex = null;
            _essaye = false;
            FiltreChoisi = false;
            _px = null;
            _pxEssaye = false;
        }

        private Color32[] _px;
        private int _pw, _ph;
        private bool _pxEssaye;

        /// <summary>Pixels de l'image pour un motif (lus une fois, gardés jusqu'au rechargement des packs).</summary>
        public Color32[] Pixels(out int w, out int h)
        {
            if (!_pxEssaye)
            {
                _pxEssaye = true;
                _px = LirePixels(out _pw, out _ph);
            }
            w = _pw;
            h = _ph;
            return _px;
        }

        /// <summary>Pixels de l'image, rangée par rangée de bas en haut (pour un motif). Null si elle est illisible.</summary>
        public Color32[] LirePixels(out int w, out int h)
        {
            w = h = 0;
            byte[] octets;
            try { octets = Lire(); }
            catch (Exception e)
            {
                PacksPlugin.Journal.LogWarning($"Motif illisible : {Nom} ({e.Message}).");
                return null;
            }
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(t, octets, false))
                {
                    PacksPlugin.Journal.LogWarning($"{Nom} n'est pas une image PNG valide : motif ignoré.");
                    return null;
                }
                w = t.width;
                h = t.height;
                Il2CppStructArray<Color32> a = t.GetPixels32();
                var px = new Color32[a.Length];
                for (int i = 0; i < px.Length; i++) px[i] = a[i];
                return px;
            }
            catch (Exception e)
            {
                PacksPlugin.Journal.LogWarning($"Motif illisible : {Nom} ({e.Message}).");
                return null;
            }
            finally
            {
                Object.Destroy(t);
            }
        }
    }

    /// <summary>Façon de poser un motif sur la forme d'un sprite.</summary>
    internal enum ModeMotif
    {
        Teinter,     // couleurs du motif, ombres et traits de l'original (par défaut)
        Remplacer,   // le motif seul, dans le contour de l'original
        Multiplier,  // original x motif (corps des joueurs : le jeu peut toujours les colorier)
    }

    /// <summary>
    /// Une règle de motifs.txt : une image répétée sur la forme des sprites visés. Le contour et la transparence de
    /// l'original sont gardés ; les pixels du motif sont lus au premier besoin.
    /// </summary>
    internal sealed class Motif
    {
        public string Pack, Texte;
        public int Rang;
        public Regex Sprites;    // noms de sprites visés (« room_* »)...
        public Regex Textures;   // ...ou noms de textures (« texture:PlayerAnimations »)
        public ImagePack Image;
        public ModeMotif Mode = ModeMotif.Teinter;
        public float Force = 1f;      // 0..1 : part du motif dans le mélange avec l'original
        public float Echelle = 1f;    // taille d'un pixel du motif, en pixels du sprite
        public bool Net;

        public bool Vise(string sprite, string texture) =>
            Sprites != null ? !string.IsNullOrEmpty(sprite) && Sprites.IsMatch(sprite)
                            : !string.IsNullOrEmpty(texture) && Textures != null && Textures.IsMatch(texture);

        public Color32[] Pixels(out int w, out int h) => Image.Pixels(out w, out h);

        public void Liberer() => Image.Liberer();
    }

    /// <summary>Image de pack trouvée pour un sprite : l'image du sprite lui-même, ou celle de sa texture entière.</summary>
    internal struct Source
    {
        public ImagePack Image;
        public bool ParTexture;
    }

    /// <summary>Ce que l'écran des packs montre d'un pack : nom, description (pack.txt), icône (pack.png).</summary>
    internal sealed class InfoPack
    {
        public string Nom;          // nom dans le dossier des packs (dossier, ou fichier .zip)
        public string Affiche;      // nom affiché (sans « .zip »)
        public string Description;
        public byte[] Icone;        // contenu de pack.png, ou null
        public bool Zip;
    }

    /// <summary>Les packs actifs : dossiers (ou .zip) de BepInEx/packs-de-textures, et leurs images indexées par nom.</summary>
    internal static class Packs
    {
        public static string Dossier => Path.Combine(Paths.BepInExRootPath, "packs-de-textures");

        /// <summary>
        /// Le dossier des packs tel que l'Explorateur de Windows peut l'ouvrir. Sur la version Xbox / Microsoft Store, le
        /// jeu se voit dans C:\Program Files\WindowsApps\... (dossier protégé), qui est une jonction vers C:\XboxGames\... .
        /// </summary>
        public static string DossierReel
        {
            get
            {
                string d = Dossier;
                try
                {
                    for (DirectoryInfo cur = new DirectoryInfo(d); cur != null; cur = cur.Parent)
                    {
                        if (!cur.Exists || string.IsNullOrEmpty(cur.LinkTarget)) continue;
                        string cible = cur.LinkTarget;
                        if (!Path.IsPathRooted(cible)) cible = Path.Combine(cur.Parent?.FullName ?? "", cible);
                        string reste = Path.GetRelativePath(cur.FullName, d);
                        return Path.GetFullPath(Path.Combine(cible, reste));
                    }
                }
                catch { /* chemin d'origine */ }
                return d;
            }
        }

        /// <summary>« pack.png » à la racine du pack (ou dans son unique dossier de premier niveau) : l'icône du pack.</summary>
        private static bool EstIcone(string relatif)
        {
            string r = relatif.Replace('\\', '/').Trim('/');
            if (!r.EndsWith("pack.png", StringComparison.OrdinalIgnoreCase)) return false;
            string[] parts = r.Split('/');
            return parts.Length <= 2 && parts[parts.Length - 1].Equals("pack.png", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Nom, description et icône d'un pack du dossier (pour l'écran des packs).</summary>
        public static InfoPack Info(string nom)
        {
            var info = new InfoPack { Nom = nom, Affiche = SansZip(nom) };
            string chemin = Path.Combine(Dossier, nom);
            try
            {
                if (Directory.Exists(chemin))
                {
                    string txt = Path.Combine(chemin, "pack.txt"), png = Path.Combine(chemin, "pack.png");
                    if (File.Exists(txt)) info.Description = PremiereLigne(File.ReadAllText(txt));
                    if (File.Exists(png)) info.Icone = File.ReadAllBytes(png);
                }
                else if (File.Exists(chemin) && nom.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    info.Zip = true;
                    using ZipArchive z = ZipFile.OpenRead(chemin);
                    foreach (ZipArchiveEntry e in z.Entries.OrderBy(e => e.FullName.Count(c => c == '/')))
                    {
                        if (info.Icone == null && EstIcone(e.FullName) && e.Length < 4_000_000)
                        {
                            using Stream st = e.Open();
                            using var ms = new MemoryStream();
                            st.CopyTo(ms);
                            info.Icone = ms.ToArray();
                        }
                        else if (info.Description == null && e.Name.Equals("pack.txt", StringComparison.OrdinalIgnoreCase)
                                 && e.FullName.Count(c => c == '/') <= 1)
                        {
                            using var r = new StreamReader(e.Open(), Encoding.UTF8);
                            info.Description = PremiereLigne(r.ReadToEnd());
                        }
                    }
                }
            }
            catch (Exception e) { info.Description = "Pack illisible : " + e.Message; }
            return info;
        }

        // nom de l'image (sans « .png ») -> image du premier pack actif qui en a une
        private static readonly Dictionary<string, ImagePack> _parNom = new Dictionary<string, ImagePack>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> _actifs = new List<string>();
        // règles des fichiers motifs.txt des packs actifs, dans l'ordre (rang du pack, puis ligne)
        private static readonly List<Motif> _motifs = new List<Motif>();

        public static bool Vide => _parNom.Count == 0 && _motifs.Count == 0;
        public static string Resume { get; private set; } = "aucun pack actif";

        public static void Indexer()
        {
            Liberer();
            _parNom.Clear();
            _actifs.Clear();
            _motifs.Clear();
            try { Directory.CreateDirectory(Dossier); }
            catch (Exception e) { PacksPlugin.Journal.LogWarning($"Dossier des packs impossible à créer ({Dossier}) : {e.Message}"); }

            string[] voulus = NomsActifs().ToArray();
            var resume = new List<string>();
            for (int rang = 0; rang < voulus.Length; rang++)
            {
                string nom = voulus[rang];
                string dossier = Path.Combine(Dossier, nom);
                string zip = Path.Combine(Dossier, nom.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? nom : nom + ".zip");
                var stats = new Stats();
                string description;
                try
                {
                    if (Directory.Exists(dossier)) description = LireDossier(nom, rang, dossier, stats);
                    else if (File.Exists(zip)) description = LireZip(nom, rang, zip, stats);
                    else
                    {
                        PacksPlugin.Journal.LogWarning($"Pack introuvable : « {nom} » (ni dossier ni fichier .zip de ce nom dans {DossierReel}).");
                        continue;
                    }
                }
                catch (Exception e)
                {
                    PacksPlugin.Journal.LogWarning($"Pack « {nom} » illisible : {e.Message}");
                    continue;
                }
                _actifs.Add(nom);
                resume.Add($"{nom} ({stats.Images} image{(stats.Images > 1 ? "s" : "")}" +
                           (stats.Motifs > 0 ? $", {stats.Motifs} motif{(stats.Motifs > 1 ? "s" : "")}" : "") + ")");
                PacksPlugin.Journal.LogInfo($"Pack « {nom} » : {stats.Images} images" +
                                            (stats.Cachees > 0 ? $", dont {stats.Cachees} déjà fournies par un pack placé avant lui" : "") +
                                            (stats.Motifs > 0 ? $", {stats.Motifs} règles de motifs" : "") +
                                            (string.IsNullOrEmpty(description) ? "" : " — " + description) + ".");
                if (stats.Doublons.Count > 0)
                    PacksPlugin.Journal.LogWarning($"Pack « {nom} » : plusieurs images portent le même nom, seule la première est utilisée : " +
                                                   string.Join(", ", stats.Doublons.Take(10)) + (stats.Doublons.Count > 10 ? "..." : ""));
            }
            Resume = resume.Count == 0 ? "aucun pack actif" : string.Join(", ", resume);

            var autres = Disponibles().Where(d => !_actifs.Any(a => SansZip(a).Equals(SansZip(d), StringComparison.OrdinalIgnoreCase))).ToList();
            PacksPlugin.Journal.LogInfo("Packs actifs : " + Resume + ". " +
                                        (autres.Count == 0 ? "Aucun autre pack dans le dossier." : "Autres packs disponibles : " + string.Join(", ", autres) + "."));
        }

        /// <summary>Noms des packs choisis dans les réglages (PacksActifs), dans l'ordre.</summary>
        public static List<string> NomsActifs() =>
            (Reglages.PacksActifs.Value ?? "")
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim().Trim('"'))
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        private sealed class Stats
        {
            public int Images, Cachees, Motifs;
            public readonly List<string> Doublons = new List<string>();
        }

        private static string SansZip(string nom) => nom.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? nom.Substring(0, nom.Length - 4) : nom;

        /// <summary>Dossiers et archives .zip du dossier des packs.</summary>
        public static List<string> Disponibles()
        {
            var l = new List<string>();
            try
            {
                foreach (string d in Directory.EnumerateDirectories(Dossier)) l.Add(Path.GetFileName(d));
                foreach (string z in Directory.EnumerateFiles(Dossier, "*.zip")) l.Add(Path.GetFileName(z));
            }
            catch { /* dossier absent */ }
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }

        private static string LireDossier(string nom, int rang, string dossier, Stats stats)
        {
            var fichiers = Directory.EnumerateFiles(dossier, "*.png", SearchOption.AllDirectories)
                .Select(f => (chemin: f, rel: Path.GetRelativePath(dossier, f).Replace('\\', '/')))
                .Where(x => !Ignore(x.rel) && !EstIcone(x.rel) && !EstMotif(x.rel))
                .OrderBy(x => x.rel.Count(c => c == '/'))
                .ThenBy(x => x.rel, StringComparer.OrdinalIgnoreCase);
            foreach ((string chemin, string rel) in fichiers)
                Ajouter(new ImagePack { Pack = nom, Rang = rang, Chemin = chemin, Relatif = rel }, Path.GetFileNameWithoutExtension(rel), stats);
            string regles = Path.Combine(dossier, "motifs.txt");
            if (File.Exists(regles))
                stats.Motifs += LireMotifs(nom, rang, File.ReadAllText(regles), rel =>
                {
                    string f = Path.Combine(dossier, rel);
                    return File.Exists(f) ? new ImagePack { Pack = nom, Rang = rang, Chemin = f, Relatif = rel } : null;
                });
            string txt = Path.Combine(dossier, "pack.txt");
            return File.Exists(txt) ? PremiereLigne(File.ReadAllText(txt)) : null;
        }

        private static string LireZip(string nom, int rang, string zip, Stats stats)
        {
            string description = null, regles = null, racine = "";
            using ZipArchive z = ZipFile.OpenRead(zip);
            var entrees = z.Entries
                .Where(e => e.Length > 0 && !Ignore(e.FullName))
                .OrderBy(e => e.FullName.Count(c => c == '/'))
                .ThenBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (ZipArchiveEntry e in entrees)
            {
                if (e.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !EstIcone(e.FullName) && !EstMotif(e.FullName))
                    Ajouter(new ImagePack { Pack = nom, Rang = rang, Chemin = zip, Entree = e.FullName, Relatif = e.FullName },
                            Path.GetFileNameWithoutExtension(e.Name), stats);
                else if (description == null && e.Name.Equals("pack.txt", StringComparison.OrdinalIgnoreCase))
                {
                    using var r = new StreamReader(e.Open(), Encoding.UTF8);
                    description = PremiereLigne(r.ReadToEnd());
                }
                else if (regles == null && e.Name.Equals("motifs.txt", StringComparison.OrdinalIgnoreCase) && e.FullName.Count(c => c == '/') <= 1)
                {
                    using var r = new StreamReader(e.Open(), Encoding.UTF8);
                    regles = r.ReadToEnd();
                    racine = e.FullName.Substring(0, e.FullName.Length - e.Name.Length); // « » ou « MonPack/ »
                }
            }
            if (regles != null)
                stats.Motifs += LireMotifs(nom, rang, regles, rel =>
                {
                    // certains outils de Windows écrivent les chemins des .zip avec « \ » : on compare avec « / »
                    string Normal(string f) => f.Replace('\\', '/');
                    string r0 = Normal(racine);
                    ZipArchiveEntry e = entrees.FirstOrDefault(x => Normal(x.FullName).Equals(r0 + rel, StringComparison.OrdinalIgnoreCase))
                                        ?? entrees.FirstOrDefault(x => Normal(x.FullName).Equals(rel, StringComparison.OrdinalIgnoreCase));
                    return e == null ? null : new ImagePack { Pack = nom, Rang = rang, Chemin = zip, Entree = e.FullName, Relatif = Normal(e.FullName) };
                });
            return description;
        }

        /// <summary>Images d'un dossier « motifs » (à la racine du pack) : des motifs pour motifs.txt, pas des sprites.</summary>
        private static bool EstMotif(string relatif)
        {
            string[] p = relatif.Replace('\\', '/').Trim('/').Split('/');
            return (p.Length >= 2 && p[0].Equals("motifs", StringComparison.OrdinalIgnoreCase)) ||
                   (p.Length >= 3 && p[1].Equals("motifs", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Lit un fichier motifs.txt. Une règle par ligne :
        ///   cibles = image [teinter|remplacer|multiplier] [x2] [60%] [net]
        /// Cibles : noms de sprites (avec * et ?), ou « texture:Nom » pour tous les sprites d'une texture.
        /// Renvoie le nombre de règles valides.
        /// </summary>
        private static int LireMotifs(string pack, int rang, string texte, Func<string, ImagePack> image)
        {
            int n = 0, num = 0;
            var images = new Dictionary<string, ImagePack>(StringComparer.OrdinalIgnoreCase);
            foreach (string brute in texte.Split('\n'))
            {
                num++;
                string l = brute.Trim().TrimStart('﻿');
                int diese = l.IndexOf('#');
                if (diese >= 0) l = l.Substring(0, diese).Trim();
                if (l.Length == 0) continue;
                string lieu = $"Pack « {pack} », motifs.txt ligne {num}";
                int egal = l.IndexOf('=');
                string[] cibles = egal > 0 ? l.Substring(0, egal).Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries) : new string[0];
                string[] reste = egal > 0 ? l.Substring(egal + 1).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries) : new string[0];
                if (cibles.Length == 0 || reste.Length == 0)
                {
                    PacksPlugin.Journal.LogWarning($"{lieu} : « {l} » n'est pas une règle (cibles = image [options]).");
                    continue;
                }
                string rel = reste[0].Replace('\\', '/').TrimStart('/');
                if (!images.TryGetValue(rel, out ImagePack img))
                {
                    img = image(rel);
                    images[rel] = img;
                }
                if (img == null)
                {
                    PacksPlugin.Journal.LogWarning($"{lieu} : image « {rel} » introuvable dans le pack.");
                    continue;
                }
                var modele = new Motif { Pack = pack, Rang = rang, Image = img, Texte = l };
                bool ok = true;
                for (int i = 1; i < reste.Length && ok; i++)
                {
                    string o = reste[i].ToLowerInvariant();
                    if (o.StartsWith("teint")) modele.Mode = ModeMotif.Teinter;
                    else if (o.StartsWith("rempla")) modele.Mode = ModeMotif.Remplacer;
                    else if (o.StartsWith("multipli")) modele.Mode = ModeMotif.Multiplier;
                    else if (o == "net") modele.Net = true;
                    else if (o.EndsWith("%") && float.TryParse(o.TrimEnd('%').Replace(',', '.'), System.Globalization.NumberStyles.Float,
                                                               System.Globalization.CultureInfo.InvariantCulture, out float pc))
                        modele.Force = Math.Clamp(pc / 100f, 0f, 1f);
                    else if (o.StartsWith("x") && float.TryParse(o.Substring(1).Replace(',', '.'), System.Globalization.NumberStyles.Float,
                                                                 System.Globalization.CultureInfo.InvariantCulture, out float ech) && ech > 0f)
                        modele.Echelle = ech;
                    else
                    {
                        PacksPlugin.Journal.LogWarning($"{lieu} : option « {reste[i]} » inconnue (teinter, remplacer, multiplier, x2, 60%, net).");
                        ok = false;
                    }
                }
                if (!ok) continue;
                foreach (string c in cibles)
                {
                    bool parTexture = c.StartsWith("texture:", StringComparison.OrdinalIgnoreCase);
                    string motif = parTexture ? c.Substring(8) : c;
                    if (motif.Length == 0) continue;
                    var re = new Regex("^" + Regex.Escape(motif).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                                       RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    _motifs.Add(new Motif
                    {
                        Pack = pack, Rang = rang, Image = img, Texte = l, Mode = modele.Mode, Force = modele.Force,
                        Echelle = modele.Echelle, Net = modele.Net, Sprites = parTexture ? null : re, Textures = parTexture ? re : null,
                    });
                }
                n++;
            }
            return n;
        }

        /// <summary>Règle de motif qui vise ce sprite (nom du sprite, ou de sa texture) : la première dans l'ordre des packs.</summary>
        public static Motif ChercherMotif(string nomSprite, string nomTexture)
        {
            foreach (Motif m in _motifs)
                if (m.Vise(nomSprite, nomTexture)) return m;
            return null;
        }

        /// <summary>Fichiers cachés et dossiers ajoutés par macOS dans les archives.</summary>
        private static bool Ignore(string relatif)
        {
            foreach (string part in relatif.Replace('\\', '/').Split('/'))
                if (part.StartsWith(".", StringComparison.Ordinal) || part.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void Ajouter(ImagePack image, string nom, Stats stats)
        {
            stats.Images++;
            if (_parNom.TryGetValue(nom, out ImagePack deja))
            {
                if (deja.Rang == image.Rang) stats.Doublons.Add(image.Relatif);
                else stats.Cachees++;
                return;
            }
            _parNom[nom] = image;
        }

        private static string PremiereLigne(string texte)
        {
            foreach (string l in texte.Split('\n'))
            {
                string t = l.Trim();
                if (t.Length > 0) return t.Length > 160 ? t.Substring(0, 160) + "..." : t;
            }
            return null;
        }

        /// <summary>
        /// Image à utiliser pour un sprite : celle qui porte son nom, sinon celle qui porte le nom de sa texture (la texture
        /// entière est alors remplacée, à la même échelle pour tous ses sprites). Le premier pack de la liste l'emporte ;
        /// dans un même pack, l'image du sprite passe avant celle de la texture.
        /// </summary>
        public static Source Chercher(string nomSprite, string nomTexture)
        {
            ImagePack a = Image(nomSprite);
            // « sprite@texture.png » : seulement le sprite de ce nom dans cette texture (des sprites de cartes différentes,
            // ou du salon, portent parfois le même nom) ; passe avant « sprite.png » dans un même pack
            if (!string.IsNullOrEmpty(nomSprite) && !string.IsNullOrEmpty(nomTexture))
            {
                ImagePack q = Image(nomSprite + "@" + nomTexture);
                if (q != null && (a == null || q.Rang <= a.Rang)) a = q;
            }
            ImagePack b = string.IsNullOrEmpty(nomTexture) || string.Equals(nomTexture, nomSprite, StringComparison.OrdinalIgnoreCase)
                ? null : Image(nomTexture);
            if (a == null && b == null) return default;
            if (b == null || (a != null && a.Rang <= b.Rang)) return new Source { Image = a };
            return new Source { Image = b, ParTexture = true };
        }

        private static ImagePack Image(string nom)
        {
            if (string.IsNullOrEmpty(nom)) return null;
            return _parNom.TryGetValue(NomDeFichier(nom), out ImagePack i) ? i : null;
        }

        private static readonly char[] Interdits = Path.GetInvalidFileNameChars();

        /// <summary>Nom de fichier d'un sprite : caractères interdits dans les noms de fichiers remplacés par « _ ».</summary>
        public static string NomDeFichier(string nom)
        {
            if (string.IsNullOrEmpty(nom)) return nom;
            if (nom.IndexOfAny(Interdits) >= 0)
            {
                var sb = new StringBuilder(nom.Length);
                foreach (char c in nom) sb.Append(Array.IndexOf(Interdits, c) >= 0 ? '_' : c);
                nom = sb.ToString();
            }
            return nom.TrimEnd(' ', '.');
        }

        /// <summary>Libère les textures chargées (au rechargement).</summary>
        public static void Liberer()
        {
            foreach (ImagePack i in _parNom.Values) i.Liberer();
            foreach (Motif m in _motifs) m.Liberer();
        }
    }
}
