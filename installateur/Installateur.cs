using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Drawing;
using Microsoft.Win32;
using System.Reflection;

[assembly: AssemblyTitle("Installateur Packs de textures (Among Us)")]
[assembly: AssemblyDescription("Installe BepInEx 6 et le mod Packs de textures. Mod de fan non officiel, sans lien avec Innersloth.")]
[assembly: AssemblyProduct("Packs de textures pour Among Us")]
[assembly: AssemblyCompany("Minecraft-2048")]
[assembly: AssemblyCopyright("MIT (c) 2026 Minecraft_2048")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]

// Installateur du mod Among Us « Packs de textures » : trouve le jeu, installe BepInEx 6 (IL2CPP) depuis le site
// officiel de BepInEx, puis le mod et les packs d'exemple depuis GitHub. Rien d'autre n'est téléchargé ni envoyé.
// Compiler : compiler.ps1 (C# vers .NET Framework 4.8, présent dans Windows 10 et 11). MIT.
// This mod is not affiliated with Among Us or Innersloth LLC, and the content contained therein is not endorsed or
// otherwise sponsored by Innersloth LLC. Portions of the materials contained herein are property of Innersloth LLC.
// © Innersloth LLC.

namespace AmongUsPacksInstaller
{
    // ------------------------------------------------------------------ textes (français ou anglais, selon Windows)

    static class Textes
    {
        public static bool Fr = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
        public static string T(string fr, string en) { return Fr ? fr : en; }
    }

    static class Adresses
    {
        public const string Depot = "Minecraft-2048/among-us-texture-packs-mod";
        public static string Page = "https://github.com/" + Depot;
        // Build BepInEx fixé, celui avec lequel le mod est essayé (6.0.0-be.735). Le bon fichier selon 64 ou 32 bits.
        public const string NumeroBepInEx = "735";
        public const string CommitBepInEx = "5fef357";
        public static Func<bool, string> BepInEx = x64 =>
            "https://builds.bepinex.dev/projects/bepinex_be/" + NumeroBepInEx + "/BepInEx-Unity.IL2CPP-win-" +
            (x64 ? "x64" : "x86") + "-6.0.0-be." + NumeroBepInEx + "%2B" + CommitBepInEx + ".zip";
        public static string DerniereVersion = "https://api.github.com/repos/" + Depot + "/releases/latest";
        // Empreintes SHA-256 des archives officielles de ce build (builds.bepinex.dev, relevées le 29/11/2026), contrôlées à chaque installation.
        public static string EmpreinteX64 = "badef8112853a00939a0df6ca143bc0a4e3dc02bd4d21b873302731bfa0e4df4";
        public static string EmpreinteX86 = "9cd83eae4d47ab07e4ad7f4d98a0085f60fb4b61957857ff197c8729cf1bc483";
    }

    // ------------------------------------------------------------------ le jeu

    sealed class Jeu
    {
        public string Dossier;
        public string Source;     // « Xbox », « Steam », « Epic », « Choisi »
        public bool? X64;         // null : architecture inconnue
        public bool Il2cpp;       // GameAssembly.dll présent
        public override string ToString()
        {
            string arch = X64 == null ? "?" : X64.Value ? "64 bits" : "32 bits";
            return Source + "  —  " + Dossier + "  (" + arch + ")";
        }
    }

    static class Chercheur
    {
        public const string Exe = "Among Us.exe";

        /// <summary>Architecture d'un exécutable (en-tête PE) : true = 64 bits, false = 32 bits, null = inconnu.</summary>
        public static bool? EstX64(string exe)
        {
            try
            {
                using (FileStream f = File.OpenRead(exe))
                using (var r = new BinaryReader(f))
                {
                    f.Position = 0x3C;
                    int pe = r.ReadInt32();
                    f.Position = pe + 4;
                    ushort machine = r.ReadUInt16();
                    if (machine == 0x8664) return true;
                    if (machine == 0x14c) return false;
                }
            }
            catch { /* illisible */ }
            return null;
        }

