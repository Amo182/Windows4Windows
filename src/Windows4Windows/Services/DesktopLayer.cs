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
        /// Calque derrière les icônes, créé au besoin. Renvoie IntPtr.Zero s'il est introuvable
        /// (les zones sont alors affichées par-dessus les icônes, sans gêner les clics).
        /// </summary>
        public static IntPtr FindLayerBehindIcons()
        {
            var progman = NativeMethods.FindWindow("Progman", null);
            if (progman == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            // Message non documenté mais utilisé par tous les fonds d'écran animés :
            // demande à l'Explorateur de créer un calque WorkerW derrière les icônes.
            NativeMethods.SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(1),
                NativeMethods.SMTO_NORMAL, 1000, out _);

            // Windows 11 24H2 et plus : le calque est un enfant de Progman.
            var child = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (child != IntPtr.Zero && NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                return child;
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
            return layer;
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
