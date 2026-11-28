using System;
using UnityEngine;

namespace AmongUsPacks
{
    /// <summary>
    /// Pose un motif (image répétée) sur la forme d'un sprite d'origine. Calcul pur sur des tableaux de pixels, rangées de
    /// bas en haut. Le contour et la transparence de l'original sont gardés ; selon le mode :
    ///  - Teinter : les couleurs du motif, éclaircies ou assombries comme l'original (ses ombres et ses traits restent) ;
    ///  - Remplacer : le motif seul ;
    ///  - Multiplier : original x motif (un motif gris ne change que la lumière : les joueurs restent coloriables).
    /// </summary>
    internal static class Poseur
    {
        /// <param name="o">pixels de l'original (zone zw x zh de sa texture)</param>
        /// <param name="ox">place de cette zone dans le sprite entier (w x h), pour un sprite rogné dans un atlas</param>
        /// <param name="p">pixels du motif (mw x mh), répété en partant du coin bas gauche du sprite</param>
        /// <param name="force">0..1 : part du résultat dans le mélange avec l'original</param>
        /// <param name="echelle">taille d'un pixel du motif, en pixels du sprite</param>
        public static Color32[] Poser(Color32[] o, int zw, int zh, int ox, int oy, int w, int h,
                                      Color32[] p, int mw, int mh, ModeMotif mode, float force, float echelle)
        {
            var res = new Color32[w * h]; // transparent
            float lmoy = 128f;
            if (mode == ModeMotif.Teinter)
            {
                // lumière moyenne de l'original (pondérée par l'opacité) : le motif garde sa propre clarté en moyenne
                double somme = 0, poids = 0;
                for (int i = 0; i < o.Length; i++)
                {
                    Color32 c = o[i];
                    if (c.a < 8) continue;
                    somme += Lum(c) * c.a;
                    poids += c.a;
                }
                if (poids > 0) lmoy = (float)(somme / poids);
                if (lmoy < 4f) lmoy = 4f;
            }
            float inv = 1f / Math.Max(0.01f, echelle);
            for (int y = 0; y < zh; y++)
            {
                int ty = y + oy;
                if (ty < 0 || ty >= h) continue;
                int rangMotif = Mod((int)MathF.Floor(ty * inv), mh) * mw;
                for (int x = 0; x < zw; x++)
                {
                    int tx = x + ox;
                    if (tx < 0 || tx >= w) continue;
                    Color32 c = o[y * zw + x];
                    if (c.a == 0) continue;
                    Color32 q = p[rangMotif + Mod((int)MathF.Floor(tx * inv), mw)];
                    float r, g, b, a = c.a;
                    switch (mode)
                    {
                        case ModeMotif.Remplacer:
                            r = q.r;
                            g = q.g;
                            b = q.b;
                            a = c.a * q.a / 255f;
                            break;
                        case ModeMotif.Multiplier:
                            r = c.r * q.r / 255f;
                            g = c.g * q.g / 255f;
                            b = c.b * q.b / 255f;
                            break;
                        default:
                            float k = Math.Min(2.2f, Lum(c) / lmoy);
                            r = q.r * k;
                            g = q.g * k;
                            b = q.b * k;
                            break;
                    }
                    if (force < 1f)
                    {
                        r = c.r + (r - c.r) * force;
                        g = c.g + (g - c.g) * force;
                        b = c.b + (b - c.b) * force;
                        a = c.a + (a - c.a) * force;
                    }
                    Color32 v = default;
                    v.r = Octet(r);
                    v.g = Octet(g);
                    v.b = Octet(b);
                    v.a = Octet(a);
                    res[ty * w + tx] = v;
                }
            }
            return res;
        }

        private static float Lum(Color32 c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

        private static int Mod(int v, int m)
        {
            int r = v % m;
            return r < 0 ? r + m : r;
        }

        private static byte Octet(float v) => v <= 0f ? (byte)0 : v >= 255f ? (byte)255 : (byte)(v + 0.5f);
    }
}
