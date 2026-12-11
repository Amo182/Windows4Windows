using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Windows4Windows.Models;

namespace Windows4Windows.Services
{
    /// <summary>
    /// Chef d'orchestre, à la manière de Fences : les fichiers restent sur le bureau, visibles et à leur chemin.
    /// Une zone est un fond dessiné derrière les icônes, avec une barre de titre ; les vraies icônes de Windows
    /// qui lui appartiennent sont alignées à l'intérieur.
    ///
    /// Glisser une icône du bureau dans une zone l'y range ; la glisser hors de la zone l'en sort.
    /// Déplacer ou élargir une zone déplace ses icônes avec elle.
    ///
    /// Les anciennes versions cachaient les fichiers (attributs Caché + Système) ou les déplaçaient dans AppData :
    /// au lancement, tout est remis visible et à sa place.
    /// </summary>
    public class FenceManager
    {
        private const string UserAction = "user";
        private const string Background = "background";

        /// <summary>Marge intérieure d'une zone autour des icônes, en unités WPF.</summary>
        private const double PaddingDip = 6;

        private readonly AppConfig _config;
        private readonly List<FenceWindow> _windows = new();
        private readonly DispatcherTimer _saveTimer;
        private readonly DispatcherTimer _tick;
        private readonly DispatcherTimer _scanTimer;
        private readonly List<FileSystemWatcher> _watchers = new();
        private readonly DesktopView _view = new();

        /// <summary>Dernière position connue de chaque icône du bureau (repère de la fenêtre des icônes).</summary>
        private readonly Dictionary<string, NativeMethods.POINT> _lastPos = new(StringComparer.OrdinalIgnoreCase);

        private string _pendingScan = Background;
        private bool _stopping;
        private bool _desktopReady;
        private bool _desktopErrorLogged;
        private IntPtr _iconsWindow;
        private DesktopLayer.Target _layer;
        private NativeMethods.POINT _spacing = new(75, 100);
        private bool _mouseWasDown;
        private int _tickCount;
        private DateTime _lastDragLayout;
        private DateTime _ignoreDropsUntil;

        public FenceManager()
        {
            _config = ConfigStore.Load();
            _config.OriginalLocations = new Dictionary<string, string>(_config.OriginalLocations,
                StringComparer.OrdinalIgnoreCase);
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _saveTimer.Tick += (_, _) =>
            {
                _saveTimer.Stop();
                SaveNow();
            };
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _tick.Tick += (_, _) => OnTick();
            _scanTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _scanTimer.Tick += (_, _) =>
            {
                _scanTimer.Stop();
                var reason = DateTime.UtcNow < _ignoreDropsUntil ? Background : _pendingScan;
                _pendingScan = Background;
                Scan(reason);
            };
        }

        public AppSettings Settings => _config.Settings;

        private SettingsWindow? _settingsWindow;

        /// <summary>Ouvre le menu de configuration (une seule fenêtre à la fois).</summary>
        public void OpenSettings()
        {
            if (_settingsWindow == null)
            {
                _settingsWindow = new SettingsWindow(this);
                _settingsWindow.Closed += (_, _) => _settingsWindow = null;
                _settingsWindow.Show();
            }
            _settingsWindow.Activate();
        }

        /// <summary>Applique les réglages à toutes les zones et les enregistre.</summary>
        public void ApplySettings()
        {
            foreach (var window in _windows)
            {
                window.ApplySettings(_config.Settings);
            }
            StartupRegistration.Apply(_config.Settings.StartWithWindows);
            RequestSave();
        }

        /// <summary>Change la couleur propre à une zone (null = couleur par défaut du style).</summary>
        public void SetFenceColor(FenceConfig fence, string? color)
        {
            fence.AccentColor = color;
            WindowFor(fence)?.ApplySettings(_config.Settings);
            RequestSave();
        }

        /// <summary>Position et taille des autres zones, pour l'aimantation.</summary>
        public IEnumerable<Rect> OtherFenceBounds(FenceWindow self) =>
            _windows.Where(w => w != self && w.IsVisible).Select(w => w.BoundsDip).ToList();

        // --- Démarrage et arrêt ---

