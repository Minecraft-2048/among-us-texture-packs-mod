using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AmongUsPacks
{
    /// <summary>
    /// Les sprites dont le rectangle, dans leur texture, empiète sur celui d'un autre sprite de la même texture.
    /// Dans les planches des cartes, le rectangle d'un objet contient des morceaux de ses voisins, que le jeu ne dessine
    /// jamais (il ne remplit que le polygone de l'objet) : une image de pack refaite d'après ce rectangle les contient
    /// aussi, et doit donc être découpée à la forme de l'original. Une icône seule dans son rectangle (boutons Utiliser,
    /// Signaler, Tuer...) garde au contraire toute l'image du pack, même si sa silhouette n'est pas celle de l'original.
    /// </summary>
    internal static class Voisins
    {
        private struct Zone
        {
            public float X, Y, L, H;
        }

        // texture (identifiant Unity) -> rectangles de ses sprites dans cette texture
        private static readonly Dictionary<int, List<Zone>> _parTexture = new Dictionary<int, List<Zone>>();

        /// <summary>Le rectangle de ce sprite dans sa texture empiète-t-il sur celui d'un autre sprite de cette texture ?</summary>
        public static bool Chevauche(Sprite s)
        {
            Texture2D t;
            try { t = s.texture; }
            catch { return false; }
            if (t is null || !ZoneDe(s, out Zone z)) return false;
            int tid = t.GetInstanceID();
            if (!_parTexture.TryGetValue(tid, out List<Zone> l))
            {
                Indexer(); // texture chargée depuis la dernière lecture : on relit tous les sprites chargés
                if (!_parTexture.TryGetValue(tid, out l)) return false;
            }
            foreach (Zone b in l)
            {
                if (b.X == z.X && b.Y == z.Y && b.L == z.L && b.H == z.H) continue; // lui-même, ou une copie de la même image
                float dx = MathF.Min(z.X + z.L, b.X + b.L) - MathF.Max(z.X, b.X);
                float dy = MathF.Min(z.Y + z.H, b.Y + b.H) - MathF.Max(z.Y, b.Y);
                if (dx > 1f && dy > 1f) return true; // plus qu'un bord commun
            }
            return false;
        }

        /// <summary>Nouvelle scène ou packs rechargés : les textures chargées ont pu changer.</summary>
        public static void Oublier() => _parTexture.Clear();

        private static bool _echecSignale;

        private static void Indexer()
        {
            var chrono = Stopwatch.StartNew();
            _parTexture.Clear();
            Il2CppReferenceArray<Sprite> sprites;
            try
            {
                Il2CppReferenceArray<Object> tous = Resources.FindObjectsOfTypeAll(Il2CppType.Of<Sprite>());
                if (tous is null) return;
                sprites = new Il2CppReferenceArray<Sprite>(tous.Pointer);
            }
            catch (Exception e)
            {
                // sans la liste, aucun sprite n'est découpé : images entières, comme avec FormeDOrigine = false
                if (!_echecSignale)
                {
                    _echecSignale = true;
                    PacksPlugin.Journal.LogWarning("Sprites chargés illisibles, images de pack affichées entières : " + e.Message);
                }
                return;
            }
            int n = sprites.Length, lus = 0;
            for (int i = 0; i < n; i++)
            {
                try
                {
                    Sprite s = sprites[i];
                    if (s is null || Remplaceur.EstANous(s.GetInstanceID())) continue;
                    Texture2D t = s.texture;
                    if (t is null || !ZoneDe(s, out Zone z)) continue;
                    int tid = t.GetInstanceID();
                    if (!_parTexture.TryGetValue(tid, out List<Zone> l)) _parTexture[tid] = l = new List<Zone>();
                    l.Add(z);
                    lus++;
                }
                catch { /* sprite détruit, ou sans texture */ }
            }
            double ms = chrono.Elapsed.TotalMilliseconds;
            if (Reglages.JournalDetaille.Value || ms > 100)
                PacksPlugin.Journal.LogInfo($"Rectangles de {lus} sprites dans {_parTexture.Count} textures lus ({ms:0} ms), " +
                                            "pour savoir quels sprites découper à la forme d'origine.");
        }

        /// <summary>Rectangle du sprite dans sa texture (dans l'atlas pour un sprite rangé dans un atlas).</summary>
        private static bool ZoneDe(Sprite s, out Zone z)
        {
            z = default;
            try
            {
                Rect r = s.packed ? s.textureRect : s.rect; // textureRect lève une exception pour un sprite « tight » d'un atlas
                z.X = r.m_XMin;
                z.Y = r.m_YMin;
                z.L = r.m_Width;
                z.H = r.m_Height;
                return z.L > 0f && z.H > 0f;
            }
            catch { return false; }
        }
    }
}
