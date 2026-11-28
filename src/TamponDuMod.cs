using System;
using UnityEngine;

namespace AmongUsPacks
{
    /// <summary>
    /// Le « tampon » des mods qu'exigent les règles d'Innersloth pour les mods d'Among Us
    /// (https://www.innersloth.com/among-us-mod-policy/) : le jeu l'affiche lui-même en haut à droite, pendant toute la
    /// partie, une fois que ModManager.ShowModStamp() a été appelé. Appelé chaque seconde dès que le ModManager existe
    /// (créé à l'écran de démarrage), pour qu'il reste affiché même si le jeu recrée le ModManager.
    /// </summary>
    internal static class TamponDuMod
    {
        private static float _prochain;
        private static bool _signale, _echecSignale;

        public static void Tick()
        {
            if (Time.unscaledTime < _prochain) return;
            _prochain = Time.unscaledTime + 1f;
            try
            {
                // InstanceExists d'abord : Instance créerait un ModManager vide s'il n'y en a pas encore
                if (!DestroyableSingleton<ModManager>.InstanceExists) return;
                ModManager m = DestroyableSingleton<ModManager>.Instance;
                if (m is null) return;
                m.ShowModStamp();
                if (!_signale)
                {
                    _signale = true;
                    PacksPlugin.Journal.LogInfo("Tampon des mods d'Among Us affiché en haut à droite (exigé par les règles d'Innersloth).");
                }
            }
            catch (Exception e)
            {
                if (!_echecSignale)
                {
                    _echecSignale = true;
                    PacksPlugin.Journal.LogWarning("Tampon des mods impossible à afficher : " + e.Message);
                }
            }
        }
    }
}
