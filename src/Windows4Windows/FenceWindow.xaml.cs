using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Windows4Windows.Models;
using Windows4Windows.Services;

namespace Windows4Windows
{
    /// <summary>
    /// Une zone de bureau : fenêtre sans bordure, déplaçable par sa barre de titre,
    /// étirable par ses bords, toujours placée derrière les autres fenêtres
    /// et absente de la barre des tâches et d'Alt+Tab.
    /// Elle ne se comporte pas comme une fenêtre classique : pas d'agrandissement,
    /// pas de réduction, pas d'ancrage automatique (Snap) de Windows.
    /// </summary>
    public partial class FenceWindow : Window
    {
        private const string DragSourceFormat = "Windows4Windows.FenceId";

        private readonly FenceManager _manager;
        private readonly ObservableCollection<DesktopItem> _items = new();

        private bool _dragging;
        private Point _dragOffset;

        private Point _itemDragStart;
        private DesktopItem? _itemDragCandidate;

        public FenceWindow(FenceConfig config, FenceManager manager)
        {
            InitializeComponent();
            Config = config;
            _manager = manager;

            Title = config.Title;
            Width = config.Width;
            Height = config.Height;
            Left = config.Left;
            Top = config.Top;
            KeepOnScreen();

            foreach (var path in config.Items)
            {
                _items.Add(new DesktopItem(path));
            }
            ItemsList.ItemsSource = _items;
            _view = System.Windows.Data.CollectionViewSource.GetDefaultView(_items);
            _view.Filter = MatchesSearch;
            ApplySort();
            _renameTimer.Tick += RenameTimer_Tick;
            Deactivated += (_, _) =>
            {
                if (!_items.Any(i => i.IsRenaming))
                {
                    ClearSelection();
                }
            };
            UpdateEmptyHint();
            ApplySettings(manager.Settings);
            ApplyCollapsed();

            LocationChanged += (_, _) => RememberBounds();
            SizeChanged += (_, _) => RememberBounds();
        }

        public FenceConfig Config { get; }

        /// <summary>Autorise la fermeture (suppression de la zone ou arrêt de l'app).</summary>
        public bool AllowClose { get; set; }

        // --- Icônes affichées ---

