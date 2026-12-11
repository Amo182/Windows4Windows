using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;
using Windows4Windows.Services;

namespace Windows4Windows
{
    /// <summary>
    /// Fond d'une zone, dessiné derrière les icônes du bureau.
    /// Fenêtre Windows simple (sans WPF, qui retire l'option « transparente » indispensable ici), dessinée en GDI :
    /// fond uni, bordure et bandeau de couleur. Toute la fenêtre est rendue translucide par une transparence globale
    /// (SetLayeredWindowAttributes), comme les fonds d'écran animés, puis accrochée sous les icônes.
    /// Les coins arrondis sont découpés par une région. Le fond ne reçoit aucun clic : les icônes posées dessus
    /// restent les vraies icônes de Windows. Si le calque est introuvable, le fond est affiché par-dessus
    /// les icônes et laisse passer les clics.
    /// </summary>
    public sealed class ZoneBackdrop : IDisposable
    {
        private const string ClassName = "Windows4Windows.Fond";
        private const uint LWA_ALPHA = 0x2;
        private const int WM_PAINT = 0x000F;
        private const int WM_ERASEBKGND = 0x0014;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;

        private static readonly Dictionary<IntPtr, ZoneBackdrop> Instances = new();
        private static WndProcDelegate? _wndProc; // gardé en vie : Windows l'appelle
        private static bool _registered;

        private readonly IntPtr _hwnd;
        private readonly IntPtr _parent;
        private readonly IntPtr _above;
        private readonly DispatcherTimer _fade = new() { Interval = TimeSpan.FromMilliseconds(16) };
        private Color _fill = Colors.Black;
        private Color? _border;
        private Color? _accent;
        private double _alpha;
        private double _alphaTarget;
        private int _width;
        private int _height;
        private int _radiusPx;

        public ZoneBackdrop(DesktopLayer.Target target)
        {
            _parent = target.Parent;
            _above = target.Above;
            IsBehindIcons = _parent != IntPtr.Zero;
            Register();

            var exStyle = NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            if (!IsBehindIcons)
            {
                exStyle |= NativeMethods.WS_EX_TRANSPARENT;
            }
            // Créée d'abord comme fenêtre indépendante et invisible, avec sa transparence globale,
            // puis accrochée au bureau (ordre suivi par les fonds d'écran animés).
            _hwnd = Win32.CreateWindowEx(exStyle, ClassName, ClassName, NativeMethods.WS_POPUP,
                0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, Win32.GetModuleHandle(null), IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
            {
                throw new InvalidOperationException($"Création du fond impossible (erreur Windows {Marshal.GetLastWin32Error()})");
            }
            Instances[_hwnd] = this;
            if (!NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, 0, LWA_ALPHA))
            {
                Log.Error($"Transparence du fond refusée (erreur Windows {Marshal.GetLastWin32Error()})");
            }

            if (IsBehindIcons)
            {
                NativeMethods.SetWindowLong(_hwnd, NativeMethods.GWL_STYLE,
                    NativeMethods.WS_CHILD | NativeMethods.WS_CLIPSIBLINGS);
                if (NativeMethods.SetParent(_hwnd, _parent) == IntPtr.Zero)
                {
                    Log.Error($"SetParent du fond refusé (erreur Windows {Marshal.GetLastWin32Error()})");
                }
            }
            NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            _fade.Tick += (_, _) => StepFade();
        }

        public bool IsBehindIcons { get; }

        /// <summary>Fenêtre du fond (pour le diagnostic).</summary>
        public IntPtr Handle => _hwnd;

        /// <summary>Le calque a disparu (Explorateur redémarré) : il faut recréer le fond.</summary>
        public bool IsBroken => !NativeMethods.IsWindow(_hwnd) || (IsBehindIcons && !NativeMethods.IsWindow(_parent));

        /// <summary>Bordure (couleur avec opacité, posée sur le fond), bandeau de couleur en haut, rayon des coins en pixels.</summary>
        public void SetLook(Color? border, Color? accentBar, int radiusPx)
        {
            _border = border;
            _accent = accentBar;
            if (_radiusPx != radiusPx)
            {
                _radiusPx = radiusPx;
                ApplyRegion();
            }
            Win32.InvalidateRect(_hwnd, IntPtr.Zero, true);
        }

