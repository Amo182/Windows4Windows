using System;
using Microsoft.Win32;

namespace Windows4Windows.Services
{
    /// <summary>Lancement automatique à l'ouverture de session (clé Run de l'utilisateur, sans droits admin).</summary>
    public static class StartupRegistration
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "Windows4Windows";

        /// <summary>Le lancement automatique est-il déjà enregistré (par l'app ou par l'installateur) ?</summary>
        public static bool IsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(ValueName) != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void Apply(bool enabled)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true)
                                ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (enabled && Environment.ProcessPath != null)
                {
                    key.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
                }
                else if (key.GetValue(ValueName) != null)
                {
                    key.DeleteValue(ValueName, false);
                }
            }
            catch (Exception)
            {
                // Registre inaccessible : l'option n'a simplement pas d'effet.
            }
        }
    }
}
