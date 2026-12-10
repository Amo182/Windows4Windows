using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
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
            UpdateEmptyHint();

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
                _items[index] = new DesktopItem(newPath);
            }
        }

        private void UpdateEmptyHint()
        {
            EmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
            Config.Height = ActualHeight > 0 ? ActualHeight : Height;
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
            DeleteMenuItem.IsEnabled = _manager.CanDelete(Config);
            DeleteMenuItem.ToolTip = DeleteMenuItem.IsEnabled
                ? null
                : "Cette zone recueille les icônes du bureau tant que le bureau Windows est masqué.";
        }

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new InputDialog("Nom de la zone :", Config.Title);
            if (dialog.ShowDialog() == true && dialog.Value.Length > 0)
            {
                Config.Title = dialog.Value;
                Title = dialog.Value;
                _manager.RequestSave();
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
            if (item == null)
            {
                return;
            }
            if (e.ClickCount == 2)
            {
                Open(item.Path);
                _itemDragCandidate = null;
                e.Handled = true;
                return;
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

            // Copie ou lien seulement : glisser une icône vers l'Explorateur ne déplace jamais le vrai fichier.
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, new[] { item.Path });
            data.SetData(DragSourceFormat, Config.Id);
            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Link);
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

            Left = screen.X - _dragOffset.X;
            Top = screen.Y - _dragOffset.Y;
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