        public static Jeu DepuisDossier(string dossier, string source)
        {
            string exe = Path.Combine(dossier, Exe);
            if (!File.Exists(exe)) return null;
            // version Xbox : « Among Us.exe » est protégé en lecture ; on lit l'architecture dans les DLL du jeu
            string ga = Path.Combine(dossier, "GameAssembly.dll");
            return new Jeu
            {
                Dossier = dossier,
                Source = source,
                X64 = EstX64(ga) ?? EstX64(Path.Combine(dossier, "UnityPlayer.dll")) ?? EstX64(exe),
                Il2cpp = File.Exists(ga),
            };
        }

        public static List<Jeu> Tous()
        {
            var trouves = new List<Jeu>();
            Action<string, string> essayer = (dossier, source) =>
            {
                try
                {
                    string d = Path.GetFullPath(dossier);
                    if (trouves.Any(j => string.Equals(j.Dossier, d, StringComparison.OrdinalIgnoreCase))) return;
                    Jeu j2 = DepuisDossier(d, source);
                    if (j2 != null) trouves.Add(j2);
                }
                catch { /* chemin invalide */ }
            };
            // Xbox / Microsoft Store : dossier XboxGames à la racine des disques
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try { if (!d.IsReady) continue; } catch { continue; }
                essayer(Path.Combine(d.RootDirectory.FullName, "XboxGames", "Among Us", "Content"), "Xbox / Microsoft Store");
            }
            foreach (string lib in BibliothequesSteam())
                essayer(Path.Combine(lib, "steamapps", "common", "Among Us"), "Steam");
            foreach (string d in DossiersEpic()) essayer(d, "Epic Games");
            return trouves;
        }

        static IEnumerable<string> BibliothequesSteam()
        {
            var racines = new List<string>();
            Action<RegistryKey, string, string> lire = (cle, sous, nom) =>
            {
                try
                {
                    using (RegistryKey k = cle.OpenSubKey(sous))
                    {
                        string v = k == null ? null : k.GetValue(nom) as string;
                        if (!string.IsNullOrEmpty(v)) racines.Add(v.Replace('/', '\\'));
                    }
                }
                catch { /* pas de Steam */ }
            };
            lire(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
            lire(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
            lire(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");
            var libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string r in racines)
            {
                libs.Add(r);
                string vdf = Path.Combine(r, "steamapps", "libraryfolders.vdf");
                try
                {
                    if (!File.Exists(vdf)) continue;
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s*\"([^\"]+)\""))
                        libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
                }
                catch { /* fichier illisible */ }
            }
            return libs;
        }

        static IEnumerable<string> DossiersEpic()
        {
            var trouves = new List<string>();
            try
            {
                string m = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                        @"Epic\EpicGamesLauncher\Data\Manifests");
                if (!Directory.Exists(m)) return trouves;
                foreach (string f in Directory.GetFiles(m, "*.item"))
                {
                    string t = File.ReadAllText(f);
                    Match nom = Regex.Match(t, "\"DisplayName\"\\s*:\\s*\"([^\"]+)\"");
                    Match dossier = Regex.Match(t, "\"InstallLocation\"\\s*:\\s*\"([^\"]+)\"");
                    if (nom.Success && dossier.Success && nom.Groups[1].Value.IndexOf("Among Us", StringComparison.OrdinalIgnoreCase) >= 0)
                        trouves.Add(dossier.Groups[1].Value.Replace(@"\\", @"\").Replace("/", @"\"));
                }
            }
            catch { /* Epic absent */ }
            return trouves;
        }
    }

    // ------------------------------------------------------------------ ce qui est déjà installé

    sealed class Etat
    {
        public string BepInEx;   // version, ou null
        public string Mod;       // version du mod, ou null
        public string DossierPlugins, DossierPacks;

