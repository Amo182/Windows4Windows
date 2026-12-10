using System;
using System.IO;

namespace Windows4Windows.Services
{
    /// <summary>
    /// Dossier de rangement : les fichiers du bureau placés dans une zone y sont déplacés,
    /// pour qu'ils n'apparaissent plus sur le bureau Windows.
    /// Emplacement : %LOCALAPPDATA%\Windows4Windows\Zones\&lt;identifiant de la zone&gt;.
    /// </summary>
    public static class ItemStorage
    {
        public static string Root =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Windows4Windows", "Zones");

        public static string FolderFor(string fenceId) => Path.Combine(Root, fenceId);

        public static bool IsStored(string path) =>
            path.StartsWith(Root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        public static bool IsIn(string path, string folder) =>
            string.Equals(Path.GetDirectoryName(path)?.TrimEnd('\\'), folder.TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);

        /// <summary>Déplace un fichier ou dossier vers <paramref name="destination"/>. Renvoie false en cas d'échec.</summary>
        public static bool TryMove(string source, string destination)
        {
            try
            {
                var parent = Path.GetDirectoryName(destination);
                if (parent != null)
                {
                    Directory.CreateDirectory(parent);
                }
                if (Directory.Exists(source))
                {
                    // Directory.Move ne fonctionne que sur le même disque.
                    if (!string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(destination),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                    Directory.Move(source, destination);
                }
                else
                {
                    File.Move(source, destination);
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Chemin libre dans <paramref name="folder"/> : « nom », sinon « nom (2) », « nom (3) »…</summary>
        public static string FreePath(string folder, string name, bool isDirectory)
        {
            var candidate = Path.Combine(folder, name);
            if (!DesktopIcons.Exists(candidate))
            {
                return candidate;
            }
            var stem = isDirectory ? name : Path.GetFileNameWithoutExtension(name);
            var extension = isDirectory ? "" : Path.GetExtension(name);
            for (var i = 2; ; i++)
            {
                candidate = Path.Combine(folder, $"{stem} ({i}){extension}");
                if (!DesktopIcons.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        public static void DeleteFolderIfEmpty(string folder)
        {
            try
            {
                if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length == 0)
                {
                    Directory.Delete(folder);
                }
            }
            catch (Exception)
            {
                // Pas grave : un dossier vide reste.
            }
        }
    }
}