        public void Start()
        {
            MigrateFromHiddenFiles();

            foreach (var fence in _config.Fences)
            {
                // Plus de zone « Bureau » ni de zone repliée : ce sont désormais des zones ordinaires.
                fence.IsCatchAll = false;
                fence.Collapsed = false;
                // Oublier les fichiers qui n'existent plus (supprimés pendant que l'app était fermée).
                fence.Items.RemoveAll(k => IsFileKey(k) && !DesktopIcons.Exists(k));
            }
            if (_config.Fences.Count == 0)
            {
                _config.Fences.Add(new FenceConfig { Title = "Ma zone" });
            }

            ConnectDesktop();
            foreach (var fence in _config.Fences.ToList())
            {
                OpenWindow(fence);
            }

            // L'installateur peut avoir activé le lancement automatique : on reprend son choix.
            if (StartupRegistration.IsEnabled())
            {
                _config.Settings.StartWithWindows = true;
            }
            StartupRegistration.Apply(_config.Settings.StartWithWindows);
            WatchDesktop();
            _tick.Start();
            var diagnostic = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            diagnostic.Tick += (_, _) =>
            {
                diagnostic.Stop();
                WriteDiagnostics();
            };
            diagnostic.Start();
            // Premier placement des icônes une fois les zones affichées.
            Application.Current.Dispatcher.BeginInvoke(new Action(() => Scan(Background)), DispatcherPriority.ApplicationIdle);
            RequestSave();
        }

        public void Stop()
        {
            _stopping = true;
            _tick.Stop();
            _scanTimer.Stop();
            _saveTimer.Dispatcher.BeginInvoke(new Action(_saveTimer.Stop));
            foreach (var watcher in _watchers)
            {
                watcher.Dispose();
            }
            SaveNow();
            foreach (var window in _windows)
            {
                window.AllowClose = true;
                window.Backdrop?.Dispose();
                window.Backdrop = null;
            }
        }

        /// <summary>
        /// Se connecte aux icônes du bureau : désactive l'organisation automatique et l'alignement sur la grille
        /// (sinon Windows replacerait les icônes rangées), et trouve le calque derrière les icônes.
        /// </summary>
        private void ConnectDesktop()
        {
            const uint mask = DesktopView.FWF_AUTOARRANGE | DesktopView.FWF_SNAPTOGRID;
            try
            {
                _iconsWindow = DesktopLayer.FindIconsWindow();
                var spacing = _view.Spacing();
                if (spacing.X > 0 && spacing.Y > 0)
                {
                    _spacing = spacing;
                }
                var flags = _view.GetFolderFlags();
                _config.OriginalDesktopFlags ??= flags & mask;
                if ((flags & mask) != 0)
                {
                    _view.SetFolderFlags(mask, 0);
                    Log.Info("Organisation automatique et alignement des icônes du bureau désactivés");
                }
                _layer = DesktopLayer.FindLayerBehindIcons();
                if (_layer.Parent == IntPtr.Zero)
                {
                    Log.Error("Calque derrière les icônes introuvable : fond des zones affiché par-dessus les icônes");
                }
                _desktopReady = _iconsWindow != IntPtr.Zero;
                _desktopErrorLogged = false;
                _lastPos.Clear();
            }
            catch (Exception ex)
            {
                _desktopReady = false;
                if (!_desktopErrorLogged)
                {
                    Log.Error("Connexion aux icônes du bureau impossible", ex);
                    _desktopErrorLogged = true;
                }
            }
        }

        /// <summary>L'Explorateur a redémarré : on se reconnecte et on recrée les fonds des zones.</summary>
        private void ReconnectDesktop()
        {
            Log.Info("Bureau Windows rechargé : reconnexion");
            _view.Reset();
            ConnectDesktop();
            foreach (var window in _windows)
            {
                window.Backdrop?.Dispose();
                window.Backdrop = CreateBackdrop();
                window.ApplySettings(_config.Settings);
            }
            Scan(Background);
        }

        private void WriteDiagnostics() =>
            DesktopDiagnostics.Write(
                _windows.Select(w => (w.Config.Title, w.Backdrop?.Handle ?? IntPtr.Zero, w.BoundsPx)).ToList(),
                _spacing, _iconsWindow);

        // --- Migration depuis les anciennes versions (fichiers cachés ou déplacés) ---

