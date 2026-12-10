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
    /// Un fichier du bureau glissé dans une zone reste à sa place mais devient « protégé »
    /// (attributs Caché + Système) : il n'apparaît plus sur le bureau Windows, et les logiciels
    /// qui l'utilisent le trouvent toujours au même chemin. Il redevient visible quand on le retire
    /// de la zone ou qu'on supprime la zone.
    /// (Les V0.2.3 à V0.4.1 déplaçaient les fichiers dans <see cref="ItemStorage"/> : ils sont remis en place au lancement.)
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

        /// <summary>Change la couleur propre à une zone (null = couleur par défaut du style).</summary>
        public void SetFenceColor(FenceConfig fence, string? color)
        {
            fence.AccentColor = color;
            WindowFor(fence)?.ApplySettings(_config.Settings);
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
            MigrateStoredItems();
            UnprotectOrphans();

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

        /// <summary>
        /// Les V0.2.3 à V0.4.1 déplaçaient les fichiers dans AppData : on les remet à leur chemin d'origine
        /// et on les rend protégés à la place.
        /// </summary>
        private void MigrateStoredItems()
        {
            foreach (var fence in _config.Fences)
            {
                for (var i = 0; i < fence.Items.Count; i++)
                {
                    var path = fence.Items[i];
                    if (ItemStorage.IsStored(path))
                    {
                        var restored = RestoreToDesktop(path);
                        if (restored != null)
                        {
                            fence.Items[i] = restored;
                            path = restored;
                        }
                    }
                    if (!fence.IsCatchAll)
                    {
                        Protect(path);
                    }
                }
                ItemStorage.DeleteFolderIfEmpty(ItemStorage.FolderFor(fence.Id));
            }
            ItemStorage.DeleteFolderIfEmpty(ItemStorage.Root);
        }

        /// <summary>Rend invisible sur le bureau un fichier rangé dans une zone (sans le déplacer).</summary>
        private void Protect(string path)
        {
            if (!DesktopIcons.IsOnDesktop(path) || !DesktopIcons.Exists(path) ||
                _config.ProtectedByApp.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }
            // Fichier déjà caché par l'utilisateur : on n'y touche pas.
            if (DesktopIcons.IsHidden(path))
            {
                return;
            }
            if (DesktopIcons.SetProtected(path, true))
            {
                _config.ProtectedByApp.Add(path);
            }
        }

        /// <summary>Rend de nouveau visible sur le bureau un fichier que l'app avait protégé.</summary>
        private bool Unprotect(string path)
        {
            var index = _config.ProtectedByApp.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return false;
            }
            // Sécurité : on ne modifie les attributs que des fichiers du Bureau.
            if (!DesktopIcons.Exists(path) || !DesktopIcons.IsOnDesktop(path) || DesktopIcons.SetProtected(path, false))
            {
                _config.ProtectedByApp.RemoveAt(index);
                return true;
            }
            Log.Error($"Impossible de rendre visible {path}");
            return false;
        }

        /// <summary>Fichiers protégés par l'app qui ne sont plus dans aucune zone : on les rend visibles.</summary>
        private void UnprotectOrphans()
        {
            var assigned = new HashSet<string>(_config.Fences.SelectMany(f => f.Items), StringComparer.OrdinalIgnoreCase);
            foreach (var path in _config.ProtectedByApp.Where(p => !assigned.Contains(p)).ToList())
            {
                Unprotect(path);
            }
        }

        /// <summary>
        /// Éléments du Bureau invisibles (Caché + Système) qui ne sont rangés dans aucune zone :
        /// typiquement après une configuration perdue. desktop.ini et thumbs.db sont ignorés.
        /// </summary>
        public List<string> FindInvisibleDesktopItems()
        {
            var assigned = new HashSet<string>(_config.Fences.SelectMany(f => f.Items), StringComparer.OrdinalIgnoreCase);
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
                        name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase) ||
                        assigned.Contains(entry))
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

        // --- Glisser une icône hors de la zone (vers l'Explorateur) ---

        /// <summary>
        /// Avant de glisser une icône vers l'extérieur, on retire temporairement les attributs Caché + Système
        /// pour que la copie faite par l'Explorateur soit visible. Ils sont remis peu après.
        /// </summary>
        public void BeginExternalDrag(string path)
        {
            if (_config.ProtectedByApp.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                DesktopIcons.SetProtected(path, false);
            }
        }

        public void EndExternalDrag(string path)
        {
            // La copie de l'Explorateur peut démarrer juste après le dépôt : on attend un peu avant de recacher.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (_config.ProtectedByApp.Contains(path, StringComparer.OrdinalIgnoreCase) && DesktopIcons.Exists(path))
                {
                    DesktopIcons.SetProtected(path, true);
                }
            };
            timer.Start();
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
                Unprotect(RestoreToDesktop(path) ?? path);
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
                    if (Unprotect(path))
                    {
                        fence.Items.Remove(path);
                        WindowFor(fence)?.RemoveItem(path);
                        count++;
                        continue;
                    }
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
        /// <summary>
        /// Renomme le vrai fichier ou dossier (comme l'Explorateur) et met la zone à jour.
        /// Renvoie null si tout va bien, sinon le message d'erreur à afficher.
        /// </summary>
        public string? RenameItem(string path, string currentDisplayName, string newName)
        {
            newName = newName.Trim().TrimEnd('.');
            if (newName.Length == 0)
            {
                return "Le nom ne peut pas être vide.";
            }
            if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return "Un nom de fichier ne peut pas contenir les caractères suivants :\n\\ / : * ? \" < > |";
            }

            var isFolder = Directory.Exists(path);
            // Extension masquée (raccourcis .lnk, ou option « extensions masquées » de l'Explorateur) : on la garde.
            if (!isFolder && !string.Equals(currentDisplayName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
            {
                newName += Path.GetExtension(path);
            }

            var folder = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder))
            {
                return "Emplacement introuvable.";
            }
            var newPath = Path.Combine(folder, newName);
            if (string.Equals(newPath, path, StringComparison.Ordinal))
            {
                return null;
            }
            var caseOnly = string.Equals(newPath, path, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && (File.Exists(newPath) || Directory.Exists(newPath)))
            {
                return $"Un élément nommé « {newName} » existe déjà à cet endroit.";
            }

            try
            {
                if (caseOnly)
                {
                    // Changement de majuscules seulement : on passe par un nom temporaire.
                    var temp = Path.Combine(folder, $"{Guid.NewGuid():N}.w4w-tmp");
                    MovePath(path, temp, isFolder);
                    MovePath(temp, newPath, isFolder);
                }
                else
                {
                    MovePath(path, newPath, isFolder);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Error($"Renommage impossible : {path} -> {newPath}", ex);
                return ex is UnauthorizedAccessException
                    ? "Windows refuse de renommer cet élément (droits administrateur nécessaires, par exemple pour le bureau public)."
                    : $"Renommage impossible : {ex.Message}";
            }

            Log.Info($"Renommé : {path} -> {newPath}");
            OnRenamed(path, newPath);
            return null;
        }

        private static void MovePath(string from, string to, bool isFolder)
        {
            if (isFolder)
            {
                Directory.Move(from, to);
            }
            else
            {
                File.Move(from, to);
            }
        }

        public void RemoveItem(string path, FenceConfig fence)
        {
            fence.Items.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            WindowFor(fence)?.RemoveItem(path);
            ItemStorage.DeleteFolderIfEmpty(ItemStorage.FolderFor(fence.Id));
            var onDesktop = RestoreToDesktop(path) ?? path;
            Unprotect(onDesktop);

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
        /// Prépare un élément pour la zone cible et renvoie son chemin (qui ne change plus) :
        /// protégé (invisible sur le bureau) pour une zone normale, visible pour la zone « Bureau ».
        /// Les fichiers venant d'ailleurs que le bureau ne sont pas modifiés (simple raccourci).
        /// </summary>
        private string PlaceFor(string path, FenceConfig target)
        {
            if (ItemStorage.IsStored(path))
            {
                path = RestoreToDesktop(path) ?? path;
            }
            if (target.IsCatchAll)
            {
                Unprotect(path);
            }
            else
            {
                Protect(path);
            }
            return path;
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
                catch (Exception ex)
                {
                    // Dossier inaccessible : on continue sans surveillance pour celui-ci.
                    Log.Error($"Surveillance impossible de {folder}", ex);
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
            _config.ProtectedByApp.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            RemoveItemEverywhere(path);
            RequestSave();
        }

        private void OnRenamed(string oldPath, string newPath)
        {
            // Étapes intermédiaires d'un renommage fait par l'app (changement de majuscules).
            if (oldPath.EndsWith(".w4w-tmp", StringComparison.OrdinalIgnoreCase) ||
                newPath.EndsWith(".w4w-tmp", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            var fence = _config.Fences.FirstOrDefault(f => f.Items.Contains(oldPath, StringComparer.OrdinalIgnoreCase));
            if (fence == null)
            {
                // Déjà traité (renommage fait par l'app elle-même) : rien à faire.
                if (_config.Fences.Any(f => f.Items.Contains(newPath, StringComparer.OrdinalIgnoreCase)))
                {
                    return;
                }
                OnCreated(newPath);
                return;
            }
            var protectedIndex = _config.ProtectedByApp.FindIndex(p => string.Equals(p, oldPath, StringComparison.OrdinalIgnoreCase));
            if (protectedIndex >= 0)
            {
                _config.ProtectedByApp[protectedIndex] = newPath;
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
            catch (Exception ex)
            {
                // Échec d'écriture (disque plein, droits) : on réessaiera au prochain changement.
                Log.Error("Enregistrement de la configuration impossible", ex);
            }
        }
    }
}
