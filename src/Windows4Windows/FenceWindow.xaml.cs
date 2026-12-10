using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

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
        private bool _dragging;
        private Point _dragOffset;

        public FenceWindow()
        {
            InitializeComponent();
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
