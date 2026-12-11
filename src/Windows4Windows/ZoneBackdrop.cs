using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Windows4Windows.Services;

namespace Windows4Windows
{
    /// <summary>
    /// Fond d'une zone, dessiné derrière les icônes du bureau.
    /// Même technique que les fonds d'écran animés (Lively) : une fenêtre opaque, rendue translucide en entier
    /// par une transparence globale (SetLayeredWindowAttributes), puis accrochée sous les icônes.
    /// Les coins arrondis sont découpés par une région. Le fond ne reçoit aucun clic : les icônes posées dessus
    /// restent les vraies icônes de Windows. Si le calque est introuvable, le fond est affiché par-dessus
    /// les icônes et laisse passer les clics.
    /// </summary>
    public sealed class ZoneBackdrop : IDisposable
    {
        private const uint LWA_ALPHA = 0x2;

        private readonly HwndSource _source;
        private readonly IntPtr _parent;
        private readonly IntPtr _above;
        private readonly SolidColorBrush _fill = new(Colors.Black);
        private readonly DispatcherTimer _fade = new() { Interval = TimeSpan.FromMilliseconds(16) };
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

            Frame = new Border { Background = _fill, BorderThickness = new Thickness(1) };
            AccentBar = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
            var root = new Grid { Background = _fill };
            root.Children.Add(Frame);
            root.Children.Add(AccentBar);

            // Créée d'abord comme fenêtre indépendante et invisible, avec sa transparence globale,
            // puis accrochée au bureau (l'ordre compte pour certaines versions de Windows).
            var exStyle = NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            if (!IsBehindIcons)
            {
                exStyle |= NativeMethods.WS_EX_TRANSPARENT;
            }
            var parameters = new HwndSourceParameters("Windows4Windows.Fond")
            {
                WindowStyle = NativeMethods.WS_POPUP,
                ExtendedWindowStyle = exStyle,
                Width = 1,
                Height = 1
            };
            _source = new HwndSource(parameters) { RootVisual = root };
            var hwnd = _source.Handle;
            // WPF retire WS_EX_LAYERED à la création : on le remet. Sans lui, Windows 11 24H2+ ne dessine pas
            // une fenêtre enfant de Progman (qui n'a plus de surface de dessin propre).
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
                NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE) | exStyle);
            if (!NativeMethods.SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA))
            {
                Log.Error($"Transparence du fond refusée (erreur Windows {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
            }

            if (IsBehindIcons)
            {
                NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_STYLE,
                    NativeMethods.WS_CHILD | NativeMethods.WS_CLIPSIBLINGS);
                if (NativeMethods.SetParent(hwnd, _parent) == IntPtr.Zero)
                {
                    Log.Error($"SetParent du fond refusé (erreur Windows {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
                }
            }
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNOACTIVATE);

            _fade.Tick += (_, _) => StepFade();
        }

        public Border Frame { get; }
        public Border AccentBar { get; }
        public bool IsBehindIcons { get; }

        /// <summary>Fenêtre du fond (pour le diagnostic).</summary>
        public IntPtr Handle => _source.IsDisposed ? IntPtr.Zero : _source.Handle;

        /// <summary>Rayon des coins, en pixels écran.</summary>
        public int CornerRadiusPx
        {
            get => _radiusPx;
            set
            {
                if (_radiusPx != value)
                {
                    _radiusPx = value;
                    ApplyRegion();
                }
            }
        }

        /// <summary>Le calque a disparu (Explorateur redémarré) : il faut recréer le fond.</summary>
        public bool IsBroken => _source.IsDisposed || (IsBehindIcons && !NativeMethods.IsWindow(_parent));

        /// <summary>Couleur de fond ; son canal alpha devient la transparence de toute la zone (avec un fondu si demandé).</summary>
        public void SetFill(Color color, bool animate)
        {
            _fill.Color = Color.FromRgb(color.R, color.G, color.B);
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
            if (!_source.IsDisposed)
            {
                var alpha = (byte)Math.Round(Math.Max(0, Math.Min(1, _alpha)) * 255);
                NativeMethods.SetLayeredWindowAttributes(_source.Handle, 0, alpha, LWA_ALPHA);
            }
        }

        /// <summary>Place le fond sur l'écran (pixels écran).</summary>
        public void Place(int left, int top, int width, int height)
        {
            if (_source.IsDisposed)
            {
                return;
            }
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
            NativeMethods.SetWindowPos(_source.Handle, insertAfter, origin.X, origin.Y, width, height,
                NativeMethods.SWP_NOACTIVATE | (keepOrder ? NativeMethods.SWP_NOZORDER : 0));
            if (width != _width || height != _height)
            {
                _width = width;
                _height = height;
                ApplyRegion();
            }
        }

        /// <summary>Découpe les coins arrondis (la transparence globale ne permet pas de coins transparents).</summary>
        private void ApplyRegion()
        {
            if (_source.IsDisposed || _width == 0)
            {
                return;
            }
            var d = Math.Max(0, _radiusPx) * 2;
            var region = d == 0
                ? NativeMethods.CreateRectRgn(0, 0, _width, _height)
                : NativeMethods.CreateRoundRectRgn(0, 0, _width + 1, _height + 1, d, d);
            // Windows devient propriétaire de la région : pas de DeleteObject après SetWindowRgn.
            NativeMethods.SetWindowRgn(_source.Handle, region, true);
        }

        public void Dispose()
        {
            _fade.Stop();
            if (!_source.IsDisposed)
            {
                _source.Dispose();
            }
        }
    }
}
