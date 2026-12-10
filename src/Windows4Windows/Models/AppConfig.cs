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
        /// Fichiers du bureau que l'app a marqués « cachés » parce qu'ils sont rangés dans une zone.
        /// Seuls ceux-là sont rendus visibles à nouveau (on ne touche pas aux fichiers déjà cachés par l'utilisateur).
        /// </summary>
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
