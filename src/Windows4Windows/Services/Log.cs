using System;
using System.IO;

namespace Windows4Windows.Services
{
    /// <summary>
    /// Journal d'erreurs simple : %LOCALAPPDATA%\Windows4Windows\logs\app.log (1 Mo max, l'ancien est gardé en app.old.log).
    /// À joindre aux retours de test.
    /// </summary>
    public static class Log
    {
        private static readonly object Gate = new();

        public static string FolderPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Windows4Windows", "logs");

        public static string FilePath => Path.Combine(FolderPath, "app.log");

        public static void Info(string message) => Write("INFO", message, null);

        public static void Error(string message, Exception? ex = null) => Write("ERREUR", message, ex);

        private static void Write(string level, string message, Exception? ex)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(FolderPath);
                    var file = new FileInfo(FilePath);
                    if (file.Exists && file.Length > 1_000_000)
                    {
                        File.Move(FilePath, Path.Combine(FolderPath, "app.old.log"), true);
                    }
                    var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {App.VersionLabel} {message}";
                    if (ex != null)
                    {
                        line += Environment.NewLine + "    " + ex.GetType().Name + ": " + ex.Message +
                                Environment.NewLine + ex.StackTrace;
                    }
                    File.AppendAllText(FilePath, line + Environment.NewLine);
                }
            }
            catch (Exception)
            {
                // Le journal ne doit jamais faire planter l'app.
            }
        }
    }
}