        /// <summary>Couleur de fond ; son canal alpha devient la transparence de toute la zone (avec un fondu si demandé).</summary>
        public void SetFill(Color color, bool animate)
        {
            var rgb = Color.FromRgb(color.R, color.G, color.B);
            if (rgb != _fill)
            {
                _fill = rgb;
                Win32.InvalidateRect(_hwnd, IntPtr.Zero, true);
            }
            _alphaTarget = color.A / 255.0;
            if (animate)
            {
                _fade.Start();
            }
            else
            {
                _fade.Stop();
                _alpha = _alphaTarget;
                ApplyAlpha();
            }
        }

        private void StepFade()
        {
            const double step = 1.0 / 11; // environ 180 ms pour un fondu complet
            _alpha = Math.Abs(_alphaTarget - _alpha) <= step ? _alphaTarget : _alpha + Math.Sign(_alphaTarget - _alpha) * step;
            ApplyAlpha();
            if (_alpha == _alphaTarget)
            {
                _fade.Stop();
            }
        }

        private void ApplyAlpha()
        {
            var alpha = (byte)Math.Round(Math.Max(0, Math.Min(1, _alpha)) * 255);
            NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, alpha, LWA_ALPHA);
        }

        /// <summary>Place le fond sur l'écran (pixels écran).</summary>
        public void Place(int left, int top, int width, int height)
        {
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            var origin = new NativeMethods.POINT(left, top);
            if (IsBehindIcons)
            {
                NativeMethods.ScreenToClient(_parent, ref origin);
            }
            // Bureau 24H2+ : juste sous les icônes. Ancien bureau : l'ordre dans le calque n'a pas d'importance.
            var insertAfter = IsBehindIcons ? _above : NativeMethods.HWND_BOTTOM;
            var keepOrder = IsBehindIcons && _above == IntPtr.Zero;
            NativeMethods.SetWindowPos(_hwnd, insertAfter, origin.X, origin.Y, width, height,
                NativeMethods.SWP_NOACTIVATE | (keepOrder ? NativeMethods.SWP_NOZORDER : 0));
            if (width != _width || height != _height)
            {
                _width = width;
                _height = height;
                ApplyRegion();
                Win32.InvalidateRect(_hwnd, IntPtr.Zero, true);
            }
        }

        /// <summary>Découpe les coins arrondis (la transparence globale ne permet pas de coins transparents).</summary>
        private void ApplyRegion()
        {
            if (_width == 0)
            {
                return;
            }
            var d = Math.Max(0, _radiusPx) * 2;
            var region = d == 0
                ? NativeMethods.CreateRectRgn(0, 0, _width, _height)
                : NativeMethods.CreateRoundRectRgn(0, 0, _width + 1, _height + 1, d, d);
            // Windows devient propriétaire de la région : pas de DeleteObject après SetWindowRgn.
            NativeMethods.SetWindowRgn(_hwnd, region, true);
        }

        private void Paint()
        {
            var ps = new Win32.PAINTSTRUCT();
            var hdc = Win32.BeginPaint(_hwnd, ref ps);
            try
            {
                Win32.GetClientRect(_hwnd, out var rect);
                var fill = Win32.CreateSolidBrush(ColorRef(_fill));
                Win32.FillRect(hdc, ref rect, fill);
                Win32.DeleteObject(fill);

                if (_accent is Color accent)
                {
                    var bar = new NativeMethods.RECT { Left = 0, Top = 0, Right = rect.Right, Bottom = 3 };
                    var brush = Win32.CreateSolidBrush(ColorRef(accent));
                    Win32.FillRect(hdc, ref bar, brush);
                    Win32.DeleteObject(brush);
                }

                if (_border is Color border && border.A > 0)
                {
                    // Bordure semi-transparente : mélangée à la couleur du fond.
                    var a = border.A / 255.0;
                    var mixed = Color.FromRgb(
                        (byte)(border.R * a + _fill.R * (1 - a)),
                        (byte)(border.G * a + _fill.G * (1 - a)),
                        (byte)(border.B * a + _fill.B * (1 - a)));
                    var pen = Win32.CreatePen(0, 1, ColorRef(mixed));
                    var oldPen = Win32.SelectObject(hdc, pen);
                    var oldBrush = Win32.SelectObject(hdc, Win32.GetStockObject(5)); // NULL_BRUSH
                    var d = Math.Max(0, _radiusPx) * 2;
                    Win32.RoundRect(hdc, 0, 0, rect.Right, rect.Bottom, d, d);
                    Win32.SelectObject(hdc, oldBrush);
                    Win32.SelectObject(hdc, oldPen);
                    Win32.DeleteObject(pen);
                }
            }
            finally
            {
                Win32.EndPaint(_hwnd, ref ps);
            }
        }

