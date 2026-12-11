using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Windows4Windows.Services;

namespace Windows4Windows
{
    /// <summary>
    /// Fond d'une zone, dessiné derrière les icônes du bureau (dans le calque WorkerW).
    /// Il ne reçoit aucun clic : les icônes posées dessus restent les vraies icônes de Windows.
    /// Si le calque est introuvable, le fond est affiché par-dessus les icônes et laisse passer les clics.
    /// </summary>
    public sealed class ZoneBackdrop : IDisposable
    {
        private readonly HwndSource _source;
        private readonly IntPtr _parent;
        private readonly IntPtr _above;
        private readonly SolidColorBrush _fill = new(Colors.Transparent);

        public ZoneBackdrop(DesktopLayer.Target target)
        {
            var layer = target.Parent;
            _parent = layer;
            _above = target.Above;
            Frame = new Border { Background = _fill, BorderThickness = new Thickness(1) };
            AccentBar = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
            var root = new Grid();
            root.Children.Add(Frame);
            root.Children.Add(AccentBar);

            var behindIcons = layer != IntPtr.Zero;
            var parameters = new HwndSourceParameters("Windows4Windows.Fond")
            {
                ParentWindow = layer,
                WindowStyle = behindIcons
                    ? NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_CLIPSIBLINGS
                    : NativeMethods.WS_POPUP | NativeMethods.WS_VISIBLE,
                ExtendedWindowStyle = behindIcons
                    ? 0
                    : NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT,
                UsesPerPixelTransparency = true,
                Width = 1,
                Height = 1
            };
            _source = new HwndSource(parameters) { RootVisual = root };
            if (_source.CompositionTarget != null)
            {
                _source.CompositionTarget.BackgroundColor = Colors.Transparent;
            }
            IsBehindIcons = behindIcons;
            if (behindIcons)
            {
                // Le style WS_CHILD peut être retiré par WPF à la création : on le garantit.
                var style = NativeMethods.GetWindowLong(_source.Handle, NativeMethods.GWL_STYLE);
                NativeMethods.SetWindowLong(_source.Handle, NativeMethods.GWL_STYLE,
                    (style | NativeMethods.WS_CHILD) & ~NativeMethods.WS_POPUP);
                if (NativeMethods.GetParent(_source.Handle) != layer)
                {
                    NativeMethods.SetParent(_source.Handle, layer);
                }
            }
        }

        public Border Frame { get; }
        public Border AccentBar { get; }
        public bool IsBehindIcons { get; }
        public IntPtr Parent => _parent;

        /// <summary>Le calque a disparu (Explorateur redémarré) : il faut recréer le fond.</summary>
        public bool IsBroken => _source.IsDisposed || (IsBehindIcons && !NativeMethods.IsWindow(_parent));

        /// <summary>Couleur de fond, avec un fondu.</summary>
        public void SetFill(Color color, bool animate)
        {
            if (animate)
            {
                _fill.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, TimeSpan.FromMilliseconds(180)));
            }
            else
            {
                _fill.BeginAnimation(SolidColorBrush.ColorProperty, null);
                _fill.Color = color;
            }
        }

        /// <summary>Place le fond sur l'écran (pixels écran).</summary>
        public void Place(int left, int top, int width, int height)
        {
            if (_source.IsDisposed)
            {
                return;
            }
            var origin = new NativeMethods.POINT(left, top);
            if (IsBehindIcons)
            {
                NativeMethods.ScreenToClient(_parent, ref origin);
            }
            // Bureau 24H2+ : juste sous les icônes. Ancien bureau : l'ordre dans le calque n'a pas d'importance.
            var insertAfter = IsBehindIcons ? _above : NativeMethods.HWND_BOTTOM;
            var keepOrder = IsBehindIcons && _above == IntPtr.Zero;
            NativeMethods.SetWindowPos(_source.Handle, insertAfter,
                origin.X, origin.Y, Math.Max(1, width), Math.Max(1, height),
                NativeMethods.SWP_NOACTIVATE | (keepOrder ? NativeMethods.SWP_NOZORDER : 0));
        }

        public void Dispose()
        {
            if (!_source.IsDisposed)
            {
                _source.Dispose();
            }
        }
    }
}
