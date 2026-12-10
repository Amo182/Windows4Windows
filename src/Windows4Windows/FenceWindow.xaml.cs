using System;
using System.Windows;
using System.Windows.Interop;

namespace Windows4Windows
{
    /// <summary>
    /// Une zone de bureau : fenêtre sans bordure, déplaçable par sa barre de titre,
    /// étirable par ses bords, toujours placée derrière les autres fenêtres
    /// et absente de la barre des tâches et d'Alt+Tab.
    /// </summary>
    public partial class FenceWindow : Window
    {
        public FenceWindow()
        {
            InitializeComponent();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            var hwnd = new WindowInteropHelper(this).Handle;

            // Masquer la zone d'Alt+Tab.
            var exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
                (exStyle | NativeMethods.WS_EX_TOOLWINDOW) & ~NativeMethods.WS_EX_APPWINDOW);

            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            SendToBottom(hwnd);
        }

        private static void SendToBottom(IntPtr hwnd)
        {
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Chaque fois que Windows veut changer l'ordre d'empilement de la zone,
            // on la renvoie tout en bas pour qu'elle reste "posée" sur le bureau.
            if (msg == NativeMethods.WM_WINDOWPOSCHANGING)
            {
                var pos = System.Runtime.InteropServices.Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
                if ((pos.flags & NativeMethods.SWP_NOZORDER) == 0)
                {
                    pos.hwndInsertAfter = NativeMethods.HWND_BOTTOM;
                    System.Runtime.InteropServices.Marshal.StructureToPtr(pos, lParam, false);
                }
            }
            return IntPtr.Zero;
        }
    }
}
