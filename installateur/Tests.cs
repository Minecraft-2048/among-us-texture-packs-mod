using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace AmongUsPacksInstaller
{
    /// <summary>
    /// Tests de l'installateur sur un faux dossier de jeu : `TestsInstallateur.exe <dossier vide>`.
    /// Fausse archive BepInEx, fausse publication GitHub (adresses file://). Aucun accès au réseau, aucun vrai jeu touché.
    /// </summary>
    static class Tests
    {
        static int _ok, _echecs;

        static void Verifier(bool condition, string nom)
        {
            if (condition) { _ok++; Console.WriteLine("ok   " + nom); }
            else { _echecs++; Console.WriteLine("RATE " + nom); }
        }

        static byte[] FauxExe(bool x64)
        {
            // en-tête PE minimal : « MZ », décalage de l'en-tête en 0x3C, puis « PE\0\0 » et la machine
            var b = new byte[512];
            b[0] = (byte)'M'; b[1] = (byte)'Z';
            BitConverter.GetBytes(0x80).CopyTo(b, 0x3C);
            b[0x80] = (byte)'P'; b[0x81] = (byte)'E';
            BitConverter.GetBytes((ushort)(x64 ? 0x8664 : 0x14c)).CopyTo(b, 0x84);
            return b;
        }

        static string Jeu(string racine, string nom, bool x64)
        {
            string d = Path.Combine(racine, nom);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "Among Us.exe"), "exe protege : illisible"); // comme la version Xbox
            File.WriteAllBytes(Path.Combine(d, "GameAssembly.dll"), FauxExe(x64));
            return d;
        }

        static void FauxBepInEx(string zip)
        {
            using (ZipArchive a = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (string n in new[] { "winhttp.dll", "doorstop_config.ini", "changelog.txt", ".doorstop_version", "dotnet/corlib.dll",
                                             "BepInEx/core/BepInEx.Core.dll", "BepInEx/core/BepInEx.Unity.IL2CPP.dll" })
                    using (var s = a.CreateEntry(n).Open())
                    using (var w = new StreamWriter(s)) w.Write("faux " + n);
            }
        }

        /// <summary>Image de la fenêtre, hors de l'écran (rien ne s'affiche devant l'utilisateur).</summary>
        static int Apercu(string png)
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            var f = new Fenetre { ShowInTaskbar = false, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new System.Drawing.Point(-6000, -6000) };
            f.Show();
            System.Windows.Forms.Application.DoEvents();
            using (var bmp = new System.Drawing.Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(png);
            }
            f.Close();
            return 0;
        }

        /// <summary>
        /// Essai réel, sur deux faux jeux : `--reel <dossier> <archive x64> <archive x86>` (les vraies archives de BepInEx, déjà
        /// téléchargées), mod et pack Neon depuis la dernière version publiée sur GitHub (vrai réseau).
        /// </summary>
        static int Reel(string racine, string x64zip, string x86zip)
        {
            if (Directory.Exists(racine)) Directory.Delete(racine, true);
            Directory.CreateDirectory(racine);
            Adresses.BepInEx = x64 => new Uri(x64 ? x64zip : x86zip).AbsoluteUri;
            Installation.JeuOuvert = () => false;
            foreach (bool x64 in new[] { true, false })
            {
                string d = Jeu(racine, x64 ? "reel64" : "reel32", x64);
                Jeu j = Chercheur.DepuisDossier(d, "essai");
                Console.WriteLine("--- " + (x64 ? "64" : "32") + " bits : " + j);
                var chrono = System.Diagnostics.Stopwatch.StartNew();
                new Installation(j, new Choix { Packs = new List<string> { "Neon.zip" } }, s => Console.WriteLine("   " + s), p => { }, CancellationToken.None).Faire();
                Etat e = Etat.Lire(d);
                Console.WriteLine("   BepInEx " + e.BepInEx + ", mod " + e.Mod + ", " + chrono.Elapsed.TotalSeconds.ToString("0.0") + " s");
                Verifier(File.Exists(Path.Combine(d, "winhttp.dll")) && Directory.Exists(Path.Combine(d, "dotnet")), "BepInEx complet");
                Verifier(e.BepInEx != null && e.BepInEx.StartsWith("6.0.0"), "version de BepInEx lue");
                Verifier(e.Mod != null, "mod publié installé");
                Verifier(new FileInfo(Path.Combine(d, "BepInEx", "packs-de-textures", "Neon.zip")).Length > 1000, "pack Neon installé");
            }
            // vraie archive, mais d'une autre architecture que le jeu : elle ne passe pas l'empreinte
            Adresses.BepInEx = x64 => new Uri(x64 ? x86zip : x64zip).AbsoluteUri;
            string croise = Jeu(racine, "croise", true);
            bool refus = false;
            try { new Installation(Chercheur.DepuisDossier(croise, "t"), new Choix { Mod = false }, s => { }, p => { }, CancellationToken.None).Faire(); }
            catch (IOException) { refus = true; }
            Verifier(refus, "archive 32 bits pour un jeu 64 bits : refusée");
            Console.WriteLine(_ok + " ok, " + _echecs + " ratés");
            Directory.Delete(racine, true);
            return _echecs == 0 ? 0 : 1;
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 3 && args[0] == "--reel") return Reel(args[1], args[2], args[3]);
            if (args.Length > 1 && args[0] == "--apercu") return Apercu(args[1]);
            string racine = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "tests-installateur-packs");
            if (Directory.Exists(racine)) Directory.Delete(racine, true);
            Directory.CreateDirectory(racine);
            string serveur = Path.Combine(racine, "serveur");
            Directory.CreateDirectory(serveur);
            string zip = Path.Combine(serveur, "bepinex.zip");
            FauxBepInEx(zip);
            File.WriteAllText(Path.Combine(serveur, "AmongUsPacks.dll"), "faux mod 1.0.1");
            File.WriteAllText(Path.Combine(serveur, "Neon.zip"), "faux pack néon");
            string mod = new Uri(Path.Combine(serveur, "AmongUsPacks.dll")).AbsoluteUri;
            string neon = new Uri(Path.Combine(serveur, "Neon.zip")).AbsoluteUri;
            File.WriteAllText(Path.Combine(serveur, "latest.json"),
                "{\"tag_name\":\"v1.0.1\",\"assets\":[" +
                "{\"name\":\"AmongUsPacks.dll\",\"browser_download_url\":\"" + mod + "\",\"digest\":\"sha256:" + Reseau.Sha256(Path.Combine(serveur, "AmongUsPacks.dll")) + "\"}," +
                "{\"name\":\"Neon.zip\",\"browser_download_url\":\"" + neon + "\",\"digest\":null}]}");
            string vraieX64 = Adresses.EmpreinteX64;
            Adresses.EmpreinteX64 = Adresses.EmpreinteX86 = ""; // fausse archive : pas l'empreinte officielle
            Adresses.BepInEx = x64 => new Uri(zip).AbsoluteUri;
            Adresses.DerniereVersion = new Uri(Path.Combine(serveur, "latest.json")).AbsoluteUri;

            // jeu ouvert : l'installation est refusée, rien n'est écrit
            Installation.JeuOuvert = () => true;
            string jOuvert = Jeu(racine, "jeuouvert", true);
            bool refusOuvert = false;
            try { new Installation(Chercheur.DepuisDossier(jOuvert, "t"), new Choix(), s => { }, p => { }, CancellationToken.None).Faire(); }
            catch (InvalidOperationException) { refusOuvert = true; }
            Verifier(refusOuvert && !Directory.Exists(Path.Combine(jOuvert, "BepInEx")), "jeu ouvert : refusé, rien écrit");
            Installation.JeuOuvert = () => false;

            // 1. reconnaissance des jeux
            string j64 = Jeu(racine, "jeu64", true), j32 = Jeu(racine, "jeu32", false);
            Verifier(Chercheur.DepuisDossier(j64, "t").X64 == true, "64 bits reconnu (GameAssembly.dll)");
            string jExe = Path.Combine(racine, "jeuexe"); // sans GameAssembly lisible : l'architecture vient de l'exe
            Directory.CreateDirectory(jExe);
            File.WriteAllBytes(Path.Combine(jExe, "Among Us.exe"), FauxExe(false));
            Verifier(Chercheur.DepuisDossier(jExe, "t").X64 == false && !Chercheur.DepuisDossier(jExe, "t").Il2cpp, "architecture lue dans l'exe ; pas IL2CPP signalé");
            Verifier(Chercheur.DepuisDossier(j32, "t").X64 == false, "32 bits reconnu");
            Verifier(Chercheur.DepuisDossier(Path.Combine(racine, "absent"), "t") == null, "dossier sans jeu refusé");

            // 2. installation complète
            var journal = new List<string>();
            var choix = new Choix { BepInEx = true, Mod = true, Packs = new List<string> { "Neon.zip", "Absent.zip" } };
            new Installation(Chercheur.DepuisDossier(j64, "t"), choix, s => journal.Add(s), p => { }, CancellationToken.None).Faire();
            Verifier(File.Exists(Path.Combine(j64, "winhttp.dll")), "winhttp.dll à la racine du jeu");
            Verifier(File.Exists(Path.Combine(j64, "BepInEx", "core", "BepInEx.Core.dll")), "BepInEx extrait");
            Verifier(File.ReadAllText(Path.Combine(j64, "BepInEx", "plugins", "AmongUsPacks.dll")) == "faux mod 1.0.1", "mod installé");
            Verifier(File.ReadAllText(Path.Combine(j64, "BepInEx", "packs-de-textures", "Neon.zip")) == "faux pack néon", "pack installé");
            Verifier(journal.Any(t => t.Contains("Absent.zip")), "pack absent signalé");
            Etat e = Etat.Lire(j64);
            Verifier(e.BepInEx != null && e.Mod != null, "état lu après installation");

            // 3. déjà installé : BepInEx n'est pas retéléchargé, les réglages existants restent
            Directory.CreateDirectory(Path.Combine(j64, "BepInEx", "config"));
            File.WriteAllText(Path.Combine(j64, "BepInEx", "config", "autre.cfg"), "mon réglage");
            File.WriteAllText(Path.Combine(j64, "BepInEx", "core", "marque.txt"), "à moi");
            journal.Clear();
            new Installation(Chercheur.DepuisDossier(j64, "t"), new Choix { Mod = true }, s => journal.Add(s), p => { }, CancellationToken.None).Faire();
            Verifier(journal.Any(t => t.Contains("déjà installé") || t.Contains("already installed")), "BepInEx déjà là : pas réinstallé");
            Verifier(File.ReadAllText(Path.Combine(j64, "BepInEx", "config", "autre.cfg")) == "mon réglage", "réglages conservés");
            Verifier(File.Exists(Path.Combine(j64, "BepInEx", "core", "marque.txt")), "BepInEx existant conservé");

            // 4. désinstallation du mod seulement
            Installation.Desinstaller(j64);
            Verifier(!File.Exists(Path.Combine(j64, "BepInEx", "plugins", "AmongUsPacks.dll")), "mod retiré");
            Verifier(File.Exists(Path.Combine(j64, "BepInEx", "core", "BepInEx.Core.dll")), "BepInEx gardé");
            Verifier(File.Exists(Path.Combine(j64, "BepInEx", "packs-de-textures", "Neon.zip")), "packs gardés");

            // 5. archive qui essaie de sortir du dossier : refusée
            string mauvais = Path.Combine(racine, "mauvais.zip");
            using (ZipArchive a = ZipFile.Open(mauvais, ZipArchiveMode.Create))
                using (var s = a.CreateEntry("../dehors.txt").Open())
                using (var w = new StreamWriter(s)) w.Write("intrus");
            bool refuse = false;
            try { Installation.Extraire(mauvais, j32); } catch (IOException) { refuse = true; }
            Verifier(refuse && !File.Exists(Path.Combine(racine, "dehors.txt")), "archive malveillante refusée");

            // 6. empreinte fausse : refusée
            bool faux = false;
            try { Reseau.Verifier(zip, "sha256:" + new string('0', 64), "test"); } catch (IOException) { faux = true; }
            Verifier(faux, "empreinte fausse refusée");

            // 6 bis. une archive BepInEx qui n'est pas l'officielle est refusée
            Adresses.EmpreinteX64 = vraieX64;
            string jRefus = Jeu(racine, "jeurefus", true);
            bool refusArchive = false;
            try { new Installation(Chercheur.DepuisDossier(jRefus, "t"), new Choix { Mod = false }, s => { }, p => { }, CancellationToken.None).Faire(); }
            catch (IOException) { refusArchive = true; }
            Verifier(refusArchive && !File.Exists(Path.Combine(jRefus, "winhttp.dll")), "archive BepInEx non officielle refusée (empreinte)");
            Adresses.EmpreinteX64 = "";

            // 7. jeu inconnu (architecture illisible)
            string vide = Path.Combine(racine, "vide");
            Directory.CreateDirectory(vide);
            File.WriteAllBytes(Path.Combine(vide, "Among Us.exe"), new byte[100]);
            File.WriteAllText(Path.Combine(vide, "GameAssembly.dll"), "illisible");
            Verifier(Chercheur.DepuisDossier(vide, "t").X64 == null, "architecture inconnue");
            bool arret = false;
            try { new Installation(Chercheur.DepuisDossier(vide, "t"), new Choix(), s => { }, p => { }, CancellationToken.None).Faire(); }
            catch (InvalidOperationException) { arret = true; }
            Verifier(arret, "architecture inconnue : installation refusée");

            Console.WriteLine(_ok + " ok, " + _echecs + " ratés");
            Directory.Delete(racine, true);
            return _echecs == 0 ? 0 : 1;
        }
    }
}