        public static Etat Lire(string dossier)
        {
            var e = new Etat
            {
                DossierPlugins = Path.Combine(dossier, "BepInEx", "plugins"),
                DossierPacks = Path.Combine(dossier, "BepInEx", "packs-de-textures"),
            };
            string coeur = Path.Combine(dossier, "BepInEx", "core", "BepInEx.Core.dll");
            if (File.Exists(coeur))
            {
                e.BepInEx = "?";
                try
                {
                    string v = FileVersionInfo.GetVersionInfo(coeur).ProductVersion;
                    if (!string.IsNullOrEmpty(v)) e.BepInEx = v.Split('+')[0];
                }
                catch { /* version illisible */ }
            }
            string mod = Path.Combine(e.DossierPlugins, "AmongUsPacks.dll");
            if (File.Exists(mod))
            {
                e.Mod = "?";
                try
                {
                    string v = FileVersionInfo.GetVersionInfo(mod).ProductVersion;
                    if (!string.IsNullOrEmpty(v)) e.Mod = v.Split('+')[0];
                }
                catch { /* version illisible */ }
            }
            return e;
        }
    }

    sealed class Publication
    {
        public string Version;
        public Dictionary<string, Fichier> Fichiers = new Dictionary<string, Fichier>(StringComparer.OrdinalIgnoreCase);
    }

    sealed class Fichier
    {
        public string Url;
        public string Empreinte; // « sha256:... » quand GitHub la donne, sinon null
    }

    // ------------------------------------------------------------------ téléchargements

    static class Reseau
    {
        static readonly HttpClient Client = CreerClient();

        static HttpClient CreerClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var c = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("AmongUsPacks-Installer");
            return c;
        }

        public static Publication DerniereVersion(CancellationToken jeton)
        {
            string json = Texte(Adresses.DerniereVersion, jeton);
            return Lire(json);
        }

        public static Publication Lire(string json)
        {
            var s = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var racine = (Dictionary<string, object>)s.DeserializeObject(json);
            var p = new Publication { Version = Convert.ToString(racine["tag_name"]).TrimStart('v') };
            foreach (object o in (object[])racine["assets"])
            {
                var a = (Dictionary<string, object>)o;
                object empreinte;
                a.TryGetValue("digest", out empreinte);
                p.Fichiers[Convert.ToString(a["name"])] = new Fichier
                {
                    Url = Convert.ToString(a["browser_download_url"]),
                    Empreinte = empreinte as string,
                };
            }
            return p;
        }

        static string Texte(string url, CancellationToken jeton)
        {
#if TESTS
            if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return File.ReadAllText(new Uri(url).LocalPath);
#endif
            using (HttpResponseMessage r = Client.GetAsync(url, jeton).GetAwaiter().GetResult())
            {
                if (!r.IsSuccessStatusCode) throw new IOException(url + " : " + (int)r.StatusCode + " " + r.ReasonPhrase);
                return r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            }
        }

