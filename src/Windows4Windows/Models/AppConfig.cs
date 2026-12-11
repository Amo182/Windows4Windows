using System;
using System.Collections.Generic;

namespace Windows4Windows.Models
{
    /// <summary>Tout ce qui est mémorisé entre deux lancements.</summary>
    public class AppConfig
    {
        public List<FenceConfig> Fences { get; set; } = new();

        public AppSettings Settings { get; set; } = new();

        /// <summary>Ancien mode (jusqu'à V0.7) : icônes Windows du bureau masquées. Réaffichées au démarrage.</summary>
        public bool HideDesktopIcons { get; set; }

        /// <summary>
        /// Options d'origine du bureau (organisation automatique, alignement sur la grille), mémorisées avant que l'app
        /// les désactive. Remises à la désinstallation.
        /// </summary>
        public uint? OriginalDesktopFlags { get; set; }

        /// <summary>
        /// Fichiers déplacés du bureau vers le dossier de rangement : chemin rangé → chemin d'origine sur le bureau.
        /// Sert à remettre chaque fichier à sa place quand il sort d'une zone.
        /// </summary>
        public Dictionary<string, string> OriginalLocations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Fichiers du bureau rangés dans une zone et rendus invisibles par l'app avec les attributs
        /// « Caché » + « Système » (fichier protégé). Leur chemin ne change pas.
        /// Seuls ceux-là sont rendus visibles à nouveau : on ne touche pas aux fichiers déjà cachés par l'utilisateur.
        /// </summary>
        public List<string> ProtectedByApp { get; set; } = new();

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

        /// <summary>Couleur propre à la zone (#RRGGBB), ou null pour la couleur par défaut du style.</summary>
        public string? AccentColor { get; set; }

        /// <summary>Zone repliée sur sa barre de titre (sa hauteur dépliée reste dans <see cref="Height"/>).</summary>
        public bool Collapsed { get; set; }

        /// <summary>Tri des icônes : Ajout (ordre de rangement), Nom, Type ou Date.</summary>
        public string SortBy { get; set; } = FenceSorts.Added;

        /// <summary>Zone « Bureau » qui recueille les icônes non rangées quand le bureau Windows est masqué.</summary>
        public bool IsCatchAll { get; set; }
    }

    /// <summary>Réglages du menu de configuration, communs à toutes les zones.</summary>
    public class AppSettings
    {
        /// <summary>Style visuel des zones : Classique, Acrylique, Minimaliste ou Cartes.</summary>
        public string Style { get; set; } = FenceStyles.Classic;

        /// <summary>Afficher le nombre d'icônes dans la barre de titre.</summary>
        public bool ShowCount { get; set; } = true;

        /// <summary>Couleur de fond des zones, au format #RRGGBB.</summary>
        public string Color { get; set; } = "#202020";

        /// <summary>Opacité du fond au repos (0 = invisible, 1 = opaque). Les icônes restent toujours nettes.</summary>
        public double Opacity { get; set; } = 0.6;

        /// <summary>Changer l'opacité quand la souris passe sur la zone.</summary>
        public bool HoverEnabled { get; set; } = true;

        /// <summary>Opacité du fond au survol.</summary>
        public double HoverOpacity { get; set; } = 0.9;

        /// <summary>Arrondi des coins, en pixels (0 = carré).</summary>
        public double CornerRadius { get; set; } = 6;

        /// <summary>Taille des zones calée sur la grille des icônes pendant le redimensionnement.</summary>
        public bool SnapToGrid { get; set; } = true;

        /// <summary>Alignement automatique des zones entre elles et sur les bords de l'écran.</summary>
        public bool SnapToEdges { get; set; } = true;

        /// <summary>Lancer Windows4Windows à l'ouverture de session.</summary>
        public bool StartWithWindows { get; set; }

        /// <summary>Vérifier au lancement (puis chaque jour) si une nouvelle version est publiée sur GitHub.</summary>
        public bool CheckForUpdates { get; set; } = true;

        /// <summary>Version que l'utilisateur a choisi d'ignorer (ex. : « V0.4.1 »).</summary>
        public string? SkippedVersion { get; set; }
    }

    /// <summary>Noms des styles visuels proposés dans la configuration.</summary>
    public static class FenceStyles
    {
        public const string Classic = "Classique";
        public const string Acrylic = "Acrylique";
        public const string Minimal = "Minimaliste";
        public const string Cards = "Cartes";

        public static readonly string[] All = { Classic, Acrylic, Minimal, Cards };
    }

    /// <summary>Tris possibles des icônes d'une zone.</summary>
    public static class FenceSorts
    {
        public const string Added = "Ajout";
        public const string Name = "Nom";
        public const string Type = "Type";
        public const string Date = "Date";
    }
}
