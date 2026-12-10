using System;
using System.Collections.Generic;

namespace Windows4Windows.Models
{
    /// <summary>Tout ce qui est mémorisé entre deux lancements.</summary>
    public class AppConfig
    {
        public List<FenceConfig> Fences { get; set; } = new();

        /// <summary>Masquer les icônes Windows du bureau (elles restent visibles dans les zones).</summary>
        public bool HideDesktopIcons { get; set; }

        /// <summary>
        /// Fichiers déplacés du bureau vers le dossier de rangement : chemin rangé → chemin d'origine sur le bureau.
        /// Sert à remettre chaque fichier à sa place quand il sort d'une zone.
        /// </summary>
        public Dictionary<string, string> OriginalLocations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Ancien mécanisme (V0.2.2, attribut « Caché ») : fichiers à rendre visibles au démarrage.</summary>
        public List<string> HiddenByApp { get; set; } = new();
    }

    public class FenceConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; } = "Nouvelle zone";
        public double Left { get; set; } = 80;
        public double Top { get; set; } = 80;
        public double Width { get; set; } = 320;
        public double Height { get; set; } = 220;

        /// <summary>Chemins complets des fichiers et dossiers rangés dans la zone.</summary>
        public List<string> Items { get; set; } = new();

        /// <summary>Zone « Bureau » qui recueille les icônes non rangées quand le bureau Windows est masqué.</summary>
        public bool IsCatchAll { get; set; }
    }
}