        public void AddItem(string path)
        {
            if (_items.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            _items.Add(new DesktopItem(path));
            UpdateEmptyHint();
        }

        public void RemoveItem(string path)
        {
            var item = _items.FirstOrDefault(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
            if (item != null)
            {
                _items.Remove(item);
            }
            UpdateEmptyHint();
        }

        public void ReplaceItem(string oldPath, string newPath)
        {
            var index = _items.ToList().FindIndex(i => string.Equals(i.Path, oldPath, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                var selected = _items[index].IsSelected;
                _items[index] = new DesktopItem(newPath) { IsSelected = selected };
            }
        }

        private void UpdateEmptyHint()
        {
            var searching = SearchBox.Text.Trim().Length > 0;
            var visibleCount = searching ? _items.Count(i => MatchesSearch(i)) : _items.Count;
            EmptyHint.Text = searching ? "Aucun résultat" : "Glissez des icônes du bureau ici";
            EmptyHint.Visibility = visibleCount == 0 ? Visibility.Visible : Visibility.Collapsed;
            CountText.Text = searching ? $"{visibleCount}/{_items.Count}" : _items.Count.ToString(CultureInfo.CurrentCulture);
        }

        // --- Recherche dans la zone ---

        private ICollectionView _view = null!;
        private bool _overflowing;

        private bool MatchesSearch(object obj)
        {
            var text = SearchBox.Text.Trim();
            if (text.Length == 0 || obj is not DesktopItem item)
            {
                return true;
            }
            // Sans tenir compte des majuscules ni des accents : « ecran » trouve « Écran ».
            return CultureInfo.CurrentCulture.CompareInfo.IndexOf(item.DisplayName, text,
                CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        }

        private void ItemsScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            // La zone est « surchargée » quand toutes ses icônes ne tiennent pas sans faire défiler.
            if (SearchBox.Text.Length == 0)
            {
                _overflowing = ItemsScroll.ExtentHeight > ItemsScroll.ViewportHeight + 1;
            }
            UpdateSearchVisibility();
        }

        private void UpdateSearchVisibility()
        {
            var show = _overflowing || SearchBox.Text.Length > 0;
            SearchPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SearchBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // La zone ne prend pas le focus d'elle-même : on l'active pour pouvoir taper.
            Activate();
            SearchBox.Focus();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _view?.Refresh();
            UpdateEmptyHint();
            UpdateSearchVisibility();
        }

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                SearchBox.Clear();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                // Entrée ouvre le premier résultat.
                var first = _view.Cast<DesktopItem>().FirstOrDefault();
                if (first != null)
                {
                    Open(first.Path);
                }
                e.Handled = true;
            }
        }

        // --- Position et taille ---

        private void RememberBounds()
        {
            if (WindowState != WindowState.Normal)
            {
                return;
            }
            Config.Left = Left;
            Config.Top = Top;
            Config.Width = ActualWidth > 0 ? ActualWidth : Width;
            // Zone repliée : on garde sa hauteur dépliée.
            if (!Config.Collapsed && !_applyingCollapse)
            {
                Config.Height = ActualHeight > 0 ? ActualHeight : Height;
            }
            _manager.RequestSave();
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

        // --- Menu de la barre de titre ---

        private void TitleMenu_Opened(object sender, RoutedEventArgs e)
        {
            BuildColorMenu();
            foreach (var entry in SortMenu.Items.OfType<MenuItem>())
            {
                entry.IsChecked = (entry.Tag as string) == Config.SortBy;
            }
            CollapseMenuItem.Header = Config.Collapsed ? "Déplier la zone" : "Replier la zone";
            DeleteMenuItem.IsEnabled = _manager.CanDelete(Config);
            DeleteMenuItem.ToolTip = DeleteMenuItem.IsEnabled
                ? null
                : "Cette zone recueille les icônes du bureau tant que le bureau Windows est masqué.";
        }

        private void Rename_Click(object sender, RoutedEventArgs e) => BeginRename();

        private void Settings_Click(object sender, RoutedEventArgs e) => _manager.OpenSettings();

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

        private SolidColorBrush _background = new(Color.FromArgb(0x99, 0x20, 0x20, 0x20));
        private bool _mouseInside;

        private string _style = FenceStyles.Classic;

        /// <summary>Applique le style visuel choisi (Classique, Acrylique, Minimaliste, Cartes) et la couleur de la zone.</summary>
        public void ApplySettings(AppSettings settings)
        {
            _style = FenceStyles.All.Contains(settings.Style) ? settings.Style : FenceStyles.Classic;
            var radius = Math.Max(0, Math.Min(20, settings.CornerRadius));
            var accent = Config.AccentColor != null ? ParseColor(Config.AccentColor) : (Color?)null;
            var white = Colors.White;

            Frame.CornerRadius = new CornerRadius(radius);
            TitleBar.CornerRadius = new CornerRadius(radius, radius, 0, 0);
            TitleBar.BorderThickness = new Thickness(0);
            Frame.BorderThickness = new Thickness(1);
            AccentBar.Visibility = Visibility.Collapsed;
            AccentDot.Visibility = Visibility.Collapsed;
            TitleText.HorizontalAlignment = HorizontalAlignment.Left;
            TitleText.FontWeight = FontWeights.SemiBold;
            CountBadge.Visibility = settings.ShowCount ? Visibility.Visible : Visibility.Collapsed;

            switch (_style)
            {
                case FenceStyles.Acrylic:
                    Frame.BorderBrush = new SolidColorBrush(WithAlpha(white, 0.18));
                    TitleBar.Background = new SolidColorBrush(accent.HasValue ? WithAlpha(accent.Value, 0.35) : WithAlpha(white, 0.06));
                    TitleBar.BorderThickness = new Thickness(0, 0, 0, 1);
                    TitleBar.BorderBrush = new SolidColorBrush(WithAlpha(white, 0.10));
                    break;

                case FenceStyles.Minimal:
                    Frame.BorderBrush = Brushes.Transparent;
                    TitleBar.Background = Brushes.Transparent;
                    TitleBar.BorderThickness = new Thickness(0, 0, 0, 1);
                    TitleBar.BorderBrush = new SolidColorBrush(accent ?? WithAlpha(white, 0.6));
                    TitleBar.CornerRadius = new CornerRadius(0);
                    TitleText.FontWeight = FontWeights.Normal;
                    CountBadge.Visibility = Visibility.Collapsed;
                    break;

                case FenceStyles.Cards:
                    var cardAccent = accent ?? DefaultAccent();
                    Frame.BorderThickness = new Thickness(0);
                    TitleBar.Background = Brushes.Transparent;
                    AccentBar.Background = new SolidColorBrush(cardAccent);
                    AccentBar.CornerRadius = new CornerRadius(radius, radius, 0, 0);
                    AccentBar.Visibility = Visibility.Visible;
                    AccentDot.Background = new SolidColorBrush(cardAccent);
                    AccentDot.Visibility = Visibility.Visible;
                    break;

                default: // Classique
                    Frame.BorderBrush = new SolidColorBrush(WithAlpha(white, 0.33));
                    TitleBar.Background = new SolidColorBrush(accent.HasValue ? WithAlpha(accent.Value, 0.55) : WithAlpha(white, 0.2));
                    TitleText.HorizontalAlignment = HorizontalAlignment.Center;
                    TitleText.FontWeight = FontWeights.Normal;
                    break;
            }

            _background = new SolidColorBrush(WithAlpha(ParseColor(settings.Color), TargetOpacity(settings)));
            Frame.Background = _background;
            RefreshTitle();
            ApplyBlur();
        }

        /// <summary>Couleur d'accent par défaut du style Cartes : différente pour chaque zone, stable d'un lancement à l'autre.</summary>
        private Color DefaultAccent()
        {
            string[] palette = { "#4FC3F7", "#FFB74D", "#81C784", "#BA68C8", "#E57373", "#4DB6AC", "#F06292", "#AED581" };
            // Hachage simple et stable (string.GetHashCode change à chaque lancement).
            var hash = Config.Id.Aggregate(17, (h, c) => unchecked(h * 31 + c)) & 0x7fffffff;
            var index = hash % palette.Length;
            return ParseColor(palette[index]);
        }

        private void RefreshTitle()
        {
            TitleText.Text = _style == FenceStyles.Minimal ? Config.Title.ToUpperInvariant() : Config.Title;
        }

        /// <summary>Flou du fond d'écran derrière la zone (style Acrylique), désactivé pour les autres styles.</summary>
        private void ApplyBlur()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return; // Appliqué plus tard, dans OnSourceInitialized.
            }
            var enable = _style == FenceStyles.Acrylic;
            try
            {
                var policy = new NativeMethods.AccentPolicy
                {
                    AccentState = enable ? NativeMethods.ACCENT_ENABLE_BLURBEHIND : NativeMethods.ACCENT_DISABLED
                };
                var size = Marshal.SizeOf(policy);
                var ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(policy, ptr, false);
                    var data = new NativeMethods.WindowCompositionAttributeData
                    {
                        Attribute = NativeMethods.WCA_ACCENT_POLICY,
                        Data = ptr,
                        SizeOfData = size
                    };
                    NativeMethods.SetWindowCompositionAttribute(hwnd, ref data);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }

                // Windows 11 : coins arrondis par le système pour que le flou suive la forme de la zone.
                var corner = enable ? NativeMethods.DWMWCP_ROUND : NativeMethods.DWMWCP_DONOTROUND;
                NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
            }
            catch (Exception ex)
            {
                Log.Error("Flou d'arrière-plan indisponible", ex);
            }
        }

