using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Windows4Windows.Models;
using Windows4Windows.Services;

namespace Windows4Windows
{
    /// <summary>
    /// Menu de configuration. Chaque changement s'applique tout de suite à toutes les zones
    /// et est enregistré automatiquement.
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private static readonly string[] Palette =
        {
            "#202020", "#3A3A3A", "#F2F2F2", "#1E3A5F", "#2E7D32",
            "#6A1B9A", "#B71C1C", "#E65100", "#00695C", "#5D4037"
        };

        private readonly FenceManager? _manager;
        private bool _loading;

        public SettingsWindow(FenceManager manager)
        {
            InitializeComponent();
            _manager = manager;
            VersionText.Text = $"Windows4Windows {App.VersionLabel}";

            foreach (var hex in Palette)
            {
                var swatch = new Button
                {
                    Width = 26,
                    Height = 26,
                    Margin = new Thickness(0, 0, 6, 6),
                    Background = new SolidColorBrush(FenceWindow.ParseColor(hex)),
                    ToolTip = hex,
                    Tag = hex
                };
                swatch.Click += (_, _) => ColorBox.Text = (string)swatch.Tag;
                Swatches.Children.Add(swatch);
            }

            foreach (var style in FenceStyles.All)
            {
                var radio = new RadioButton { Content = style, GroupName = "Style", Margin = new Thickness(0, 0, 14, 0), Tag = style };
                radio.Checked += (_, _) => OnAnyChange();
                StylePanel.Children.Add(radio);
            }

            Load(manager.Settings);
        }

        private void Load(AppSettings s)
        {
            _loading = true;
            foreach (RadioButton radio in StylePanel.Children)
            {
                radio.IsChecked = (string)radio.Tag == s.Style;
            }
            CountCheck.IsChecked = s.ShowCount;
            ColorBox.Text = s.Color;
            OpacitySlider.Value = s.Opacity * 100;
            HoverCheck.IsChecked = s.HoverEnabled;
            HoverSlider.Value = s.HoverOpacity * 100;
            RadiusSlider.Value = s.CornerRadius;
            GridCheck.IsChecked = s.SnapToGrid;
            EdgesCheck.IsChecked = s.SnapToEdges;
            StartupCheck.IsChecked = s.StartWithWindows;
            UpdatesCheck.IsChecked = s.CheckForUpdates;
            _loading = false;
            UpdateLabels();
        }

        private void UpdateLabels()
        {
            OpacityLabel.Text = $"Opacité du fond au repos : {OpacitySlider.Value:0} %";
            HoverLabel.Text = $"Opacité du fond au survol : {HoverSlider.Value:0} %";
            RadiusLabel.Text = $"Arrondi des coins : {RadiusSlider.Value:0} px";
            HoverSlider.IsEnabled = HoverCheck.IsChecked == true;
            ColorPreview.Background = new SolidColorBrush(FenceWindow.ParseColor(ColorBox.Text));
            var selected = StylePanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string;
            StyleHint.Text = selected switch
            {
                FenceStyles.Acrylic => "Verre dépoli : le fond d'écran est flouté derrière les zones.",
                FenceStyles.Minimal => "Aucun fond au repos, il apparaît au survol. Seul le titre souligné reste visible.",
                FenceStyles.Cards => "Fond sombre et une couleur d'accent par zone (clic droit sur la barre > Couleur de la zone).",
                _ => "Le style d'origine : fond uni semi-transparent et titre centré."
            };
        }

        private void Save()
        {
            if (_loading)
            {
                return;
            }
            if (_manager == null)
            {
                return;
            }
            var s = _manager.Settings;
            foreach (RadioButton radio in StylePanel.Children)
            {
                if (radio.IsChecked == true)
                {
                    s.Style = (string)radio.Tag;
                }
            }
            s.ShowCount = CountCheck.IsChecked == true;
            s.Opacity = OpacitySlider.Value / 100;
            s.HoverEnabled = HoverCheck.IsChecked == true;
            s.HoverOpacity = HoverSlider.Value / 100;
            s.CornerRadius = RadiusSlider.Value;
            s.SnapToGrid = GridCheck.IsChecked == true;
            s.SnapToEdges = EdgesCheck.IsChecked == true;
            s.StartWithWindows = StartupCheck.IsChecked == true;
            s.CheckForUpdates = UpdatesCheck.IsChecked == true;
            if (IsValidColor(ColorBox.Text))
            {
                s.Color = ColorBox.Text.Trim();
            }
            _manager.ApplySettings();
        }

        private static bool IsValidColor(string text)
        {
            text = text.Trim();
            if (!text.StartsWith("#") || (text.Length != 7))
            {
                return false;
            }
            try
            {
                return ColorConverter.ConvertFromString(text) is Color;
            }
            catch (System.FormatException)
            {
                return false;
            }
        }

        private void OnAnyChange()
        {
            // Pendant InitializeComponent, _manager n'est pas encore défini et certains contrôles n'existent pas.
            if (_manager == null)
            {
                return;
            }
            UpdateLabels();
            Save();
        }

        private void Changed(object sender, RoutedEventArgs e) => OnAnyChange();

        private void SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => OnAnyChange();

        private void ColorBox_TextChanged(object sender, TextChangedEventArgs e) => OnAnyChange();

        private void Defaults_Click(object sender, RoutedEventArgs e)
        {
            var defaults = new AppSettings
            {
                StartWithWindows = _manager?.Settings.StartWithWindows ?? false,
                CheckForUpdates = _manager?.Settings.CheckForUpdates ?? true
            };
            Load(defaults);
            Save();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
