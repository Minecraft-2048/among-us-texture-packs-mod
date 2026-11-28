using System;
using System.Globalization;
using System.IO;
using BepInEx;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AmongUsPacks
{
    /// <summary>
    /// Commandes de vérification d'un pack sans clavier ni écran (fichier BepInEx/packs-commandes.txt) : un outil peut aller
    /// dans une salle de l'Entraînement et photographier la vue 2D, le jeu derrière les autres fenêtres.
    /// </summary>
    internal static class Essais
    {
        public static string DossierPhotos => Path.Combine(Paths.BepInExRootPath, "packs-photos");

        /// <summary>« photo nom » : la vue 2D (caméra principale, interface du jeu comprise) en JPG 1280 x 720.</summary>
        public static string Photo(string[] w)
        {
            Camera cam = Camera.main;
            if (cam == null) return "refusé : pas de caméra";
            string nom = w.Length > 1 ? string.Concat(w[1].Split(Path.GetInvalidFileNameChars())) : "photo";
            if (nom.Length == 0) nom = "photo";
            const int L = 1280, H = 720;
            RenderTexture rt = RenderTexture.GetTemporary(L, H, 24, RenderTextureFormat.ARGB32);
            RenderTexture cibleAvant = cam.targetTexture, actifAvant = RenderTexture.active;
            Texture2D tex = null;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex = new Texture2D(L, H, TextureFormat.RGB24, false);
                Rect zone = default;
                zone.m_Width = L;
                zone.m_Height = H;
                tex.ReadPixels(zone, 0, 0, false);
                tex.Apply(false, false);
                var jpg = ImageConversion.EncodeToJPG(tex, 85);
                var octets = new byte[jpg.Length];
                for (int i = 0; i < octets.Length; i++) octets[i] = jpg[i];
                Directory.CreateDirectory(DossierPhotos);
                string f = Path.Combine(DossierPhotos, nom + ".jpg");
                File.WriteAllBytes(f, octets);
                return "ok " + f;
            }
            finally
            {
                cam.targetTexture = cibleAvant;
                RenderTexture.active = actifAvant;
                RenderTexture.ReleaseTemporary(rt);
                if (tex is not null) Object.Destroy(tex);
            }
        }

        /// <summary>
        /// « aller Salle [dx dy] » (centre de la salle, nom de SystemTypes : Reactor, Nav, Storage, Comms...) ou « aller x y » :
        /// déplace le joueur, dans l'Entraînement seulement.
        /// </summary>
        public static string Aller(string[] w)
        {
            if (!TutorialManager.InstanceExists) return "refusé hors de l'Entraînement";
            PlayerControl p = PlayerControl.LocalPlayer;
            if (p == null || w.Length < 2) return "refusé";
            var inv = CultureInfo.InvariantCulture;
            const NumberStyles F = NumberStyles.Float;
            float x, y;
            int suite;
            if (w.Length >= 3 && float.TryParse(w[1], F, inv, out x) && float.TryParse(w[2], F, inv, out y)) suite = 3;
            else
            {
                if (!Enum.TryParse(w[1], true, out SystemTypes salle)) return "salle inconnue";
                ShipStatus ship = ShipStatus.Instance;
                if (ship == null) return "pas de carte";
                PlainShipRoom trouvee = null;
                foreach (PlainShipRoom r in ship.AllRooms)
                    if (r != null && r.RoomId == salle && r.roomArea != null) { trouvee = r; break; }
                if (trouvee == null) return "salle absente de cette carte";
                Vector3 c = trouvee.roomArea.bounds.center;
                x = c.x;
                y = c.y;
                suite = 2;
            }
            if (w.Length >= suite + 2 && float.TryParse(w[suite], F, inv, out float dx) && float.TryParse(w[suite + 1], F, inv, out float dy))
            {
                x += dx;
                y += dy;
            }
            Vector2 v = default;
            v.x = x;
            v.y = y;
            p.NetTransform.SnapTo(v);
            return string.Format(inv, "ok {0:0.00} {1:0.00}", x, y);
        }
    }
}
