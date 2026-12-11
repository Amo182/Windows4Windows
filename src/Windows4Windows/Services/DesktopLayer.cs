using System;

namespace Windows4Windows.Services
{
    /// <summary>
    /// Fenêtres du bureau Windows : la liste des icônes (SysListView32) et le calque situé juste derrière
    /// les icônes (WorkerW), où l'on dessine le fond des zones. C'est la technique des fonds d'écran animés.
    /// </summary>
    public static class DesktopLayer
    {
        /// <summary>Fenêtre qui affiche les icônes du bureau.</summary>
        public static IntPtr FindIconsWindow()
        {
            var defView = FindDefView();
            return defView == IntPtr.Zero
                ? IntPtr.Zero
                : NativeMethods.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        }

        /// <summary>
        /// Où dessiner derrière les icônes : fenêtre parente, et fenêtre juste au-dessus dans l'empilement
        /// (IntPtr.Zero = pas de contrainte). Parent nul : calque introuvable, les zones sont affichées
        /// par-dessus les icônes, sans gêner les clics.
        /// </summary>
        public readonly record struct Target(IntPtr Parent, IntPtr Above, bool Raised);

        /// <summary>Trouve (ou fait créer) l'emplacement derrière les icônes du bureau.</summary>
        public static Target FindLayerBehindIcons()
        {
            var progman = NativeMethods.FindWindow("Progman", null);
            if (progman == IntPtr.Zero)
            {
                return default;
            }

            // Message non documenté mais utilisé par tous les fonds d'écran animés :
            // demande à l'Explorateur de créer un calque WorkerW derrière les icônes.
            NativeMethods.SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(1),
                NativeMethods.SMTO_NORMAL, 1000, out _);

            // Windows 11 24H2 et plus (« bureau surélevé ») : Progman n'a plus de surface de dessin propre,
            // les icônes (SHELLDLL_DefView) et le calque WorkerW sont ses enfants. On se place alors
            // directement dans Progman, juste sous les icônes, et le WorkerW (le fond d'écran) tout en bas.
            var exStyle = NativeMethods.GetWindowLong(progman, NativeMethods.GWL_EXSTYLE);
            var defView = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if ((exStyle & NativeMethods.WS_EX_NOREDIRECTIONBITMAP) != 0 && defView != IntPtr.Zero)
            {
                var workerW = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
                if (workerW != IntPtr.Zero)
                {
                    NativeMethods.SetWindowPos(workerW, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
                }
                Log.Info("Bureau Windows 11 24H2+ détecté : fond des zones placé sous les icônes, dans Progman");
                return new Target(progman, defView, true);
            }

            // Versions précédentes : le WorkerW qui suit celui qui contient les icônes.
            var layer = IntPtr.Zero;
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                if (NativeMethods.FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                {
                    layer = NativeMethods.FindWindowEx(IntPtr.Zero, hwnd, "WorkerW", null);
                }
                return true;
            }, IntPtr.Zero);
            if (layer == IntPtr.Zero)
            {
                // Dernier recours : un WorkerW enfant de Progman.
                layer = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            }
            if (layer != IntPtr.Zero)
            {
                Log.Info("Fond des zones placé dans le calque WorkerW derrière les icônes");
            }
            return new Target(layer, IntPtr.Zero, false);
        }

        private static IntPtr FindDefView()
        {
            var progman = NativeMethods.FindWindow("Progman", null);
            var defView = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                return defView;
            }
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                var found = NativeMethods.FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (found != IntPtr.Zero)
                {
                    defView = found;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return defView;
        }
    }
}
