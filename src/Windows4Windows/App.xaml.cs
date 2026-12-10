using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Reflection;
using System.Windows;
using Windows4Windows.Services;
using Forms = System.Windows.Forms;

namespace Windows4Windows
{
    public partial class App : System.Windows.Application
    {
        private Forms.NotifyIcon? _trayIcon;
        private FenceManager? _manager;
        private Forms.ToolStripMenuItem? _hideIconsItem;
        private bool _stopped;

        public static string VersionLabel
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? "V?" : $"V{v.Major}.{v.Minor}.{v.Build}";
            }
        }

        private static System.Threading.Mutex? _singleInstance;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Mode utilisé par le désinstallateur : remettre les fichiers sur le bureau puis quitter.
            if (e.Args.Contains("--restore-desktop", StringComparer.OrdinalIgnoreCase))
            {
                FenceManager.RestoreForUninstall();
                _stopped = true;
                Shutdown();
                return;
            }

            // Une seule instance à la fois, sinon les zones seraient dupliquées.
            _singleInstance = new System.Threading.Mutex(true, @"Local\Windows4Windows.SingleInstance", out var isFirst);
            if (!isFirst)
            {
                MessageBox.Show("Windows4Windows est déjà lancé.\n\nSon icône se trouve près de l'horloge.",
                    "Windows4Windows", MessageBoxButton.OK, MessageBoxImage.Information);
                _stopped = true;
                Shutdown();
                return;
            }

            _manager = new FenceManager();
            _manager.Start();

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add($"Windows4Windows {VersionLabel}").Enabled = false;
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Nouvelle zone", null, (_, _) => _manager.CreateFence());
            menu.Items.Add("Configuration…", null, (_, _) => _manager.OpenSettings());
            _hideIconsItem = new Forms.ToolStripMenuItem("Masquer les icônes Windows du bureau")
            {
                CheckOnClick = true,
                Checked = _manager.HideDesktopIcons,
                ToolTipText = "Les icônes ne restent visibles que dans les zones. " +
                              "Celles qui ne sont rangées nulle part vont dans la zone « Bureau »."
            };
            _hideIconsItem.Click += (_, _) => _manager.SetHideDesktopIcons(_hideIconsItem.Checked);
            menu.Items.Add(_hideIconsItem);
            menu.Items.Add("Remettre toutes les icônes sur le bureau…", null, (_, _) => RestoreEverything());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Rechercher les mises à jour", null, async (_, _) => await CheckForUpdatesAsync(true));
            menu.Items.Add("Quitter", null, (_, _) => Quit());

            _trayIcon = new Forms.NotifyIcon
            {
                Icon = LoadAppIcon(),
                Text = $"Windows4Windows {VersionLabel}",
                ContextMenuStrip = menu,
                Visible = true
            };

            // Si Windows ferme la session ou si l'app s'arrête brutalement, réafficher le bureau.
            SessionEnding += (_, _) => StopManager();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => StopManager();
            DispatcherUnhandledException += (_, _) => StopManager();

            // Vérification des mises à jour : 15 s après le lancement, puis toutes les 24 h.
            var updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            updateTimer.Tick += async (_, _) =>
            {
                updateTimer.Interval = TimeSpan.FromHours(24);
                await CheckForUpdatesAsync(false);
            };
            updateTimer.Start();
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                if (Environment.ProcessPath != null)
                {
                    var icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
                    if (icon != null)
                    {
                        return icon;
                    }
                }
            }
            catch (Exception)
            {
            }
            return SystemIcons.Application;
        }

        private UpdateWindow? _updateWindow;

        /// <param name="manual">true quand l'utilisateur le demande : on affiche aussi « à jour » et les erreurs.</param>
        private async Task CheckForUpdatesAsync(bool manual)
        {
            if (_manager == null || _updateWindow != null)
            {
                return;
            }
            if (!manual && !_manager.Settings.CheckForUpdates)
            {
                return;
            }
            ReleaseInfo? release;
            try
            {
                release = await UpdateService.CheckAsync();
            }
            catch (Exception ex)
            {
                if (manual)
                {
                    MessageBox.Show($"Impossible de vérifier les mises à jour.\n\n{ex.Message}", "Windows4Windows",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return;
            }

            if (release == null)
            {
                if (manual)
                {
                    MessageBox.Show($"Vous avez la dernière version ({VersionLabel}).", "Windows4Windows",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return;
            }
            if (!manual && string.Equals(release.Tag, _manager.Settings.SkippedVersion, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _updateWindow = new UpdateWindow(release, _manager, Quit);
            _updateWindow.Closed += (_, _) => _updateWindow = null;
            _updateWindow.Show();
        }

        private void RestoreEverything()
        {
            if (_manager == null)
            {
                return;
            }
            var answer = MessageBox.Show(
                "Tous les fichiers rangés dans les zones vont retourner sur le bureau Windows.\n" +
                "Les zones restent, mais vides.\n\nÀ faire par exemple avant de désinstaller l'app. Continuer ?",
                "Windows4Windows", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes)
            {
                var count = _manager.RestoreEverything();
                MessageBox.Show($"{count} élément(s) remis sur le bureau.", "Windows4Windows",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void StopManager()
        {
            if (_stopped)
            {
                return;
            }
            _stopped = true;
            _manager?.Stop();
        }

        private void Quit()
        {
            StopManager();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            Shutdown();
        }
    }
}
