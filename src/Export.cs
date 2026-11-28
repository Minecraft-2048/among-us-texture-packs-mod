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
using Object = UnityEngine.Object;

namespace AmongUsPacks
{
    /// <summary>
    /// Outil pour refaire les objets d'une carte (avec une IA d'images, par exemple) : copie l'image d'origine de chaque
    /// sprite de la carte en cours, et des autres sprites des mêmes textures (étapes d'animation...), dans
    /// BepInEx/packs-de-textures/_originaux/&lt;carte&gt;/, avec la liste objets.txt. Seulement si le réglage
    /// ExportDesOriginaux est vrai : ces images appartiennent à Innersloth, elles servent à faire ses propres packs et ne
    /// doivent pas être partagées.
    /// </summary>
    internal static class Export
    {
        public static string Dossier => Path.Combine(Packs.Dossier, "_originaux");

        private sealed class Element
        {
            public Sprite S;
            public string Nom, Texture, Fichier, Premier;
            public int Objets, Affiches;
        }

        public static void Ecrire()
        {
            if (!Reglages.ExportDesOriginaux.Value)
            {
                string m = "Export des images d'origine désactivé (réglage ExportDesOriginaux).";
                PacksPlugin.Journal.LogInfo(m);
                Notification.Afficher(m);
                return;
            }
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

                // 3. noms de fichiers (sans doublons), puis lecture texture par texture
                var pris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Element e in parId.Values.OrderByDescending(x => x.Affiches).ThenByDescending(x => x.Objets))
                {
                    e.Nom = SansErreur(() => e.S.name);
                    e.Texture = SansErreur(() => Texture(e.S)?.name ?? "-");
                    string baseNom = Packs.NomDeFichier(e.Nom);
                    if (string.IsNullOrEmpty(baseNom)) baseNom = "sans-nom";
                    string f = baseNom;
                    for (int k = 2; pris.Contains(f); k++) f = baseNom + "~" + k;
                    pris.Add(f);
                    e.Fichier = f + ".png";
                }
                int ecrits = 0, sautes = 0;
                foreach (IGrouping<IntPtr, Element> groupe in parId.Values.GroupBy(e => Texture(e.S)?.Pointer ?? IntPtr.Zero))
                {
                    if (groupe.Key == IntPtr.Zero)
                    {
                        sautes += groupe.Count();
                        continue;
                    }
                    Texture2D t = Texture(groupe.First().S);
                    ecrits += EcrireTexture(t, groupe.ToList(), dossier, ref sautes);
                }

                // 4. la liste
                var sb = new StringBuilder();
                sb.AppendLine("# Images d'origine des objets de la carte « " + carte + " » (mod « Packs de textures », F3 + O).");
                sb.AppendLine("# Elles appartiennent à Innersloth : pour faire ses propres packs, pas pour être partagées.");
                sb.AppendLine("# Une image refaite se nomme comme le sprite (2e colonne) + .png, et garde ses proportions.");
                sb.AppendLine("# fichier\tsprite\ttaille (px)\ttexture\tobjets\taffichés\tpremier objet");
                foreach (Element e in parId.Values.Where(x => x.Fichier != null).OrderByDescending(x => x.Affiches).ThenBy(x => x.Nom, StringComparer.OrdinalIgnoreCase))
                {
                    Rect r = e.S.rect;
                    sb.Append(e.Fichier).Append('\t').Append(e.Nom).Append('\t')
                      .Append(MathF.Round(r.m_Width).ToString("0")).Append(" x ").Append(MathF.Round(r.m_Height).ToString("0")).Append('\t')
                      .Append(e.Texture).Append('\t').Append(e.Objets).Append('\t').Append(e.Affiches).Append('\t')
                      .Append(e.Premier ?? "-").AppendLine();
                }
                File.WriteAllText(Path.Combine(dossier, "objets.txt"), sb.ToString(), new UTF8Encoding(true));

                // 5. les formes : le jeu ne dessine que l'intérieur du polygone de chaque sprite ; le reste de son rectangle
                // peut contenir des morceaux des objets voisins de la planche (à ne pas redessiner)
                var fb = new StringBuilder();
                fb.AppendLine("# Forme de chaque sprite (seul l'intérieur des triangles est dessiné), en pixels de son image, 0,0 = coin bas gauche.");
                fb.AppendLine("# fichier\tlargeur hauteur\tsommets x,y ...\ttriangles (3 indices de sommets par triangle)");
                foreach (Element e in parId.Values.Where(x => x.Fichier != null).OrderBy(x => x.Fichier, StringComparer.OrdinalIgnoreCase))
                {
                    string ligne = LigneDeForme(e);
                    if (ligne != null) fb.AppendLine(ligne);
                }
                File.WriteAllText(Path.Combine(dossier, "formes.txt"), fb.ToString(), new UTF8Encoding(true));
                string msg = $"Images d'origine de « {carte} » : {ecrits} copiées" + (sautes > 0 ? $" ({sautes} impossibles à lire)" : "");
                PacksPlugin.Journal.LogInfo($"{msg}, dans {Path.Combine(Packs.DossierReel, "_originaux", Packs.NomDeFichier(carte))} ({chrono.Elapsed.TotalMilliseconds:0} ms).");
                Notification.Afficher(msg);
            }
            catch (Exception e) { PacksPlugin.Journal.LogWarning("Export des images d'origine impossible : " + e); }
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