        private void MigrateFromHiddenFiles()
        {
            // V0.2.2 : attribut « Caché ».
            foreach (var path in _config.HiddenByApp.Where(DesktopIcons.Exists))
            {
                DesktopIcons.SetHidden(path, false);
            }
            _config.HiddenByApp.Clear();

            // V0.2.3 à V0.4.1 : fichiers déplacés dans AppData.
            foreach (var fence in _config.Fences)
            {
                for (var i = 0; i < fence.Items.Count; i++)
                {
                    if (ItemStorage.IsStored(fence.Items[i]))
                    {
                        fence.Items[i] = RestoreToDesktop(fence.Items[i]) ?? fence.Items[i];
                    }
                }
                ItemStorage.DeleteFolderIfEmpty(ItemStorage.FolderFor(fence.Id));
            }
            ItemStorage.DeleteFolderIfEmpty(ItemStorage.Root);

            // V0.4.2 à V0.7 : attributs Caché + Système.
            var count = 0;
            foreach (var path in _config.ProtectedByApp.ToList())
            {
                if (!DesktopIcons.Exists(path) || !DesktopIcons.IsOnDesktop(path) || DesktopIcons.SetProtected(path, false))
                {
                    _config.ProtectedByApp.Remove(path);
                    count++;
                }
                else
                {
                    Log.Error($"Impossible de rendre visible {path}");
                }
            }
            if (count > 0)
            {
                Log.Info($"Migration : {count} fichier(s) rendus visibles sur le bureau");
            }

            // Ancien mode « bureau masqué » : on réaffiche les icônes Windows.
            if (_config.HideDesktopIcons)
            {
                DesktopIcons.SetWindowsIconsVisible(true);
                _config.HideDesktopIcons = false;
            }
        }

        /// <summary>Remet un fichier rangé dans AppData sur le bureau. Renvoie son nouveau chemin, ou null en cas d'échec.</summary>
        private string? RestoreToDesktop(string storedPath)
        {
            if (!ItemStorage.IsStored(storedPath) || !DesktopIcons.Exists(storedPath))
            {
                return null;
            }
            var userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var original = _config.OriginalLocations.TryGetValue(storedPath, out var o)
                ? o
                : Path.Combine(userDesktop, Path.GetFileName(storedPath));
            var folder = Path.GetDirectoryName(original) ?? userDesktop;
            var destination = ItemStorage.FreePath(folder, Path.GetFileName(original), Directory.Exists(storedPath));
            if (!ItemStorage.TryMove(storedPath, destination))
            {
                return null;
            }
            _config.OriginalLocations.Remove(storedPath);
            return destination;
        }

        /// <summary>
        /// Éléments du Bureau invisibles (Caché + Système), par exemple laissés par une ancienne version.
        /// desktop.ini et thumbs.db sont ignorés.
        /// </summary>
        public List<string> FindInvisibleDesktopItems()
        {
            var result = new List<string>();
            foreach (var folder in DesktopIcons.DesktopFolders().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                {
                    continue;
                }
                foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
                {
                    var name = Path.GetFileName(entry);
                    if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    try
                    {
                        const FileAttributes flags = FileAttributes.Hidden | FileAttributes.System;
                        if ((File.GetAttributes(entry) & flags) == flags)
                        {
                            result.Add(entry);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"Lecture des attributs impossible : {entry}", ex);
                    }
                }
            }
            return result;
        }

        /// <summary>Rend visibles les éléments donnés. Renvoie le nombre d'éléments réparés.</summary>
        public int RepairInvisibleItems(IEnumerable<string> paths)
        {
            var count = 0;
            foreach (var path in paths)
            {
                if (DesktopIcons.IsOnDesktop(path) && DesktopIcons.SetProtected(path, false))
                {
                    _config.ProtectedByApp.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
                    count++;
                }
            }
            Log.Info($"Réparation : {count} élément(s) rendus visibles");
            RequestSave();
            return count;
        }

        /// <summary>
        /// Appelé par le désinstallateur : rend visibles les fichiers des anciennes versions, réaffiche les icônes,
        /// remet les options d'origine du bureau et retire le lancement automatique.
        /// </summary>
        public static void RestoreForUninstall()
        {
            var manager = new FenceManager { _stopping = true };
            manager.MigrateFromHiddenFiles();
            if (manager._config.OriginalDesktopFlags is uint original)
            {
                try
                {
                    manager._view.SetFolderFlags(DesktopView.FWF_AUTOARRANGE | DesktopView.FWF_SNAPTOGRID, original);
                    manager._config.OriginalDesktopFlags = null;
                }
                catch (Exception ex)
                {
                    Log.Error("Options du bureau non rétablies", ex);
                }
            }
            StartupRegistration.Apply(false);
            manager.SaveNow();
        }