        /// <summary>Télécharge dans un fichier temporaire (effacé par l'appelant) ; avancement de 0 à 100.</summary>
        public static string Telecharger(string url, Action<int> avancement, CancellationToken jeton)
        {
            string dest = Path.Combine(Path.GetTempPath(), "packs-" + Guid.NewGuid().ToString("N") + ".tmp");
#if TESTS
            if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(new Uri(url).LocalPath, dest, true);
                avancement(100);
                return dest;
            }
#endif
            try
            {
                using (HttpResponseMessage r = Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, jeton).GetAwaiter().GetResult())
                {
                    if (!r.IsSuccessStatusCode) throw new IOException(url + " : " + (int)r.StatusCode + " " + r.ReasonPhrase);
                    long? total = r.Content.Headers.ContentLength;
                    using (Stream entree = r.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    using (FileStream sortie = File.Create(dest))
                    {
                        var tampon = new byte[81920];
                        long lus = 0;
                        int n, dernier = -1;
                        while ((n = entree.Read(tampon, 0, tampon.Length)) > 0)
                        {
                            jeton.ThrowIfCancellationRequested();
                            sortie.Write(tampon, 0, n);
                            lus += n;
                            if (total.HasValue && total.Value > 0)
                            {
                                int p = (int)(lus * 100 / total.Value);
                                if (p != dernier) { dernier = p; avancement(p); }
                            }
                        }
                        if (total.HasValue && lus != total.Value) throw new IOException(Textes.T("Téléchargement incomplet", "Incomplete download"));
                    }
                }
                return dest;
            }
            catch
            {
                try { File.Delete(dest); } catch { }
                throw;
            }
        }

        public static string Sha256(string fichier)
        {
            using (SHA256 h = SHA256.Create())
            using (FileStream f = File.OpenRead(fichier))
                return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        public static void Verifier(string fichier, string empreinte, string nom)
        {
            if (string.IsNullOrEmpty(empreinte)) return;
            string attendue = empreinte.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? empreinte.Substring(7) : empreinte;
            string lue = Sha256(fichier);
            if (!string.Equals(lue, attendue, StringComparison.OrdinalIgnoreCase))
                throw new IOException(Textes.T("Le fichier reçu n'est pas celui attendu : ", "Unexpected file received: ") + nom);
        }
    }

    // ------------------------------------------------------------------ l'installation

    sealed class Choix
    {
        public bool BepInEx = true;
        public bool Reinstaller; // BepInEx déjà là : le réinstaller quand même
        public bool Mod = true;
        public List<string> Packs = new List<string>(); // « Neon.zip »...
    }

    sealed class Installation
    {
        readonly Jeu _jeu;
        readonly Choix _choix;
        readonly Action<string> _journal;
        readonly Action<int> _avancement;
        readonly CancellationToken _jeton;

        public Installation(Jeu jeu, Choix choix, Action<string> journal, Action<int> avancement, CancellationToken jeton)
        {
            _jeu = jeu;
            _choix = choix;
            _journal = journal;
            _avancement = avancement;
            _jeton = jeton;
        }

        /// <summary>Among Us est-il ouvert ? (remplacé dans les tests)</summary>
        public static Func<bool> JeuOuvert = () => Process.GetProcessesByName("Among Us").Length > 0;

        /// <summary>Peut-on écrire dans le dossier du jeu ? (lève UnauthorizedAccessException sinon)</summary>
        public static void TesterEcriture(string dossier)
        {
            string t = Path.Combine(dossier, ".packs-ecriture-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(t, "x");
            File.Delete(t);
        }

        public void Faire()
        {
            if (JeuOuvert()) throw new InvalidOperationException(Textes.T("Ferme Among Us avant l'installation.", "Close Among Us before installing."));
            TesterEcriture(_jeu.Dossier);
            Etat avant = Etat.Lire(_jeu.Dossier);
            if (_choix.BepInEx && (avant.BepInEx == null || _choix.Reinstaller)) InstallerBepInEx();
            else if (avant.BepInEx != null) _journal(Textes.T("BepInEx est déjà installé (", "BepInEx is already installed (") + avant.BepInEx + ").");
            Publication pub = null;
            if (_choix.Mod || _choix.Packs.Count > 0)
            {
                _journal(Textes.T("Recherche de la dernière version du mod...", "Looking for the latest version of the mod..."));
                pub = Reseau.DerniereVersion(_jeton);
                _journal(Textes.T("Dernière version : ", "Latest version: ") + pub.Version);
            }
            if (_choix.Mod) InstallerMod(pub);
            foreach (string p in _choix.Packs) InstallerPack(pub, p);
            _journal(Textes.T("Terminé !", "Done!"));
        }

        void InstallerBepInEx()
        {
            if (_jeu.X64 == null) throw new InvalidOperationException(Textes.T("Type de jeu inconnu : impossible de choisir BepInEx.", "Unknown game type: cannot choose BepInEx."));
            bool x64 = _jeu.X64.Value;
            _journal(Textes.T("Téléchargement de BepInEx 6 (IL2CPP, ", "Downloading BepInEx 6 (IL2CPP, ") + (x64 ? "64" : "32") + " bits)...");
            string zip = Reseau.Telecharger(Adresses.BepInEx(x64), _avancement, _jeton);
            try
            {
                Reseau.Verifier(zip, x64 ? Adresses.EmpreinteX64 : Adresses.EmpreinteX86, "BepInEx");
                _journal(Textes.T("Installation de BepInEx...", "Installing BepInEx..."));
                Extraire(zip, _jeu.Dossier);
            }
            finally
            {
                try { File.Delete(zip); } catch { }
            }
            if (!File.Exists(Path.Combine(_jeu.Dossier, "BepInEx", "core", "BepInEx.Core.dll")) ||
                !File.Exists(Path.Combine(_jeu.Dossier, "winhttp.dll")))
                throw new IOException(Textes.T("BepInEx ne s'est pas installé correctement.", "BepInEx did not install correctly."));
        }

        /// <summary>Extrait une archive dans le dossier, sans jamais sortir du dossier ni toucher aux réglages et plugins existants.</summary>
        public static void Extraire(string zip, string dossier)
        {
            string racine = Path.GetFullPath(dossier).TrimEnd('\\') + "\\";
            using (ZipArchive a = ZipFile.OpenRead(zip))
                foreach (ZipArchiveEntry e in a.Entries)
                {
                    string rel = e.FullName.Replace('/', '\\');
                    if (rel.Length == 0 || rel.EndsWith("\\")) continue; // dossier
                    string dest = Path.GetFullPath(Path.Combine(racine, rel));
                    if (!dest.StartsWith(racine, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Archive : " + e.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    e.ExtractToFile(dest, true);
                }
        }

        void InstallerMod(Publication pub)
        {
            Fichier f;
            if (!pub.Fichiers.TryGetValue("AmongUsPacks.dll", out f))
                throw new IOException(Textes.T("Le mod est introuvable dans la dernière version.", "The mod was not found in the latest version."));
            _journal(Textes.T("Installation du mod ", "Installing the mod ") + pub.Version + "...");
            string dll = Reseau.Telecharger(f.Url, _avancement, _jeton);
            try
            {
                Reseau.Verifier(dll, f.Empreinte, "AmongUsPacks.dll");
                string plugins = Path.Combine(_jeu.Dossier, "BepInEx", "plugins");
                Directory.CreateDirectory(plugins);
                File.Copy(dll, Path.Combine(plugins, "AmongUsPacks.dll"), true);
            }
            finally
            {
                try { File.Delete(dll); } catch { }
            }
        }

        void InstallerPack(Publication pub, string nom)
        {
            Fichier f;
            if (!pub.Fichiers.TryGetValue(nom, out f))
            {
                _journal(Textes.T("Pack absent de cette version : ", "Pack not in this version: ") + nom);
                return;
            }
            _journal(Textes.T("Installation du pack ", "Installing the pack ") + nom + "...");
            string zip = Reseau.Telecharger(f.Url, _avancement, _jeton);
            try
            {
                Reseau.Verifier(zip, f.Empreinte, nom);
                string packs = Path.Combine(_jeu.Dossier, "BepInEx", "packs-de-textures");
                Directory.CreateDirectory(packs);
                File.Copy(zip, Path.Combine(packs, nom), true);
            }
            finally
            {
                try { File.Delete(zip); } catch { }
            }
        }

        /// <summary>Retire seulement le mod (BepInEx, les packs et les réglages restent).</summary>
        public static void Desinstaller(string dossier)
        {
            if (JeuOuvert()) throw new InvalidOperationException(Textes.T("Ferme Among Us avant la désinstallation.", "Close Among Us before uninstalling."));
            string dll = Path.Combine(dossier, "BepInEx", "plugins", "AmongUsPacks.dll");
            if (File.Exists(dll)) File.Delete(dll);
        }
    }

    // ------------------------------------------------------------------ la fenêtre

    sealed class Fenetre : Form
    {
        static readonly string[] Packs = { "Pixel-retro.zip", "Neon.zip", "Chalet.zip", "Volcan.zip", "Neon-carte.zip" };

        readonly ComboBox _jeux = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
        readonly Button _parcourir = new Button();
        readonly Label _etat = new Label { AutoSize = false, Height = 34 };
        readonly CheckBox _bepinex = new CheckBox { Checked = true, AutoSize = true };
        readonly CheckBox _mod = new CheckBox { Checked = true, AutoSize = true };
        readonly CheckBox[] _packs;
        readonly Button _installer = new Button(), _desinstaller = new Button(), _dossierPacks = new Button(), _page = new Button();
        readonly ProgressBar _barre = new ProgressBar { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
        readonly TextBox _journal = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom };
        readonly Label _avertissement = new Label { AutoSize = false, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
        readonly CancellationTokenSource _arret = new CancellationTokenSource();
        bool _enCours;

        public Fenetre()
        {
            Text = Textes.T("Packs de textures pour Among Us — installation", "Texture Packs for Among Us — installer");
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(640, 600);
            MinimumSize = new Size(600, 560);
            StartPosition = FormStartPosition.CenterScreen;
            Padding = new Padding(12);

            var titre = new Label
            {
                Text = Textes.T("Packs de textures pour Among Us", "Texture Packs for Among Us"),
                Font = new Font("Segoe UI", 14f, FontStyle.Bold), Location = new Point(12, 10), AutoSize = true,
            };
            var sous = new Label
            {
                Text = Textes.T("Installe BepInEx et le mod au bon endroit. Ne touche à rien d'autre sur l'ordinateur.",
                                "Installs BepInEx and the mod in the right place. Nothing else on the computer is touched."),
                Location = new Point(13, 42), AutoSize = true,
            };
            var lblJeu = new Label { Text = Textes.T("Dossier du jeu", "Game folder"), Location = new Point(13, 72), AutoSize = true };
            _jeux.SetBounds(13, 92, ClientSize.Width - 13 - 116 - 12, 24);
            _parcourir.Text = Textes.T("Parcourir...", "Browse...");
            _parcourir.SetBounds(ClientSize.Width - 12 - 108, 91, 108, 26);
            _parcourir.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _etat.SetBounds(13, 120, ClientSize.Width - 26, 34);
            _etat.ForeColor = Color.DimGray;
            _etat.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;

            var boite = new GroupBox { Text = Textes.T("À installer", "To install"), Location = new Point(13, 158), Size = new Size(ClientSize.Width - 26, 152), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            _bepinex.Text = Textes.T("BepInEx 6 (chargeur de mods, site officiel)", "BepInEx 6 (mod loader, official site)");
            _bepinex.Location = new Point(14, 22);
            _mod.Text = Textes.T("Le mod « Packs de textures » (dernière version, GitHub)", "The « Texture Packs » mod (latest version, GitHub)");
            _mod.Location = new Point(14, 46);
            boite.Controls.Add(_bepinex);
            boite.Controls.Add(_mod);
            var lblPacks = new Label { Text = Textes.T("Packs d'exemple :", "Example packs:"), Location = new Point(14, 76), AutoSize = true };
            boite.Controls.Add(lblPacks);
            _packs = new CheckBox[Packs.Length];
            for (int i = 0; i < Packs.Length; i++)
            {
                var c = new CheckBox { Text = Path.GetFileNameWithoutExtension(Packs[i]), AutoSize = true, Location = new Point(14 + (i % 5) * 118, 98) };
                _packs[i] = c;
                boite.Controls.Add(c);
            }
            var note = new Label { Text = Textes.T("Les packs se choisissent ensuite en jeu : Réglages > Graphismes > Packs de textures.", "Packs are then chosen in game: Settings > Graphics > Texture packs."), Location = new Point(14, 124), AutoSize = true, ForeColor = Color.DimGray };
            boite.Controls.Add(note);

            _installer.Text = Textes.T("Installer", "Install");
            _installer.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _installer.SetBounds(13, 320, 130, 32);
            _desinstaller.Text = Textes.T("Retirer le mod", "Remove the mod");
            _desinstaller.SetBounds(151, 320, 120, 32);
            _dossierPacks.Text = Textes.T("Dossier des packs", "Packs folder");
            _dossierPacks.SetBounds(279, 320, 130, 32);
            _page.Text = Textes.T("Page du mod", "Mod page");
            _page.SetBounds(417, 320, 110, 32);

            _barre.SetBounds(13, 362, ClientSize.Width - 26, 18);
            _barre.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            _journal.SetBounds(13, 388, ClientSize.Width - 26, ClientSize.Height - 388 - 96);
            _journal.Font = new Font("Consolas", 9f);
            _avertissement.SetBounds(13, ClientSize.Height - 88, ClientSize.Width - 26, 80);
            _avertissement.ForeColor = Color.DimGray;
            _avertissement.Font = new Font("Segoe UI", 7.5f);
            _avertissement.Text = "This mod is not affiliated with Among Us or Innersloth LLC, and the content contained therein is not endorsed or " +
                                  "otherwise sponsored by Innersloth LLC. Portions of the materials contained herein are property of Innersloth LLC. © Innersloth LLC.";

            Controls.AddRange(new Control[] { titre, sous, lblJeu, _jeux, _parcourir, _etat, boite, _installer, _desinstaller, _dossierPacks, _page, _barre, _journal, _avertissement });
            foreach (Control c in new Control[] { _installer, _desinstaller, _dossierPacks, _page }) c.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            _jeux.SelectedIndexChanged += (s, e) => MettreAJourEtat();
            _parcourir.Click += (s, e) => Parcourir();
            _installer.Click += (s, e) => Lancer();
            _desinstaller.Click += (s, e) => Retirer();
            _dossierPacks.Click += (s, e) => OuvrirDossier();
            _page.Click += (s, e) => Ouvrir(Adresses.Page);
            FormClosing += (s, e) => _arret.Cancel();
            Shown += (s, e) => Charger();
        }

        void Charger()
        {
            foreach (Jeu j in Chercheur.Tous()) _jeux.Items.Add(j);
            if (_jeux.Items.Count > 0) _jeux.SelectedIndex = 0;
            else _etat.Text = Textes.T("Among Us n'a pas été trouvé automatiquement : choisis son dossier avec « Parcourir ».",
                                       "Among Us was not found automatically: choose its folder with « Browse ».");
            // reprise après « Relancer en administrateur »
            string[] args = Environment.GetCommandLineArgs();
            int k = Array.IndexOf(args, "--dossier");
            if (k >= 0 && k + 1 < args.Length) Ajouter(args[k + 1], Textes.T("Choisi", "Chosen"));
        }

        Jeu Selection { get { return _jeux.SelectedItem as Jeu; } }

        void Ajouter(string dossier, string source)
        {
            Jeu j = Chercheur.DepuisDossier(dossier, source);
            if (j == null)
            {
                MessageBox.Show(this, Textes.T("Pas de « Among Us.exe » dans ce dossier.", "No « Among Us.exe » in this folder."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _jeux.Items.Add(j);
            _jeux.SelectedItem = j;
        }

        void Parcourir()
        {
            using (var d = new FolderBrowserDialog { Description = Textes.T("Choisis le dossier d'Among Us (celui qui contient « Among Us.exe »)", "Choose the Among Us folder (the one that contains « Among Us.exe »)") })
                if (d.ShowDialog(this) == DialogResult.OK) Ajouter(d.SelectedPath, Textes.T("Choisi", "Chosen"));
        }

        void MettreAJourEtat()
        {
            Jeu j = Selection;
            if (j == null) return;
            Etat e = Etat.Lire(j.Dossier);
            var sb = new StringBuilder();
            if (!j.Il2cpp) sb.Append(Textes.T("Attention : ce n'est peut-être pas la bonne version du jeu (GameAssembly.dll absent). ", "Warning: this may not be the right game version (no GameAssembly.dll). "));
            sb.Append("BepInEx : ").Append(e.BepInEx ?? Textes.T("pas installé", "not installed"));
            sb.Append("   —   ").Append(Textes.T("mod : ", "mod: ")).Append(e.Mod ?? Textes.T("pas installé", "not installed"));
            _etat.Text = sb.ToString();
            bool deja = e.BepInEx != null;
            _bepinex.Enabled = true;
            _bepinex.Checked = !deja;
            _bepinex.Text = Textes.T("BepInEx 6 (chargeur de mods, site officiel)", "BepInEx 6 (mod loader, official site)") +
                            (deja ? Textes.T("  — déjà installé", "  — already installed") : "");
        }

        Choix Choisir()
        {
            return new Choix
            {
                BepInEx = _bepinex.Checked,
                Reinstaller = _bepinex.Checked,
                Mod = _mod.Checked,
                Packs = _packs.Where(c => c.Checked).Select((c, i) => Packs[Array.IndexOf(_packs, c)]).ToList(),
            };
        }

        void Journal(string t)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Journal), t); return; }
            _journal.AppendText(t + Environment.NewLine);
        }

        void Avance(int p)
        {
            if (InvokeRequired) { BeginInvoke(new Action<int>(Avance), p); return; }
            _barre.Style = p < 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
            if (p >= 0) _barre.Value = Math.Max(0, Math.Min(100, p));
        }

        async void Lancer()
        {
            Jeu j = Selection;
            if (j == null || _enCours) return;
            if (!j.Il2cpp && MessageBox.Show(this, Textes.T("Ce dossier ne ressemble pas à Among Us (IL2CPP). Continuer ?", "This folder does not look like Among Us (IL2CPP). Continue?"),
                                             Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Choix c = Choisir();
            if (!c.BepInEx && !c.Mod && c.Packs.Count == 0) return;
            _enCours = true;
            Occuper(true);
            _journal.Clear();
            try
            {
                Exception erreur = null;
                await Task.Run(() =>
                {
                    try { new Installation(j, c, Journal, Avance, _arret.Token).Faire(); }
                    catch (Exception e) { erreur = e; }
                });
                if (erreur is UnauthorizedAccessException) ProposerAdmin(j);
                else if (erreur != null)
                {
                    Journal(Textes.T("Erreur : ", "Error: ") + erreur.Message);
                    MessageBox.Show(this, erreur.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                else
                {
                    MettreAJourEtat();
                    MessageBox.Show(this, Textes.T("C'est installé ! Lance Among Us : la première ouverture est plus longue (1 à 3 minutes, l'écran peut rester noir), c'est normal.",
                                                   "Installed! Start Among Us: the first start takes longer (1 to 3 minutes, the screen may stay black), that is normal."),
                                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            finally
            {
                _enCours = false;
                Occuper(false);
                Avance(0);
            }
        }

        void Occuper(bool oui)
        {
            foreach (Control x in new Control[] { _installer, _desinstaller, _jeux, _parcourir, _bepinex, _mod }) x.Enabled = !oui;
            foreach (CheckBox x in _packs) x.Enabled = !oui;
        }

        void ProposerAdmin(Jeu j)
        {
            Journal(Textes.T("Windows refuse d'écrire dans ce dossier.", "Windows refuses to write in this folder."));
            DialogResult r = MessageBox.Show(this, Textes.T("Windows refuse d'écrire dans le dossier du jeu. Relancer l'installation en administrateur ?",
                                                            "Windows refuses to write in the game folder. Restart the installer as administrator?"),
                                             Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--dossier \"" + j.Dossier + "\"") { Verb = "runas", UseShellExecute = true });
                Close();
            }
            catch (Exception e) { Journal(e.Message); }
        }

        void Retirer()
        {
            Jeu j = Selection;
            if (j == null || _enCours) return;
            try
            {
                Installation.Desinstaller(j.Dossier);
                Journal(Textes.T("Mod retiré (BepInEx et les packs restent).", "Mod removed (BepInEx and the packs remain)."));
                MettreAJourEtat();
            }
            catch (UnauthorizedAccessException) { ProposerAdmin(j); }
            catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        void OuvrirDossier()
        {
            Jeu j = Selection;
            if (j == null) return;
            string d = Path.Combine(j.Dossier, "BepInEx", "packs-de-textures");
            try { Directory.CreateDirectory(d); Process.Start("explorer.exe", "\"" + d + "\""); }
            catch (Exception e) { Journal(e.Message); }
        }

        static void Ouvrir(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
    }

    static class Programme
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Fenetre());
        }
    }
}
