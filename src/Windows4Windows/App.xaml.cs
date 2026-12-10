using System.Drawing;
using System.Reflection;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Windows4Windows
{
    public partial class App : System.Windows.Application
    {
        private Forms.NotifyIcon? _trayIcon;
        private FenceWindow? _fence;

        public static string VersionLabel
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? "V?" : $"V{v.Major}.{v.Minor}.{v.Build}";
            }
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _fence = new FenceWindow { Title = "Ma zone" };
            _fence.Show();

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add($"Windows4Windows {VersionLabel}").Enabled = false;
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quitter", null, (_, _) => Quit());

            _trayIcon = new Forms.NotifyIcon
            {
                Icon = SystemIcons.Application,
                Text = $"Windows4Windows {VersionLabel}",
                ContextMenuStrip = menu,
                Visible = true
            };
        }

        private void Quit()
        {
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            Shutdown();
        }
    }
}