        // --- Zones ---

        public void CreateFence()
        {
            var offset = 30 * (_config.Fences.Count % 10);
            var fence = new FenceConfig
            {
                Title = $"Zone {_config.Fences.Count + 1}",
                Left = 80 + offset,
                Top = 80 + offset
            };
            _config.Fences.Add(fence);
            var window = OpenWindow(fence);
            Layout(window);
            RequestSave();
        }

        /// <summary>Supprime une zone. Ses icônes restent sur le bureau, à leur place.</summary>
        public void DeleteFence(FenceConfig fence)
        {
            _config.Fences.Remove(fence);
            var window = WindowFor(fence);
            if (window != null)
            {
                _windows.Remove(window);
                window.Backdrop?.Dispose();
                window.Backdrop = null;
                window.AllowClose = true;
                window.Close();
            }
            RequestSave();
        }

        /// <summary>Sort toutes les icônes de la zone (elles restent où elles sont, mais ne suivent plus la zone).</summary>
        public void ReleaseItems(FenceConfig fence)
        {
            fence.Items.Clear();
            var window = WindowFor(fence);
            if (window != null)
            {
                Layout(window);
            }
            RequestSave();
        }

        public void SetSort(FenceConfig fence, string sort)
        {
            fence.SortBy = sort;
            var window = WindowFor(fence);
            if (window != null)
            {
                Layout(window);
            }
            RequestSave();
        }

        private FenceWindow OpenWindow(FenceConfig fence)
        {
            var window = new FenceWindow(fence, this) { Backdrop = CreateBackdrop() };
            _windows.Add(window);
            window.Show();
            window.ApplySettings(_config.Settings);
            PlaceBackdrop(window);
            return window;
        }

        private ZoneBackdrop? CreateBackdrop()
        {
            try
            {
                return new ZoneBackdrop(_layer);
            }
            catch (Exception ex)
            {
                Log.Error("Fond de zone derrière les icônes impossible, affichage par-dessus", ex);
                try
                {
                    return new ZoneBackdrop(default);
                }
                catch (Exception inner)
                {
                    Log.Error("Fond de zone impossible", inner);
                    return null;
                }
            }
        }

        private FenceWindow? WindowFor(FenceConfig fence) => _windows.FirstOrDefault(w => w.Config == fence);

        /// <summary>La zone a bougé ou changé de largeur : son fond et ses icônes suivent.</summary>
        public void OnZoneMoved(FenceWindow window, bool dragging)
        {
            if (_stopping || !_windows.Contains(window))
            {
                return;
            }
            PlaceBackdrop(window);
            // Pendant le déplacement, on limite la fréquence pour rester fluide.
            if (!dragging || DateTime.UtcNow - _lastDragLayout > TimeSpan.FromMilliseconds(90))
            {
                _lastDragLayout = DateTime.UtcNow;
                Layout(window, !dragging);
            }
            RequestSave();
        }

