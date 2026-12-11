using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Windows4Windows.Models;
using Windows4Windows.Services;

namespace Windows4Windows
{
    /// <summary>
    /// Barre de titre d'une zone : déplacer, élargir, renommer, menu.
    /// Le fond de la zone (<see cref="ZoneBackdrop"/>) est dessiné derrière les icônes du bureau,
    /// et les icônes rangées sont les vraies icônes de Windows, placées par <see cref="FenceManager"/>.
    /// Comportements de fenêtre classique bloqués : pas d'agrandissement, pas de réduction, pas d'ancrage Snap.
    /// </summary>
    public partial class FenceWindow : Window
    {
        public const double TitleHeight = 28;

        private readonly FenceManager _manager;

        private bool _dragging;
        private Point _dragOffset;
        private bool _hover;
        private string _style = FenceStyles.Classic;
        private Color _fillColor = Color.FromArgb(0x99, 0x20, 0x20, 0x20);

        public FenceWindow(FenceConfig config, FenceManager manager)
        {
            InitializeComponent();
            Config = config;
            _manager = manager;

            Title = config.Title;
            Width = Math.Max(MinWidth, config.Width);
            Left = config.Left;
            Top = config.Top;
            KeepOnScreen();

            LocationChanged += (_, _) => OnBoundsChanged();
            SizeChanged += (_, _) => OnBoundsChanged();
        }

        public FenceConfig Config { get; }

        /// <summary>Fond de la zone, derrière les icônes (recréé si l'Explorateur redémarre).</summary>
        public ZoneBackdrop? Backdrop { get; set; }

        /// <summary>Hauteur du corps de la zone (sous la barre de titre), en pixels écran, calculée d'après les icônes.</summary>
        public int BodyHeightPx { get; set; }

        /// <summary>Autorise la fermeture (suppression de la zone ou arrêt de l'app).</summary>
        public bool AllowClose { get; set; }

        /// <summary>Facteur pixels / unités WPF.</summary>
        public double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

