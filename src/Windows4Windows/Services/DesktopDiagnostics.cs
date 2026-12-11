using System;
using System.Collections.Generic;
using System.Text;

namespace Windows4Windows.Services
{
    /// <summary>
    /// Écrit dans le journal l'organisation des fenêtres du bureau Windows (Progman, icônes, calques, fonds des zones),
    /// pour comprendre à distance pourquoi un fond de zone ne s'affiche pas.
    /// </summary>
    internal static class DesktopDiagnostics
    {
        public static void Write(IEnumerable<(string Name, IntPtr Backdrop, NativeMethods.RECT Zone)> zones,
            NativeMethods.POINT spacing, IntPtr iconsWindow)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Diagnostic du bureau — Windows {Environment.OSVersion.Version}, espacement des icônes {spacing.X}x{spacing.Y}");

                var progman = NativeMethods.FindWindow("Progman", null);
                sb.AppendLine("Progman : " + Describe(progman));
                sb.AppendLine("  Enfants de Progman, du premier plan vers l'arrière :");
                var child = NativeMethods.GetWindow(progman, NativeMethods.GW_CHILD);
                var guard = 0;
                while (child != IntPtr.Zero && guard++ < 50)
                {
                    sb.AppendLine("  - " + Describe(child));
                    child = NativeMethods.GetWindow(child, NativeMethods.GW_HWNDNEXT);
                }

                sb.AppendLine("Icônes : " + Describe(iconsWindow) + ", parent " + Describe(NativeMethods.GetParent(iconsWindow)));

                foreach (var (name, backdrop, zone) in zones)
                {
                    sb.AppendLine($"Zone « {name} » attendue en {zone.Left},{zone.Top} → {zone.Right},{zone.Bottom}");
                    sb.AppendLine("  fond : " + Describe(backdrop) + ", parent " + Describe(NativeMethods.GetParent(backdrop)));
                }
                Log.Info(sb.ToString().TrimEnd());
            }
            catch (Exception ex)
            {
                Log.Error("Diagnostic du bureau impossible", ex);
            }
        }

        private static string Describe(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return "(aucune)";
            }
            var name = new StringBuilder(128);
            NativeMethods.GetClassName(hwnd, name, name.Capacity);
            NativeMethods.GetWindowRect(hwnd, out var r);
            var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
            var exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            var text = $"{name} 0x{hwnd.ToInt64():X} [{r.Left},{r.Top} → {r.Right},{r.Bottom}] " +
                       $"visible={NativeMethods.IsWindowVisible(hwnd)} style=0x{style:X8} ex=0x{exStyle:X8}";
            if ((exStyle & NativeMethods.WS_EX_LAYERED) != 0 &&
                NativeMethods.GetLayeredWindowAttributes(hwnd, out _, out var alpha, out var flags))
            {
                text += $" alpha={alpha} lwa=0x{flags:X}";
            }
            return text;
        }
    }
}