        // --- Zone repliée sur sa barre de titre ---

        private const double CollapsedHeight = 30;

        private void CollapseButton_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            ToggleCollapsed();
            e.Handled = true;
        }

        private void Collapse_Click(object sender, RoutedEventArgs e) => ToggleCollapsed();

        private void ToggleCollapsed()
        {
            Config.Collapsed = !Config.Collapsed;
            ApplyCollapsed();
            _manager.RequestSave();
        }

        private void ApplyCollapsed()
        {
            _applyingCollapse = true;
            if (Config.Collapsed)
            {
                MinHeight = CollapsedHeight;
                Height = CollapsedHeight;
                ResizeMode = ResizeMode.NoResize;
                CollapseButton.Text = "▸";
            }
            else
            {
                ResizeMode = ResizeMode.CanResize;
                MinHeight = 60;
                Height = Math.Max(Config.Height, 60);
                CollapseButton.Text = "▾";
            }
            _applyingCollapse = false;
        }

        private bool _applyingCollapse;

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

        private double TargetOpacity(AppSettings settings)
        {
            if (_mouseInside && settings.HoverEnabled)
            {
                return settings.HoverOpacity;
            }
            // Minimaliste : fond invisible au repos (1/255 pour que la souris soit encore détectée).
            return _style == FenceStyles.Minimal ? 1.0 / 255 : settings.Opacity;
        }

        private void AnimateBackground()
        {
            var target = WithAlpha(_background.Color, TargetOpacity(_manager.Settings));
            _background.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(target, TimeSpan.FromMilliseconds(180)));
        }

        private void Frame_MouseEnter(object sender, MouseEventArgs e)
        {
            _mouseInside = true;
            AnimateBackground();
        }

        private void Frame_MouseLeave(object sender, MouseEventArgs e)
        {
            _mouseInside = false;
            AnimateBackground();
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
            var dpi = VisualTreeHelper.GetDpi(this);
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                var area = screen.WorkingArea;
                yield return new Rect(area.Left / dpi.DpiScaleX, area.Top / dpi.DpiScaleY,
                    area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY);
            }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            var message = _items.Count == 0
                ? $"Supprimer la zone « {Config.Title} » ?"
                : $"Supprimer la zone « {Config.Title} » ?\n\nLes fichiers ne sont pas supprimés : ils retournent sur le bureau.";
            if (MessageBox.Show(message, "Windows4Windows", MessageBoxButton.YesNo, MessageBoxImage.Question)
                == MessageBoxResult.Yes)
            {
                _manager.DeleteFence(Config);
            }
        }

        private void NewFence_Click(object sender, RoutedEventArgs e) => _manager.CreateFence();

        // --- Icônes : ouvrir, glisser, menu ---

        private static DesktopItem? ItemFrom(object sender) =>
            (sender as FrameworkElement)?.DataContext as DesktopItem;

        private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var item = ItemFrom(sender);
            if (item == null || item.IsRenaming)
            {
                // Clic dans la zone de saisie du nom : on laisse la zone de texte le gérer.
                return;
            }
            if (e.ClickCount == 2)
            {
                _renameTimer.Stop();
                Open(item.Path);
                _itemDragCandidate = null;
                e.Handled = true;
                return;
            }

            // Comme sur le bureau : un clic sur une icône déjà sélectionnée lance le renommage
            // (après le délai du double-clic, pour ne pas gêner l'ouverture).
            var wasSelected = item.IsSelected && IsActive;
            Select(item);
            Activate();
            Focus();
            _renameTimer.Stop();
            if (wasSelected)
            {
                _renameCandidate = item;
                _renameTimer.Interval = TimeSpan.FromMilliseconds(NativeMethods.GetDoubleClickTime() + 50);
                _renameTimer.Start();
            }

            _itemDragStart = e.GetPosition(this);
            _itemDragCandidate = item;
        }

        private void Item_MouseMove(object sender, MouseEventArgs e)
        {
            if (_itemDragCandidate == null || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }
            var delta = e.GetPosition(this) - _itemDragStart;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            var item = _itemDragCandidate;
            _itemDragCandidate = null;
            _renameTimer.Stop();

            // Copie ou lien seulement : glisser une icône vers l'Explorateur ne déplace jamais le vrai fichier.
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, new[] { item.Path });
            data.SetData(DragSourceFormat, Config.Id);
            _manager.BeginExternalDrag(item.Path);
            try
            {
                DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Link);
            }
            finally
            {
                _manager.EndExternalDrag(item.Path);
            }
        }

        private void Content_DragOver(object sender, DragEventArgs e)
        {
            var fromHere = e.Data.GetDataPresent(DragSourceFormat) &&
                           (e.Data.GetData(DragSourceFormat) as string) == Config.Id;
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !fromHere
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void Content_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths)
            {
                return;
            }
            foreach (var path in paths.Where(DesktopIcons.Exists))
            {
                _manager.MoveItemTo(path, Config);
            }
            e.Handled = true;
        }

        // --- Sélection et renommage des icônes ---

        private readonly System.Windows.Threading.DispatcherTimer _renameTimer = new();
        private DesktopItem? _renameCandidate;

        private void Select(DesktopItem item)
        {
            foreach (var other in _items)
            {
                other.IsSelected = ReferenceEquals(other, item);
            }
        }

        private void ClearSelection()
        {
            _renameTimer.Stop();
            foreach (var item in _items)
            {
                item.IsSelected = false;
            }
        }

        private void Content_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Clic dans le vide de la zone : on désélectionne.
            if ((e.OriginalSource as FrameworkElement)?.DataContext is not DesktopItem)
            {
                ClearSelection();
            }
        }

        private void RenameTimer_Tick(object? sender, EventArgs e)
        {
            _renameTimer.Stop();
            var item = _renameCandidate;
            _renameCandidate = null;
            if (item != null && item.IsSelected && _items.Contains(item) &&
                Mouse.LeftButton == MouseButtonState.Released)
            {
                BeginItemRename(item);
            }
        }

        private void BeginItemRename(DesktopItem item)
        {
            _renameTimer.Stop();
            Activate();
            Select(item);
            item.IsRenaming = true;
        }

        private void ItemRename_Click(object sender, RoutedEventArgs e)
        {
            var item = ItemFrom(sender);
            if (item != null)
            {
                BeginItemRename(item);
            }
        }

        private void NameEdit_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is not TextBox box || !box.IsVisible || box.DataContext is not DesktopItem item)
            {
                return;
            }
            box.Text = item.DisplayName;
            // On sélectionne le nom sans l'extension, comme l'Explorateur.
            var dot = item.IsFolder ? -1 : item.DisplayName.LastIndexOf('.');
            Dispatcher.BeginInvoke(new Action(() =>
            {
                box.Focus();
                Keyboard.Focus(box);
                if (dot > 0)
                {
                    box.Select(0, dot);
                }
                else
                {
                    box.SelectAll();
                }
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void NameEdit_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not TextBox box || box.DataContext is not DesktopItem item)
            {
                return;
            }
            if (e.Key == Key.Enter)
            {
                CommitItemRename(item, box.Text);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                item.IsRenaming = false;
                Focus();
                e.Handled = true;
            }
        }

        private void NameEdit_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is TextBox box && box.DataContext is DesktopItem item && item.IsRenaming)
            {
                CommitItemRename(item, box.Text);
            }
        }

        private void CommitItemRename(DesktopItem item, string text)
        {
            if (!item.IsRenaming)
            {
                return;
            }
            item.IsRenaming = false;
            if (IsActive)
            {
                Focus();
            }
            if (text.Trim().Length == 0 || text == item.DisplayName)
            {
                return;
            }
            var error = _manager.RenameItem(item.Path, item.DisplayName, text);
            if (error != null)
            {
                MessageBox.Show(error, "Windows4Windows", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.OriginalSource is TextBox)
            {
                return;
            }
            var selected = _items.FirstOrDefault(i => i.IsSelected);
            switch (e.Key)
            {
                case Key.F2 when selected != null:
                    BeginItemRename(selected);
                    e.Handled = true;
                    break;
                case Key.Enter when selected != null:
                    Open(selected.Path);
                    e.Handled = true;
                    break;
                case Key.Escape:
                    ClearSelection();
                    e.Handled = true;
                    break;
            }
        }

        // --- Tri des icônes ---

        private void Sort_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem { Tag: string sort })
            {
                Config.SortBy = sort;
                ApplySort();
                _manager.RequestSave();
            }
        }

        private void ApplySort()
        {
            if (_view is System.Windows.Data.ListCollectionView list)
            {
                list.CustomSort = Config.SortBy == FenceSorts.Added ? null : new ItemComparer(Config.SortBy);
            }
        }

        /// <summary>Dossiers d'abord, puis le critère choisi ; le nom départage (tri « naturel » de l'Explorateur).</summary>
        private sealed class ItemComparer : System.Collections.IComparer
        {
            private readonly string _sortBy;

            public ItemComparer(string sortBy) => _sortBy = sortBy;

            public int Compare(object? x, object? y)
            {
                if (x is not DesktopItem a || y is not DesktopItem b)
                {
                    return 0;
                }
                if (a.IsFolder != b.IsFolder)
                {
                    return a.IsFolder ? -1 : 1;
                }
                var result = _sortBy switch
                {
                    FenceSorts.Type => string.Compare(a.Extension, b.Extension, StringComparison.OrdinalIgnoreCase),
                    FenceSorts.Date => b.Modified.CompareTo(a.Modified),
                    _ => 0
                };
                return result != 0 ? result : NativeMethods.StrCmpLogicalW(a.DisplayName, b.DisplayName);
            }
        }

        private void ItemOpen_Click(object sender, RoutedEventArgs e)
        {
            var item = ItemFrom(sender);
            if (item != null)
            {
                Open(item.Path);
            }
        }

        private void ItemLocate_Click(object sender, RoutedEventArgs e)
        {
            var item = ItemFrom(sender);
            if (item != null)
            {
                Process.Start("explorer.exe", $"/select,\"{item.Path}\"");
            }
        }

        private void ItemRemove_Click(object sender, RoutedEventArgs e)
        {
            var item = ItemFrom(sender);
            if (item != null)
            {
                _manager.RemoveItem(item.Path, Config);
            }
        }

        private static void Open(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Error($"Ouverture impossible : {path}", ex);
                MessageBox.Show($"Impossible d'ouvrir « {path} ».\n\n{ex.Message}", "Windows4Windows",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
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
            ApplyBlur();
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
                var snapped = Snapping.SnapPosition(left, top, new Size(ActualWidth, ActualHeight),
                    _manager.OtherFenceBounds(this), ScreenAreas());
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
            _dragging = false;
        }

        // --- Rester derrière les autres fenêtres et bloquer les comportements de fenêtre classique ---

        /// <summary>Pendant le redimensionnement, cale la taille sur la grille des icônes (Alt pour désactiver).</summary>
        private void SnapSizing(int edge, IntPtr lParam)
        {
            var rect = Marshal.PtrToStructure<NativeMethods.RECT>(lParam);
            var dpi = VisualTreeHelper.GetDpi(this);

            var horizontal = edge != NativeMethods.WMSZ_TOP && edge != NativeMethods.WMSZ_BOTTOM;
            var vertical = edge != NativeMethods.WMSZ_LEFT && edge != NativeMethods.WMSZ_RIGHT;

            if (horizontal)
            {
                var width = Snapping.SnapWidth((rect.Right - rect.Left) / dpi.DpiScaleX);
                width = Math.Max(width, MinWidth);
                var px = (int)Math.Round(width * dpi.DpiScaleX);
                if (edge == NativeMethods.WMSZ_LEFT || edge == NativeMethods.WMSZ_TOPLEFT || edge == NativeMethods.WMSZ_BOTTOMLEFT)
                {
                    rect.Left = rect.Right - px;
                }
                else
                {
                    rect.Right = rect.Left + px;
                }
            }
            if (vertical)
            {
                var searchHeight = SearchPanel.IsVisible ? SearchPanel.ActualHeight + SearchPanel.Margin.Top + SearchPanel.Margin.Bottom : 0;
                var height = Snapping.SnapHeight((rect.Bottom - rect.Top) / dpi.DpiScaleY, searchHeight);
                height = Math.Max(height, MinHeight);
                var px = (int)Math.Round(height * dpi.DpiScaleY);
                if (edge == NativeMethods.WMSZ_TOP || edge == NativeMethods.WMSZ_TOPLEFT || edge == NativeMethods.WMSZ_TOPRIGHT)
                {
                    rect.Top = rect.Bottom - px;
                }
                else
                {
                    rect.Bottom = rect.Top + px;
                }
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
                    // Double-clic sur un bord : Windows agrandirait la zone en hauteur.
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