        /// <summary>Rectangle complet de la zone (barre de titre + corps), en pixels écran.</summary>
        internal NativeMethods.RECT BoundsPx
        {
            get
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                NativeMethods.RECT rect;
                if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out rect))
                {
                    var s = Scale;
                    rect = new NativeMethods.RECT
                    {
                        Left = (int)Math.Round(Left * s),
                        Top = (int)Math.Round(Top * s),
                        Right = (int)Math.Round((Left + Width) * s)
                    };
                }
                rect.Bottom = rect.Top + (int)Math.Round(TitleHeight * Scale) + BodyHeightPx;
                return rect;
            }
        }

        /// <summary>Rectangle complet de la zone en unités WPF (pour l'aimantation entre zones).</summary>
        public Rect BoundsDip => new(Left, Top, ActualWidth > 0 ? ActualWidth : Width, TitleHeight + BodyHeightPx / Scale);

        private void OnBoundsChanged()
        {
            if (WindowState != WindowState.Normal)
            {
                return;
            }
            Config.Left = Left;
            Config.Top = Top;
            Config.Width = ActualWidth > 0 ? ActualWidth : Width;
            _manager.OnZoneMoved(this, _dragging);
        }

        /// <summary>Si la zone est hors de l'écran (écran débranché), on la ramène.</summary>
        private void KeepOnScreen()
        {
            var left = SystemParameters.VirtualScreenLeft;
            var top = SystemParameters.VirtualScreenTop;
            var right = left + SystemParameters.VirtualScreenWidth;
            var bottom = top + SystemParameters.VirtualScreenHeight;
            if (Left + 40 > right || Left + Width < left + 40 || Top + 20 > bottom || Top < top)
            {
                Left = 80;
                Top = 80;
            }
        }

        public void SetCount(int count) => CountText.Text = count.ToString(System.Globalization.CultureInfo.CurrentCulture);

        // --- Menu de la barre de titre ---

        private void TitleMenu_Opened(object sender, RoutedEventArgs e)
        {
            BuildColorMenu();
            foreach (var entry in SortMenu.Items.OfType<MenuItem>())
            {
                entry.IsChecked = (entry.Tag as string) == Config.SortBy;
            }
        }

        private void Rename_Click(object sender, RoutedEventArgs e) => BeginRename();

        private void Settings_Click(object sender, RoutedEventArgs e) => _manager.OpenSettings();

        private void NewFence_Click(object sender, RoutedEventArgs e) => _manager.CreateFence();

        private void Sort_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem { Tag: string sort })
            {
                _manager.SetSort(Config, sort);
            }
        }

        private void Release_Click(object sender, RoutedEventArgs e) => _manager.ReleaseItems(Config);

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            var message = Config.Items.Count == 0
                ? $"Supprimer la zone « {Config.Title} » ?"
                : $"Supprimer la zone « {Config.Title} » ?\n\nLes icônes restent sur le bureau, à leur place.";
            if (MessageBox.Show(message, "Windows4Windows", MessageBoxButton.YesNo, MessageBoxImage.Question)
                == MessageBoxResult.Yes)
            {
                _manager.DeleteFence(Config);
            }
        }

        // --- Renommage directement dans la barre de titre ---

        private void BeginRename()
        {
            TitleEdit.Text = Config.Title;
            TitleText.Visibility = Visibility.Hidden;
            TitleEdit.Visibility = Visibility.Visible;
            Activate();
            TitleEdit.Focus();
            Keyboard.Focus(TitleEdit);
            TitleEdit.SelectAll();
        }

        private void EndRename(bool commit)
        {
            if (!TitleEdit.IsVisible)
            {
                return;
            }
            var value = TitleEdit.Text.Trim();
            TitleEdit.Visibility = Visibility.Collapsed;
            TitleText.Visibility = Visibility.Visible;
            if (commit && value.Length > 0 && value != Config.Title)
            {
                Config.Title = value;
                Title = value;
                RefreshTitle();
                _manager.RequestSave();
            }
        }

        private void TitleEdit_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                EndRename(true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                EndRename(false);
                e.Handled = true;
            }
        }

        private void TitleEdit_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => EndRename(true);

        // --- Apparence ---

        /// <summary>Applique le style visuel choisi (Classique, Acrylique, Minimaliste, Cartes) et la couleur de la zone.</summary>
        public void ApplySettings(AppSettings settings)
        {
            _style = FenceStyles.All.Contains(settings.Style) ? settings.Style : FenceStyles.Classic;
            var radius = Math.Max(0, Math.Min(20, settings.CornerRadius));
            var accent = Config.AccentColor != null ? ParseColor(Config.AccentColor) : (Color?)null;
            var white = Colors.White;

            TitleBar.CornerRadius = new CornerRadius(radius, radius, 0, 0);
            TitleBar.BorderThickness = new Thickness(0);
            AccentDot.Visibility = Visibility.Collapsed;
            TitleText.HorizontalAlignment = HorizontalAlignment.Left;
            TitleText.FontWeight = FontWeights.SemiBold;
            CountBadge.Visibility = settings.ShowCount ? Visibility.Visible : Visibility.Collapsed;

            var frameBrush = (Brush)Brushes.Transparent;
            var frameThickness = new Thickness(1);
            var showAccentBar = false;
            var accentBar = Colors.Transparent;

            switch (_style)
            {
                case FenceStyles.Acrylic:
                    frameBrush = new SolidColorBrush(WithAlpha(white, 0.25));
                    TitleBar.Background = new SolidColorBrush(accent.HasValue ? WithAlpha(accent.Value, 0.4) : WithAlpha(white, 0.12));
                    TitleBar.BorderThickness = new Thickness(0, 0, 0, 1);
                    TitleBar.BorderBrush = new SolidColorBrush(WithAlpha(white, 0.15));
                    break;

                case FenceStyles.Minimal:
                    TitleBar.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // presque invisible, mais cliquable
                    TitleBar.BorderThickness = new Thickness(0, 0, 0, 1);
                    TitleBar.BorderBrush = new SolidColorBrush(accent ?? WithAlpha(white, 0.6));
                    TitleBar.CornerRadius = new CornerRadius(0);
                    TitleText.FontWeight = FontWeights.Normal;
                    CountBadge.Visibility = Visibility.Collapsed;
                    frameThickness = new Thickness(0);
                    break;

                case FenceStyles.Cards:
                    var cardAccent = accent ?? DefaultAccent();
                    frameThickness = new Thickness(0);
                    TitleBar.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
                    AccentDot.Background = new SolidColorBrush(cardAccent);
                    AccentDot.Visibility = Visibility.Visible;
                    showAccentBar = true;
                    accentBar = cardAccent;
                    break;

                default: // Classique
                    frameBrush = new SolidColorBrush(WithAlpha(white, 0.33));
                    TitleBar.Background = new SolidColorBrush(accent.HasValue ? WithAlpha(accent.Value, 0.55) : WithAlpha(white, 0.2));
                    TitleText.HorizontalAlignment = HorizontalAlignment.Center;
                    TitleText.FontWeight = FontWeights.Normal;
                    break;
            }

            _fillColor = ParseColor(settings.Color);
            if (Backdrop != null)
            {
                Backdrop.Frame.CornerRadius = new CornerRadius(radius);
                Backdrop.CornerRadiusPx = (int)Math.Round(radius * Scale);
                Backdrop.Frame.BorderBrush = frameBrush;
                Backdrop.Frame.BorderThickness = frameThickness;
                Backdrop.AccentBar.CornerRadius = new CornerRadius(radius, radius, 0, 0);
                Backdrop.AccentBar.Background = new SolidColorBrush(accentBar);
                Backdrop.AccentBar.Visibility = showAccentBar ? Visibility.Visible : Visibility.Collapsed;
                Backdrop.SetFill(WithAlpha(_fillColor, TargetOpacity(settings)), false);
            }
            RefreshTitle();
        }

        /// <summary>La souris entre ou sort de la zone : le fond change d'opacité.</summary>
        public void SetHover(bool hover)
        {
            if (_hover == hover)
            {
                return;
            }
            _hover = hover;
            Backdrop?.SetFill(WithAlpha(_fillColor, TargetOpacity(_manager.Settings)), true);
        }

        private double TargetOpacity(AppSettings settings)
        {
            if (_hover && settings.HoverEnabled)
            {
                return settings.HoverOpacity;
            }
            // Minimaliste : pas de fond au repos.
            return _style == FenceStyles.Minimal ? 0 : settings.Opacity;
        }

        /// <summary>Couleur d'accent par défaut du style Cartes : différente pour chaque zone, stable d'un lancement à l'autre.</summary>
        private Color DefaultAccent()
        {
            string[] palette = { "#4FC3F7", "#FFB74D", "#81C784", "#BA68C8", "#E57373", "#4DB6AC", "#F06292", "#AED581" };
            // Hachage simple et stable (string.GetHashCode change à chaque lancement).
            var hash = Config.Id.Aggregate(17, (h, c) => unchecked(h * 31 + c)) & 0x7fffffff;
            return ParseColor(palette[hash % palette.Length]);
        }

        private void RefreshTitle()
        {
            TitleText.Text = _style == FenceStyles.Minimal ? Config.Title.ToUpperInvariant() : Config.Title;
        }

        // --- Couleur de la zone (menu clic droit) ---

        private static readonly (string Name, string Hex)[] ZoneColors =
        {
            ("Bleu", "#4FC3F7"), ("Orange", "#FFB74D"), ("Vert", "#81C784"), ("Violet", "#BA68C8"),
            ("Rouge", "#E57373"), ("Turquoise", "#4DB6AC"), ("Rose", "#F06292"), ("Gris", "#9E9E9E")
        };

        private void BuildColorMenu()
        {
            ColorMenu.Items.Clear();
            var none = new MenuItem { Header = "Couleur du style (par défaut)", IsCheckable = true, IsChecked = Config.AccentColor == null };
            none.Click += (_, _) => _manager.SetFenceColor(Config, null);
            ColorMenu.Items.Add(none);
            ColorMenu.Items.Add(new Separator());
            foreach (var (name, hex) in ZoneColors)
            {
                var item = new MenuItem
                {
                    Header = name,
                    IsCheckable = true,
                    IsChecked = string.Equals(Config.AccentColor, hex, StringComparison.OrdinalIgnoreCase),
                    Icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(ParseColor(hex)) }
                };
                item.Click += (_, _) => _manager.SetFenceColor(Config, hex);
                ColorMenu.Items.Add(item);
            }
        }

        public static Color ParseColor(string value)
        {
            try
            {
                if (ColorConverter.ConvertFromString(value) is Color color)
                {
                    return color;
                }
            }
            catch (FormatException)
            {
            }
            return Color.FromRgb(0x20, 0x20, 0x20);
        }

        private static Color WithAlpha(Color color, double opacity) =>
            Color.FromArgb((byte)Math.Round(Math.Max(0, Math.Min(1, opacity)) * 255), color.R, color.G, color.B);

        /// <summary>Zones de travail des écrans (sans la barre des tâches), en unités WPF.</summary>
        private IEnumerable<Rect> ScreenAreas()
        {
            var scale = Scale;
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                var area = screen.WorkingArea;
                yield return new Rect(area.Left / scale, area.Top / scale, area.Width / scale, area.Height / scale);
            }
        }

        // --- Fenêtre ---

        protected override void OnClosing(CancelEventArgs e)
        {
            // Alt+F4 ne ferme pas une zone : on passe par « Supprimer la zone ».
            if (!AllowClose)
            {
                e.Cancel = true;
            }
            base.OnClosing(e);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            var hwnd = new WindowInteropHelper(this).Handle;

            // Retirer les boutons agrandir/réduire : désactive aussi l'ancrage Snap
            // et les raccourcis Windows+Flèches.
            var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_STYLE,
                style & ~(NativeMethods.WS_MAXIMIZEBOX | NativeMethods.WS_MINIMIZEBOX));

            // Masquer la zone d'Alt+Tab.
            var exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
                (exStyle | NativeMethods.WS_EX_TOOLWINDOW) & ~NativeMethods.WS_EX_APPWINDOW);

            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            SendToBottom(hwnd);
        }

        protected override void OnStateChanged(EventArgs e)
        {
            // Filet de sécurité : la zone reste toujours à sa taille normale.
            if (WindowState != WindowState.Normal)
            {
                WindowState = WindowState.Normal;
            }
            base.OnStateChanged(e);
        }

        // --- Déplacement par la barre de titre, géré par l'app ---

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (TitleEdit.IsVisible)
            {
                return;
            }
            if (e.ClickCount == 2)
            {
                TitleBar.ReleaseMouseCapture();
                BeginRename();
                e.Handled = true;
                return;
            }
            _dragOffset = e.GetPosition(this);
            _dragging = TitleBar.CaptureMouse();
            e.Handled = true;
        }

        private void TitleBar_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging)
            {
                return;
            }

            // Position de la souris à l'écran, convertie en unités WPF.
            var screen = PointToScreen(e.GetPosition(this));
            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget != null)
            {
                screen = source.CompositionTarget.TransformFromDevice.Transform(screen);
            }

            var left = screen.X - _dragOffset.X;
            var top = screen.Y - _dragOffset.Y;

            // Maintenir Alt pendant le déplacement désactive l'aimantation.
            if (_manager.Settings.SnapToEdges && (Keyboard.Modifiers & ModifierKeys.Alt) == 0)
            {
                var size = BoundsDip.Size;
                var snapped = Snapping.SnapPosition(left, top, size, _manager.OtherFenceBounds(this), ScreenAreas());
                left = snapped.X;
                top = snapped.Y;
            }
            Left = left;
            Top = top;
        }

        private void TitleBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            TitleBar.ReleaseMouseCapture();
            e.Handled = true;
        }

        private void TitleBar_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                _manager.OnZoneMoved(this, false);
            }
        }

        // --- Rester derrière les autres fenêtres et bloquer les comportements de fenêtre classique ---

        /// <summary>Pendant l'élargissement, cale la largeur sur la grille des icônes du bureau (Alt pour désactiver).</summary>
        private void SnapSizing(int edge, IntPtr lParam)
        {
            var rect = Marshal.PtrToStructure<NativeMethods.RECT>(lParam);
            var px = _manager.SnapWidthPx(this, rect.Right - rect.Left);
            if (edge == NativeMethods.WMSZ_LEFT || edge == NativeMethods.WMSZ_TOPLEFT || edge == NativeMethods.WMSZ_BOTTOMLEFT)
            {
                rect.Left = rect.Right - px;
            }
            else
            {
                rect.Right = rect.Left + px;
            }
            Marshal.StructureToPtr(rect, lParam, false);
        }

        private static void SendToBottom(IntPtr hwnd)
        {
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case NativeMethods.WM_WINDOWPOSCHANGING:
                    // Chaque fois que Windows veut changer l'ordre d'empilement de la zone,
                    // on la renvoie tout en bas pour qu'elle reste "posée" sur le bureau.
                    var pos = Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
                    if ((pos.flags & NativeMethods.SWP_NOZORDER) == 0)
                    {
                        pos.hwndInsertAfter = NativeMethods.HWND_BOTTOM;
                        Marshal.StructureToPtr(pos, lParam, false);
                    }
                    break;

                case NativeMethods.WM_SIZING:
                    if (_manager.Settings.SnapToGrid && (Keyboard.Modifiers & ModifierKeys.Alt) == 0)
                    {
                        SnapSizing(wParam.ToInt32(), lParam);
                        handled = true;
                        return new IntPtr(1);
                    }
                    break;

                case NativeMethods.WM_NCLBUTTONDBLCLK:
                    // Double-clic sur un bord : Windows agrandirait la zone.
                    handled = true;
                    break;

                case NativeMethods.WM_SYSCOMMAND:
                    var command = wParam.ToInt64() & 0xFFF0;
                    if (command == NativeMethods.SC_MAXIMIZE || command == NativeMethods.SC_MINIMIZE)
                    {
                        handled = true;
                    }
                    break;
            }
            return IntPtr.Zero;
        }
    }
}
