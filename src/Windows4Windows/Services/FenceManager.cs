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
    /// Chef d'orchestre : charge la configuration, ouvre une fenêtre par zone, range les icônes,
    /// surveille le bureau et enregistre les changements.
    ///
    /// Un fichier du bureau glissé dans une zone est déplacé dans le dossier de rangement
    /// (voir <see cref="ItemStorage"/>) : il n'apparaît plus sur le bureau Windows.
    /// Il est remis à sa place sur le bureau quand on le retire de la zone ou qu'on supprime la zone.
    /// </summary>
    public class FenceManager
    {
        private readonly AppConfig _config;
        private readonly List<FenceWindow> _windows = new();
        private readonly DispatcherTimer _saveTimer;
        private readonly List<FileSystemWatcher> _watchers = new();
        private bool _stopping;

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
        }

        public bool HideDesktopIcons => _config.HideDesktopIcons;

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

        /// <summary>Position et taille des autres zones, pour l'aimantation.</summary>
        public IEnumerable<Rect> OtherFenceBounds(FenceWindow self) =>
            _windows.Where(w => w != self && w.IsVisible)
                .Select(w => new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight))
                .ToList();

        public void Start()
        {
            UndoHiddenAttributes();

            // Oublier les éléments qui n'existent plus (supprimés pendant que l'app était fermée).
            foreach (var fence in _config.Fences)
            {
                fence.Items.RemoveAll(p => !DesktopIcons.Exists(p));
            }
            foreach (var stored in _config.OriginalLocations.Keys.Where(k => !DesktopIcons.Exists(k)).ToList())
            {
                _config.OriginalLocations.Remove(stored);
            }

            if (_config.Fences.Count == 0)
            {
                _config.Fences.Add(new FenceConfig { Title = "Ma zone" });
            }

            foreach (var fence in _config.Fences.ToList())
            {
                OpenWindow(fence);
            }

            if (_config.HideDesktopIcons)
            {
                CollectUnassignedItems();
                DesktopIcons.SetWindowsIconsVisible(false);
            }
            else
            {
                RemoveCatchAll();
            }

            // L'installateur peut avoir activé le lancement automatique : on reprend son choix.
            if (StartupRegistration.IsEnabled())
            {
                _config.Settings.StartWithWindows = true;
            }
            StartupRegistration.Apply(_config.Settings.StartWithWindows);
            WatchDesktop();
            RequestSave();
        }

        public void Stop()
        {
            _stopping = true;
            _saveTimer.Dispatcher.BeginInvoke(new Action(_saveTimer.Stop));
            foreach (var watcher in _watchers)
            {
                watcher.Dispose();
            }
            SaveNow();
            foreach (var window in _windows)
            {
                window.AllowClose = true;
            }
            // Ne jamais laisser le bureau sans icônes quand l'app est fermée.
            if (_config.HideDesktopIcons)
            {
                DesktopIcons.SetWindowsIconsVisible(true);
            }
        }

        /// <summary>La V0.2.2 cachait les fichiers avec l'attribut « Caché » : on annule ça une fois pour toutes.</summary>
        private void UndoHiddenAttributes()
        {
            foreach (var path in _config.HiddenByApp)
            {
                if (DesktopIcons.Exists(path))
                {
                    DesktopIcons.SetHidden(path, false);
                }
            }
            _config.HiddenByApp.Clear();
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
            OpenWindow(fence);
            RequestSave();
        }

        public bool CanDelete(FenceConfig fence) => !(fence.IsCatchAll && _config.HideDesktopIcons);

        public void DeleteFence(FenceConfig fence)
        {
            if (!CanDelete(fence))
            {
                return;
            }
            _config.Fences.Remove(fence);
            foreach (var path in fence.Items)
            {
                RestoreToDesktop(path);
            }
            ItemStorage.DeleteFolderIfEmpty(ItemStorage.FolderFor(fence.Id));

            var window = WindowFor(fence);
            if (window != null)
            {
                _windows.Remove(window);
                window.AllowClose = true;
                window.Close();
            }
            RequestSave();
        }

        /// <summary>
        /// Appelé par le désinstallateur : remet tous les fichiers rangés sur le bureau,
        /// réaffiche les icônes Windows et retire le lancement automatique.
        /// </summary>
        public static void RestoreForUninstall()
        {
            var manager = new FenceManager();
            manager._config.HiddenByApp.ForEach(p => DesktopIcons.SetHidden(p, false));
            manager._config.HiddenByApp.Clear();
            manager._config.HideDesktopIcons = false;
            manager._stopping = true;
            manager.RestoreEverything();
            DesktopIcons.SetWindowsIconsVisible(true);
            StartupRegistration.Apply(false);
            manager.SaveNow();
        }

        /// <summary>Remet sur le bureau tous les fichiers rangés et vide les zones (avant de désinstaller, par exemple).</summary>
        public int RestoreEverything()
        {
            var count = 0;
            foreach (var fence in _config.Fences)
            {
                foreach (var path in fence.Items.ToList())
                {
                    if (!ItemStorage.IsStored(path))
                    {
                        continue;
                    }
                    fence.Items.Remove(path);
                    WindowFor(fence)?.RemoveItem(path);
                    var restored = RestoreToDesktop(path);
                    if (restored == null)
                    {
                        // Échec : on le garde dans la zone pour ne rien perdre de vue.
                        fence.Items.Add(path);
                        WindowFor(fence)?.AddItem(path);
                    }
                    else
                    {
                        count++;
                    }
                }
                ItemStorage.DeleteFolderIfEmpty(ItemStorage.FolderFor(fence.Id));
            }
            if (_config.HideDesktopIcons)
            {
                CollectUnassignedItems();
            }
            RequestSave();
            return count;
        }

        private void OpenWindow(FenceConfig fence)
        {
            var window = new FenceWindow(fence, this);
            _windows.Add(window);
            window.Show();
        }

        private FenceWindow? WindowFor(FenceConfig fence) => _windows.FirstOrDefault(w => w.Config == fence);

        // --- Icônes ---

        /// <summary>Range un élément dans une zone (il quitte la zone où il était).</summary>
        public void MoveItemTo(string path, FenceConfig target)
        {
            if (target.Items.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }
            RemoveItemEverywhere(path);
            var finalPath = PlaceFor(path, target);
            if (!target.Items.Contains(finalPath, StringComparer.OrdinalIgnoreCase))
            {
                target.Items.Add(finalPath);
                WindowFor(target)?.AddItem(finalPath);
            }
            RequestSave();
        }

        /// <summary>Retire un élément de sa zone : s'il était rangé, il retourne sur le bureau.</summary>
        public void RemoveItem(string path, FenceConfig fence)
        {
            fence.Items.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            WindowFor(fence)?.RemoveItem(path);
            ItemStorage.DeleteFolderIfEmpty(ItemStorage.FolderFor(fence.Id));
            var onDesktop = RestoreToDesktop(path) ?? path;

            // Bureau Windows masqué : l'icône retirée va dans la zone « Bureau ».
            if (_config.HideDesktopIcons && !fence.IsCatchAll && DesktopIcons.IsOnDesktop(onDesktop))
            {
                AddToCatchAll(onDesktop);
            }
            RequestSave();
        }

        private void RemoveItemEverywhere(string path)
        {
            foreach (var fence in _config.Fences)
            {
                if (fence.Items.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0)
                {
                    WindowFor(fence)?.RemoveItem(path);
                }
            }
        }

        /// <summary>
        /// Met physiquement le fichier au bon endroit pour la zone cible et renvoie son nouveau chemin :
        /// dans le dossier de la zone pour une zone normale, sur le bureau pour la zone « Bureau ».
        /// Les fichiers venant d'ailleurs que le bureau ne sont jamais déplacés (simple raccourci).
        /// </summary>
        private string PlaceFor(string path, FenceConfig target)
        {
            if (target.IsCatchAll)
            {
                return ItemStorage.IsStored(path) ? RestoreToDesktop(path) ?? path : path;
            }

            var folder = ItemStorage.FolderFor(target.Id);
            if (ItemStorage.IsIn(path, folder))
            {
                return path;
            }

            var fromDesktop = DesktopIcons.IsOnDesktop(path);
            var fromStorage = ItemStorage.IsStored(path);
            if (!fromDesktop && !fromStorage)
            {
                return path;
            }

            var destination = ItemStorage.FreePath(folder, Path.GetFileName(path), Directory.Exists(path));
            if (!ItemStorage.TryMove(path, destination))
            {
                // Impossible (ex. : bureau public sans droits administrateur) : l'icône reste aussi sur le bureau.
                return path;
            }

            string original;
            if (fromStorage && _config.OriginalLocations.TryGetValue(path, out var previous))
            {
                original = previous;
                _config.OriginalLocations.Remove(path);
            }
            else
            {
                original = path;
            }
            _config.OriginalLocations[destination] = original;
            return destination;
        }

        /// <summary>Remet un fichier rangé sur le bureau. Renvoie son chemin sur le bureau, ou null s'il n'était pas rangé / en cas d'échec.</summary>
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

        // --- Masquer le bureau Windows ---

        public void SetHideDesktopIcons(bool hide)
        {
            _config.HideDesktopIcons = hide;
            if (hide)
            {
                CollectUnassignedItems();
            }
            else
            {
                // La zone « Bureau » ne sert qu'au mode masqué : les icônes retournent sur le bureau Windows.
                RemoveCatchAll();
            }
            DesktopIcons.SetWindowsIconsVisible(!hide);
            RequestSave();
        }

        private void RemoveCatchAll()
        {
            foreach (var catchAll in _config.Fences.Where(f => f.IsCatchAll).ToList())
            {
                DeleteFence(catchAll);
            }
        }

        private FenceConfig EnsureCatchAll()
        {
            var catchAll = _config.Fences.FirstOrDefault(f => f.IsCatchAll);
            if (catchAll == null)
            {
                catchAll = new FenceConfig { Title = "Bureau", IsCatchAll = true, Left = 420, Top = 80 };
                _config.Fences.Add(catchAll);
                OpenWindow(catchAll);
            }
            return catchAll;
        }

        private void AddToCatchAll(string path)
        {
            if (_config.Fences.Any(f => f.Items.Contains(path, StringComparer.OrdinalIgnoreCase)))
            {
                return;
            }
            var catchAll = EnsureCatchAll();
            catchAll.Items.Add(path);
            WindowFor(catchAll)?.AddItem(path);
        }

        /// <summary>Met dans la zone « Bureau » toutes les icônes du bureau qui ne sont dans aucune zone.</summary>
        private void CollectUnassignedItems()
        {
            foreach (var path in DesktopIcons.ListItems())
            {
                AddToCatchAll(path);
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
                    watcher.Created += (_, e) => OnUi(() => OnCreated(e.FullPath));
                    watcher.Deleted += (_, e) => OnUi(() => OnDeleted(e.FullPath));
                    watcher.Renamed += (_, e) => OnUi(() => OnRenamed(e.OldFullPath, e.FullPath));
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                }
                catch (Exception)
                {
                    // Dossier inaccessible : on continue sans surveillance pour celui-ci.
                }
            }
        }

        private static void OnUi(Action action) =>
            Application.Current?.Dispatcher.BeginInvoke(action);

        private void OnCreated(string path)
        {
            if (!_config.HideDesktopIcons || !DesktopIcons.Exists(path) || !DesktopIcons.IsVisibleEntry(path))
            {
                return;
            }
            AddToCatchAll(path);
            RequestSave();
        }

        private void OnDeleted(string path)
        {
            RemoveItemEverywhere(path);
            RequestSave();
        }

        private void OnRenamed(string oldPath, string newPath)
        {
            var fence = _config.Fences.FirstOrDefault(f => f.Items.Contains(oldPath, StringComparer.OrdinalIgnoreCase));
            if (fence == null)
            {
                OnCreated(newPath);
                return;
            }
            var index = fence.Items.FindIndex(p => string.Equals(p, oldPath, StringComparison.OrdinalIgnoreCase));
            fence.Items[index] = newPath;
            WindowFor(fence)?.ReplaceItem(oldPath, newPath);
            RequestSave();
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
            catch (Exception)
            {
                // Échec d'écriture (disque plein, droits) : on réessaiera au prochain changement.
            }
        }
    }
}
