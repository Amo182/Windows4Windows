using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Windows4Windows.Services
{
    /// <summary>Accès aux icônes du bureau Windows : liste des éléments et affichage/masquage.</summary>
    public static class DesktopIcons
    {
        public static IEnumerable<string> DesktopFolders()
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        }

        public static bool IsOnDesktop(string path)
        {
            var parent = Path.GetDirectoryName(path);
            return parent != null && DesktopFolders().Any(d =>
                string.Equals(d.TrimEnd('\\'), parent.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Fichiers et dossiers visibles du bureau (utilisateur et public).</summary>
        public static List<string> ListItems()
        {
            var result = new List<string>();
            foreach (var folder in DesktopFolders().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                {
                    continue;
                }
                foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
                {
                    if (IsVisibleEntry(entry))
                    {
                        result.Add(entry);
                    }
                }
            }
            return result;
        }

        public static bool IsVisibleEntry(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                return (attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        public static bool IsHidden(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.Hidden) != 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Rend un fichier « protégé » (Caché + Système) ou l'inverse. Windows ne l'affiche pas,
        /// même quand les fichiers cachés sont visibles, sauf si on affiche aussi les fichiers protégés du système.
        /// </summary>
        public static bool SetProtected(string path, bool hidden)
        {
            try
            {
                const FileAttributes flags = FileAttributes.Hidden | FileAttributes.System;
                var attributes = File.GetAttributes(path);
                var updated = hidden ? attributes | flags : attributes & ~flags;
                if (updated != attributes)
                {
                    File.SetAttributes(path, updated);
                    NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ATTRIBUTES, NativeMethods.SHCNF_PATHW, path, IntPtr.Zero);
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Cache ou montre un fichier du bureau (attribut « Caché »). Renvoie false si impossible,
        /// par exemple pour le bureau public qui demande des droits administrateur.
        /// </summary>
        public static bool SetHidden(string path, bool hidden)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                var updated = hidden ? attributes | FileAttributes.Hidden : attributes & ~FileAttributes.Hidden;
                if (updated != attributes)
                {
                    File.SetAttributes(path, updated);
                    NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ATTRIBUTES, NativeMethods.SHCNF_PATHW, path, IntPtr.Zero);
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // --- Affichage / masquage des icônes de Windows (comme clic droit > Affichage > Afficher les icônes du bureau) ---

        private static IntPtr FindDefView()
        {
            var progman = NativeMethods.FindWindow("Progman", null);
            var defView = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView == IntPtr.Zero)
            {
                var workerW = IntPtr.Zero;
                while ((workerW = NativeMethods.FindWindowEx(IntPtr.Zero, workerW, "WorkerW", null)) != IntPtr.Zero)
                {
                    defView = NativeMethods.FindWindowEx(workerW, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (defView != IntPtr.Zero)
                    {
                        break;
                    }
                }
            }
            return defView;
        }

        /// <summary>true/false selon l'état, null si le bureau Windows n'a pas été trouvé.</summary>
        public static bool? AreWindowsIconsVisible()
        {
            var defView = FindDefView();
            if (defView == IntPtr.Zero)
            {
                return null;
            }
            var listView = NativeMethods.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
            if (listView == IntPtr.Zero)
            {
                return null;
            }
            return NativeMethods.IsWindowVisible(listView);
        }

        public static void SetWindowsIconsVisible(bool visible)
        {
            var current = AreWindowsIconsVisible();
            if (current.HasValue && current.Value != visible)
            {
                NativeMethods.SendMessage(FindDefView(), NativeMethods.WM_COMMAND,
                    new IntPtr(NativeMethods.DESKTOP_TOGGLE_ICONS), IntPtr.Zero);
            }
        }
    }
}
