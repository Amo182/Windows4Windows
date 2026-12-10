using System;
using System.IO;
using System.Text.Json;
using Windows4Windows.Models;

namespace Windows4Windows.Services
{
    /// <summary>Lecture et écriture de la configuration dans %APPDATA%\Windows4Windows\config.json.</summary>
    public static class ConfigStore
    {
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        public static string FolderPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Windows4Windows");

        public static string FilePath => Path.Combine(FolderPath, "config.json");

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var json = File.ReadAllText(FilePath);
                    return JsonSerializer.Deserialize<AppConfig>(json, Options) ?? new AppConfig();
                }
            }
            catch (Exception)
            {
                // Fichier illisible : on garde une copie et on repart d'une configuration vide.
                try { File.Copy(FilePath, FilePath + ".bak", true); } catch (Exception) { }
            }
            return new AppConfig();
        }

        public static void Save(AppConfig config)
        {
            Directory.CreateDirectory(FolderPath);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(config, Options));
            File.Move(tmp, FilePath, true);
        }
    }
}
