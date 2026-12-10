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
    /// </summary>
    public class FenceManager
    {
        private readonly AppConfig _config;
        private readonly List<FenceWindow> _windows = new();
        private readonly DispatcherTimer _saveTimer;
        private readonly List<FileSystemWatcher> _watchers = new();

        public FenceManager()
        {
            _config = ConfigStore.Load();
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _saveTimer.Tick += (_, _) =>
            {
                _saveTimer.Stop();
                SaveNow();
            };
        }

        public bool HideDesktopIcons => _config.HideDesktopIcons;

        public void Start()
        {
            // Oublier les éléments qui n'existent plus (supprimés pendant que l'app était fermée).
            foreach (var fence in _config.Fences)
            {
                fence.Items.RemoveAll(p => !DesktopIcons.Exists(p));
            }

            if (_config.Fences.Count == 0)
            {
                _config.Fences.Add(new FenceConfig { Title = "Ma zone" });
            }

            foreach (var fence in _config.Fences)
            {
                OpenWindow(fence);
                foreach (var path in fence.Items)
                {
                    HideFromDesktop(path);
                }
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

            WatchDesktop();
            RequestSave();
        }

        private bool _stopping;

        public void Stop()
        {
            _stopping = true;
            _saveTimer.Dispatcher.BeginInvoke(new Action(_saveTimer.Stop));
            foreach (var watcher in _watchers)
            {
                watcher.Dispose();
            }
            // Quand l'app est fermée, toutes les icônes rangées redeviennent visibles sur le bureau.
            foreach (var path in _config.HiddenByApp.ToList())
            {
                ShowOnDesktop(path);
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
                ShowOnDesktop(path);
            }
            var window = _windows.FirstOrDefault(w => w.Config == fence);
            if (window != null)
            {
                _windows.Remove(window);
                window.AllowClose = true;
                window.Close();
            }
            RequestSave();
        }

        private void OpenWindow(FenceConfig fence)
        {
            var window = new FenceWindow(fence, this);
            _windows.Add(window);
            window.Show();
        }

        // --- Icônes ---

        /// <summary>Range un élément dans une zone (il quitte la zone où il était).</summary>
        public void MoveItemTo(string path, FenceConfig target)
        {
            if (target.Items.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }
            RemoveItemEverywhere(path);
            target.Items.Add(path);
            WindowFor(target)?.AddItem(path);
            HideFromDesktop(path);
            RequestSave();
        }

        public void RemoveItem(string path, FenceConfig fence)
        {
            fence.Items.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            WindowFor(fence)?.RemoveItem(path);
            ShowOnDesktop(path);

            // Bureau Windows masqué : l'icône retirée retourne dans la zone « Bureau ».
            if (_config.HideDesktopIcons && DesktopIcons.IsOnDesktop(path) && !fence.IsCatchAll)
            {
                var catchAll = EnsureCatchAll();
                catchAll.Items.Add(path);
                WindowFor(catchAll)?.AddItem(path);
                HideFromDesktop(path);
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

        private FenceWindow? WindowFor(FenceConfig fence) => _windows.FirstOrDefault(w => w.Config == fence);

        // --- Cacher du bureau les fichiers rangés dans une zone ---

        /// <summary>Marque « caché » un fichier du bureau rangé dans une zone, pour éviter le doublon.</summary>
        private void HideFromDesktop(string path)
        {
            if (!DesktopIcons.IsOnDesktop(path) ||
                _config.HiddenByApp.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }
            // Fichier déjà caché par l'utilisateur : on n'y touche pas.
            if (DesktopIcons.IsHidden(path))
            {
                return;
            }
            if (DesktopIcons.SetHidden(path, true))
            {
                _config.HiddenByApp.Add(path);
                RequestSave();
            }
        }

        /// <summary>Rend visible un fichier que l'app avait caché.</summary>
        private void ShowOnDesktop(string path)
        {
            var index = _config.HiddenByApp.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return;
            }
            if (!DesktopIcons.Exists(path) || DesktopIcons.SetHidden(path, false))
            {
                _config.HiddenByApp.RemoveAt(index);
                RequestSave();
            }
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

        /// <summary>Met dans la zone « Bureau » toutes les icônes du bureau qui ne sont dans aucune zone.</summary>
        private void CollectUnassignedItems()
        {
            var assigned = new HashSet<string>(_config.Fences.SelectMany(f => f.Items), StringComparer.OrdinalIgnoreCase);
            var unassigned = DesktopIcons.ListItems().Where(p => !assigned.Contains(p)).ToList();
            if (unassigned.Count == 0)
            {
                return;
            }
            var catchAll = EnsureCatchAll();
            foreach (var path in unassigned)
            {
                catchAll.Items.Add(path);
                WindowFor(catchAll)?.AddItem(path);
                HideFromDesktop(path);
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
            if (!_config.HideDesktopIcons || !DesktopIcons.IsVisibleEntry(path))
            {
                return;
            }
            if (_config.Fences.Any(f => f.Items.Contains(path, StringComparer.OrdinalIgnoreCase)))
            {
                return;
            }
            var catchAll = EnsureCatchAll();
            catchAll.Items.Add(path);
            WindowFor(catchAll)?.AddItem(path);
            HideFromDesktop(path);
            RequestSave();
        }

        private void OnDeleted(string path)
        {
            _config.HiddenByApp.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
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
            var hiddenIndex = _config.HiddenByApp.FindIndex(p => string.Equals(p, oldPath, StringComparison.OrdinalIgnoreCase));
            if (hiddenIndex >= 0)
            {
                _config.HiddenByApp[hiddenIndex] = newPath;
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
