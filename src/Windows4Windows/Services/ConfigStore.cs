using System;
using System.IO;
using System.Text.Json;
using Windows4Windows.Models;

namespace Windows4Windows.Services
{
    /// <summary>
    /// Lecture et écriture de la configuration dans %APPDATA%\Windows4Windows\config.json.
    /// À chaque enregistrement, la version précédente est gardée en config.json.bak : si le fichier principal
    /// devient illisible, on repart de la sauvegarde pour ne pas perdre la liste des fichiers rangés.
    /// </summary>
    public static class ConfigStore
    {
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
        private static readonly object Gate = new();

        public static string FolderPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Windows4Windows");

        public static string FilePath => Path.Combine(FolderPath, "config.json");

        public static string BackupPath => FilePath + ".bak";

        public static AppConfig Load()
        {
            if (TryRead(FilePath, out var config))
            {
                return config!;
            }

            if (File.Exists(FilePath))
            {
                // Fichier illisible : on le met de côté pour analyse et on tente la sauvegarde.
                var corrupt = FilePath + $".illisible-{DateTime.Now:yyyyMMdd-HHmmss}";
                try
                {
                    File.Copy(FilePath, corrupt, true);
                }
                catch (Exception ex)
                {
                    Log.Error("Copie de la configuration illisible impossible", ex);
                }
                Log.Error($"Configuration illisible, copiée dans {corrupt}");

                if (TryRead(BackupPath, out var backup))
                {
                    Log.Info("Configuration restaurée depuis la sauvegarde config.json.bak");
                    return backup!;
                }
                Log.Error("Sauvegarde config.json.bak absente ou illisible : configuration vide");
            }
            return new AppConfig();
        }

        private static bool TryRead(string path, out AppConfig? config)
        {
            config = null;
            try
            {
                if (!File.Exists(path))
                {
                    return false;
                }
                config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Options);
                return config != null;
            }
            catch (Exception ex)
            {
                Log.Error($"Lecture de {Path.GetFileName(path)} impossible", ex);
                return false;
            }
        }

        public static void Save(AppConfig config)
        {
            lock (Gate)
            {
                Directory.CreateDirectory(FolderPath);
                var json = JsonSerializer.Serialize(config, Options);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(FilePath) && TryRead(FilePath, out _))
                {
                    // Ne remplacer la sauvegarde que par une version lisible.
                    File.Copy(FilePath, BackupPath, true);
                }
                File.Move(tmp, FilePath, true);
            }
        }
    }
}
