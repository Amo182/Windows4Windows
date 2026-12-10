using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Windows4Windows.Services
{
    /// <summary>Récupère l'icône et le nom affichés par l'Explorateur pour un fichier ou un dossier.</summary>
    public static class ShellIcons
    {
        public static ImageSource? GetIcon(string path)
        {
            var info = new NativeMethods.SHFILEINFO();
            var result = NativeMethods.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info),
                NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);
            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                NativeMethods.DestroyIcon(info.hIcon);
            }
        }

        public static string GetDisplayName(string path)
        {
            var info = new NativeMethods.SHFILEINFO();
            var result = NativeMethods.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info),
                NativeMethods.SHGFI_DISPLAYNAME);
            if (result != IntPtr.Zero && !string.IsNullOrEmpty(info.szDisplayName))
            {
                return info.szDisplayName;
            }
            return Path.GetFileName(path);
        }
    }
}