        /// <summary>Fin du déplacement d'une zone par sa barre de titre.</summary>
        public void OnZoneDragEnded(FenceWindow window)
        {
            OnZoneMoved(window, false);
            // Fin du déplacement : le relâchement du bouton ne doit pas être pris pour un dépôt d'icône,
            // et on replace encore les icônes un peu plus tard au cas où l'Explorateur aurait pris du retard.
            _ignoreDropsUntil = DateTime.UtcNow.AddSeconds(1);
            foreach (var delay in new[] { 250, 900 })
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delay) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    if (_windows.Contains(window))
                    {
                        Layout(window, true);
                    }
                };
                timer.Start();
            }
        }

        /// <summary>Largeur de zone (pixels) calée sur un nombre entier de colonnes d'icônes.</summary>
        public int SnapWidthPx(FenceWindow window, int widthPx)
        {
            var pad = PaddingPx(window);
            var columns = Math.Max(1, (int)Math.Round((widthPx - 2.0 * pad) / _spacing.X));
            return columns * _spacing.X + 2 * pad;
        }

        private static int PaddingPx(FenceWindow window) => (int)Math.Round(PaddingDip * window.Scale);

        private static int TitlePx(FenceWindow window) => (int)Math.Round(FenceWindow.TitleHeight * window.Scale);

        private void PlaceBackdrop(FenceWindow window)
        {
            var r = window.BoundsPx;
            window.Backdrop?.Place(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        // --- Placement des icônes dans les zones ---

        /// <summary>Icônes de la zone dans l'ordre d'affichage (tri choisi ; dossiers d'abord pour nom, type, date).</summary>
        private List<string> OrderedItems(FenceConfig fence)
        {
            var present = fence.Items.Where(k => _lastPos.ContainsKey(k)).ToList();
            if (fence.SortBy == FenceSorts.Added || string.IsNullOrEmpty(fence.SortBy))
            {
                return present;
            }
            var infos = present.Select(k => new ItemInfo(k)).ToList();
            infos.Sort((a, b) =>
            {
                if (a.IsFolder != b.IsFolder)
                {
                    return a.IsFolder ? -1 : 1;
                }
                var result = fence.SortBy switch
                {
                    FenceSorts.Type => string.Compare(a.Extension, b.Extension, StringComparison.OrdinalIgnoreCase),
                    FenceSorts.Date => b.Modified.CompareTo(a.Modified),
                    _ => 0
                };
                return result != 0 ? result : NativeMethods.StrCmpLogicalW(a.Name, b.Name);
            });
            return infos.Select(i => i.Key).ToList();
        }

        private sealed class ItemInfo
        {
            public ItemInfo(string key)
            {
                Key = key;
                Name = ShellIcons.GetDisplayName(key);
                IsFolder = Directory.Exists(key);
                Extension = IsFolder || !IsFileKey(key) ? string.Empty : Path.GetExtension(key);
                try
                {
                    Modified = IsFolder ? Directory.GetLastWriteTime(key) : IsFileKey(key) ? File.GetLastWriteTime(key) : DateTime.MinValue;
                }
                catch (Exception)
                {
                    Modified = DateTime.MinValue;
                }
            }

            public string Key { get; }
            public string Name { get; }
            public bool IsFolder { get; }
            public string Extension { get; }
            public DateTime Modified { get; }
        }

        /// <summary>Clé d'un vrai fichier ou dossier (et non d'un élément virtuel comme la Corbeille, « ::{GUID} »).</summary>
        private static bool IsFileKey(string key) => !key.StartsWith("::", StringComparison.Ordinal);

        /// <summary>Origine de la fenêtre des icônes à l'écran (les positions d'icônes sont relatives à elle).</summary>
        private NativeMethods.POINT IconsOrigin()
        {
            var origin = new NativeMethods.POINT(0, 0);
            if (_iconsWindow != IntPtr.Zero)
            {
                NativeMethods.ClientToScreen(_iconsWindow, ref origin);
            }
            return origin;
        }

        /// <summary>Grille d'une zone : première case (pixels écran) et nombre de colonnes.</summary>
        private (int Left, int Top, int Columns) Grid(FenceWindow window)
        {
            var r = window.BoundsPx;
            var pad = PaddingPx(window);
            var inner = r.Right - r.Left - 2 * pad;
            var columns = Math.Max(1, inner / _spacing.X);
            var left = r.Left + pad + Math.Max(0, (inner - columns * _spacing.X) / 2);
            return (left, r.Top + TitlePx(window) + pad, columns);
        }

        /// <summary>Aligne les icônes de la zone et ajuste sa hauteur à leur nombre.</summary>
        private void Layout(FenceWindow window, bool force = false)
        {
            var items = OrderedItems(window.Config);
            var grid = Grid(window);
            var rows = Math.Max(1, (items.Count + grid.Columns - 1) / grid.Columns);
            window.BodyHeightPx = rows * _spacing.Y + 2 * PaddingPx(window);
            window.SetCount(items.Count);
            PlaceBackdrop(window);

            if (!_desktopReady || items.Count == 0)
            {
                return;
            }
            var origin = IconsOrigin();
            var targets = new Dictionary<string, NativeMethods.POINT>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < items.Count; i++)
            {
                var target = new NativeMethods.POINT(
                    grid.Left + i % grid.Columns * _spacing.X - origin.X,
                    grid.Top + i / grid.Columns * _spacing.Y - origin.Y);
                if (force || !_lastPos.TryGetValue(items[i], out var current) || current.X != target.X || current.Y != target.Y)
                {
                    targets[items[i]] = target;
                }
            }
            try
            {
                _view.SetPositions(targets);
                foreach (var (key, point) in targets)
                {
                    _lastPos[key] = point;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Placement des icônes impossible", ex);
            }
        }

        /// <summary>Zone qui contient le point donné (pixels écran), s'il y en a une.</summary>
        private FenceWindow? ZoneAt(int x, int y)
        {
            foreach (var window in _windows)
            {
                var r = window.BoundsPx;
                if (x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom)
                {
                    return window;
                }
            }
            return null;
        }

        /// <summary>Rang où insérer une icône déposée au point donné (pixels écran) dans la zone.</summary>
        private int DropIndex(FenceWindow window, int x, int y, int count)
        {
            var grid = Grid(window);
            var column = Math.Max(0, Math.Min(grid.Columns - 1, (x - grid.Left) / _spacing.X));
            var row = Math.Max(0, (y - grid.Top) / _spacing.Y);
            return Math.Max(0, Math.Min(count, row * grid.Columns + column));
        }

        private FenceConfig? FenceOf(string key) =>
            _config.Fences.FirstOrDefault(f => f.Items.Contains(key, StringComparer.OrdinalIgnoreCase));

        private void RequestScan(string reason, int delayMs = 350)
        {
            if (reason == UserAction)
            {
                _pendingScan = UserAction;
            }
            _scanTimer.Stop();
            _scanTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
            _scanTimer.Start();
        }

        /// <summary>
        /// Relit la position de toutes les icônes du bureau et en déduit les rangements :
        /// une icône que l'utilisateur dépose dans une zone y entre, une icône qu'il en sort la quitte.
        /// Une icône déplacée par Windows (et non par l'utilisateur) est remise à sa place dans sa zone.
        /// </summary>
        private void Scan(string reason)
        {
            if (_stopping)
            {
                return;
            }
            if (!_desktopReady)
            {
                ConnectDesktop();
                if (!_desktopReady)
                {
                    return;
                }
            }

            List<DesktopIcon> icons;
            try
            {
                icons = _view.Snapshot();
            }
            catch (Exception ex)
            {
                Log.Error("Lecture des icônes du bureau impossible", ex);
                _desktopReady = false;
                return;
            }

            var first = _lastPos.Count == 0;
            var origin = IconsOrigin();
            var dirty = new HashSet<FenceWindow>();
            var changed = false;
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var icon in icons)
            {
                present.Add(icon.Key);
                var had = _lastPos.TryGetValue(icon.Key, out var last);
                var moved = had && (Math.Abs(last.X - icon.X) > 3 || Math.Abs(last.Y - icon.Y) > 3);
                var isNew = !had && !first;
                _lastPos[icon.Key] = new NativeMethods.POINT(icon.X, icon.Y);

                var member = FenceOf(icon.Key);
                var memberWindow = member == null ? null : WindowFor(member);
                if ((moved && reason == UserAction) || isNew)
                {
                    // Centre de l'icône à l'écran.
                    var x = icon.X + origin.X + _spacing.X / 2;
                    var y = icon.Y + origin.Y + _spacing.Y / 3;
                    var target = ZoneAt(x, y);
                    if (target?.Config != member || (target != null && member!.SortBy == FenceSorts.Added))
                    {
                        if (member != null)
                        {
                            member.Items.RemoveAll(k => string.Equals(k, icon.Key, StringComparison.OrdinalIgnoreCase));
                            if (memberWindow != null)
                            {
                                dirty.Add(memberWindow);
                            }
                        }
                        if (target != null)
                        {
                            var items = target.Config.Items;
                            if (target.Config.SortBy == FenceSorts.Added)
                            {
                                // Rang d'affichage → rang dans la liste (les icônes absentes du bureau ne sont pas affichées).
                                var shown = items.Where(k => _lastPos.ContainsKey(k)).ToList();
                                var index = DropIndex(target, x, y, shown.Count);
                                var insertAt = index < shown.Count ? items.IndexOf(shown[index]) : items.Count;
                                items.Insert(Math.Max(0, insertAt), icon.Key);
                            }
                            else
                            {
                                items.Add(icon.Key);
                            }
                            dirty.Add(target);
                        }
                        changed = true;
                    }
                    else if (memberWindow != null)
                    {
                        // Déplacée à l'intérieur de sa zone triée : elle reprend sa place.
                        dirty.Add(memberWindow);
                    }
                }
                else if (moved && memberWindow != null)
                {
                    dirty.Add(memberWindow);
                }
            }

            foreach (var key in _lastPos.Keys.Where(k => !present.Contains(k)).ToList())
            {
                _lastPos.Remove(key);
            }
            // Fichiers supprimés : ils quittent leur zone.
            foreach (var fence in _config.Fences)
            {
                if (fence.Items.RemoveAll(k => !present.Contains(k) && IsFileKey(k) && !DesktopIcons.Exists(k)) > 0)
                {
                    changed = true;
                    var window = WindowFor(fence);
                    if (window != null)
                    {
                        dirty.Add(window);
                    }
                }
            }

            foreach (var window in first ? _windows.ToList() : dirty.ToList())
            {
                Layout(window);
            }
            if (changed)
            {
                RequestSave();
                // Une icône qui vient d'être déposée peut encore être « tenue » par l'Explorateur :
                // on la replace une seconde fois un peu plus tard.
                var relayout = dirty.ToList();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    foreach (var window in relayout.Where(_windows.Contains))
                    {
                        Layout(window, true);
                    }
                };
                timer.Start();
            }
        }

        /// <summary>Toutes les 100 ms : survol des zones, fin d'un glisser-déposer, santé du bureau.</summary>
        private void OnTick()
        {
            if (_stopping)
            {
                return;
            }
            _tickCount++;

            // Bouton gauche relâché : l'utilisateur vient peut-être de déposer une icône.
            var down = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0;
            if (_mouseWasDown && !down)
            {
                RequestScan(UserAction);
            }
            _mouseWasDown = down;

            if (NativeMethods.GetCursorPos(out var cursor))
            {
                foreach (var window in _windows)
                {
                    var r = window.BoundsPx;
                    window.SetHover(cursor.X >= r.Left && cursor.X < r.Right && cursor.Y >= r.Top && cursor.Y < r.Bottom);
                }
            }

            // Toutes les 2 secondes : Explorateur redémarré ? icônes déplacées par Windows ?
            if (_tickCount % 20 == 0)
            {
                var broken = (_iconsWindow != IntPtr.Zero && !NativeMethods.IsWindow(_iconsWindow)) ||
                             _windows.Any(w => w.Backdrop?.IsBroken == true);
                if (broken)
                {
                    ReconnectDesktop();
                }
                else if (!_scanTimer.IsEnabled && !down)
                {
                    Scan(Background);
                }
            }
        }

        // --- Surveillance du bureau (fichiers ajoutés, supprimés, renommés) ---

        private void WatchDesktop()
        {
            foreach (var folder in DesktopIcons.DesktopFolders().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                {
                    continue;
                }
                try
                {
                    var watcher = new FileSystemWatcher(folder)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                    };
                    watcher.Created += (_, _) => OnUi(() => RequestScan(Background, 600));
                    watcher.Deleted += (_, _) => OnUi(() => RequestScan(Background, 600));
                    watcher.Renamed += (_, e) => OnUi(() => OnRenamed(e.OldFullPath, e.FullPath));
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                }
                catch (Exception ex)
                {
                    // Dossier inaccessible : on continue sans surveillance pour celui-ci.
                    Log.Error($"Surveillance impossible de {folder}", ex);
                }
            }
        }

        private static void OnUi(Action action) =>
            Application.Current?.Dispatcher.BeginInvoke(action);

        /// <summary>Fichier renommé (sur le bureau ou dans l'Explorateur) : il reste dans sa zone.</summary>
        private void OnRenamed(string oldPath, string newPath)
        {
            if (_lastPos.Remove(oldPath, out var position))
            {
                _lastPos[newPath] = position;
            }
            var fence = FenceOf(oldPath);
            if (fence != null)
            {
                var index = fence.Items.FindIndex(p => string.Equals(p, oldPath, StringComparison.OrdinalIgnoreCase));
                fence.Items[index] = newPath;
                RequestSave();
            }
            RequestScan(Background, 600);
        }

        // --- Enregistrement ---

        public void RequestSave()
        {
            if (_stopping)
            {
                return;
            }
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void SaveNow()
        {
            try
            {
                ConfigStore.Save(_config);
            }
            catch (Exception ex)
            {
                // Échec d'écriture (disque plein, droits) : on réessaiera au prochain changement.
                Log.Error("Enregistrement de la configuration impossible", ex);
            }
        }
    }
}
