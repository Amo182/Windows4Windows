using System;
using System.Windows;
using Windows4Windows.Services;

namespace Windows4Windows
{
    /// <summary>Annonce une nouvelle version et l'installe si l'utilisateur accepte.</summary>
    public partial class UpdateWindow : Window
    {
        private readonly ReleaseInfo _release;
        private readonly FenceManager _manager;
        private readonly Action _quitApp;

        public UpdateWindow(ReleaseInfo release, FenceManager manager, Action quitApp)
        {
            InitializeComponent();
            _release = release;
            _manager = manager;
            _quitApp = quitApp;

            Headline.Text = $"La version {release.Tag} est disponible (vous avez {App.VersionLabel}).";
            NotesBox.Text = string.IsNullOrWhiteSpace(release.Notes) ? "(pas de note de version)" : release.Notes;

            if (!UpdateService.IsInstalled || release.SetupUrl == null)
            {
                UpdateButton.Content = "Ouvrir la page de téléchargement";
                StatusText.Text = UpdateService.IsInstalled
                    ? "Cette version n'a pas d'installateur : téléchargez-la depuis GitHub."
                    : "Version portable : la mise à jour automatique fonctionne avec la version installée (setup).";
            }
        }

        private async void Update_Click(object sender, RoutedEventArgs e)
        {
            if (!UpdateService.IsInstalled || _release.SetupUrl == null)
            {
                UpdateService.OpenInBrowser(_release.PageUrl);
                Close();
                return;
            }

            UpdateButton.IsEnabled = SkipButton.IsEnabled = LaterButton.IsEnabled = false;
            Progress.Visibility = Visibility.Visible;
            StatusText.Text = "Téléchargement…";
            try
            {
                var setup = await UpdateService.DownloadSetupAsync(_release,
                    new Progress<double>(p => Progress.Value = p));
                StatusText.Text = "Installation… L'app va se fermer puis redémarrer.";
                UpdateService.RunSetup(setup);
                _quitApp();
            }
            catch (Exception ex)
            {
                StatusText.Text = $"La mise à jour a échoué : {ex.Message}";
                UpdateButton.IsEnabled = SkipButton.IsEnabled = LaterButton.IsEnabled = true;
                Progress.Visibility = Visibility.Collapsed;
            }
        }

        private void Skip_Click(object sender, RoutedEventArgs e)
        {
            _manager.Settings.SkippedVersion = _release.Tag;
            _manager.RequestSave();
            Close();
        }

        private void Later_Click(object sender, RoutedEventArgs e) => Close();
    }
}