        private static uint ColorRef(Color c) => (uint)(c.R | (c.G << 8) | (c.B << 16));

        public void Dispose()
        {
            _fade.Stop();
            Instances.Remove(_hwnd);
            if (NativeMethods.IsWindow(_hwnd))
            {
                Win32.DestroyWindow(_hwnd);
            }
        }

        // --- Fenêtre Windows « à la main » ---

        private static void Register()
        {
            if (_registered)
            {
                return;
            }
            _wndProc = WndProc;
            var wc = new Win32.WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<Win32.WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = Win32.GetModuleHandle(null),
                lpszClassName = ClassName
            };
            if (Win32.RegisterClassEx(ref wc) == 0)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 1410) // classe déjà enregistrée
                {
                    throw new InvalidOperationException($"Enregistrement de la fenêtre du fond impossible (erreur Windows {error})");
                }
            }
            _registered = true;
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
        {
            switch (msg)
            {
                case WM_PAINT when Instances.TryGetValue(hwnd, out var backdrop):
                    backdrop.Paint();
                    return IntPtr.Zero;
                case WM_ERASEBKGND:
                    return new IntPtr(1);
                case WM_NCHITTEST:
                    return new IntPtr(HTTRANSPARENT);
            }
            return Win32.DefWindowProc(hwnd, msg, wParam, lParam);
        }

        private delegate IntPtr WndProcDelegate(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        private static class Win32
        {
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            public struct WNDCLASSEX
            {
                public uint cbSize;
                public uint style;
                public IntPtr lpfnWndProc;
                public int cbClsExtra;
                public int cbWndExtra;
                public IntPtr hInstance;
                public IntPtr hIcon;
                public IntPtr hCursor;
                public IntPtr hbrBackground;
                public string? lpszMenuName;
                public string lpszClassName;
                public IntPtr hIconSm;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct PAINTSTRUCT
            {
                public IntPtr hdc;
                public int fErase;
                public NativeMethods.RECT rcPaint;
                public int fRestore;
                public int fIncUpdate;
                [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
                public byte[] rgbReserved;
            }

            [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern ushort RegisterClassEx(ref WNDCLASSEX wc);

            [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style,
                int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

            [DllImport("user32.dll")]
            public static extern IntPtr DefWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool DestroyWindow(IntPtr hwnd);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            public static extern IntPtr GetModuleHandle(string? name);

            [DllImport("user32.dll")]
            public static extern IntPtr BeginPaint(IntPtr hwnd, ref PAINTSTRUCT ps);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT ps);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetClientRect(IntPtr hwnd, out NativeMethods.RECT rect);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, [MarshalAs(UnmanagedType.Bool)] bool erase);

            [DllImport("user32.dll")]
            public static extern int FillRect(IntPtr hdc, ref NativeMethods.RECT rect, IntPtr brush);

            [DllImport("gdi32.dll")]
            public static extern IntPtr CreateSolidBrush(uint color);

            [DllImport("gdi32.dll")]
            public static extern IntPtr CreatePen(int style, int width, uint color);

            [DllImport("gdi32.dll")]
            public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

            [DllImport("gdi32.dll")]
            public static extern IntPtr GetStockObject(int index);

            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool RoundRect(IntPtr hdc, int left, int top, int right, int bottom, int width, int height);

            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool DeleteObject(IntPtr obj);
        }
    }
}
