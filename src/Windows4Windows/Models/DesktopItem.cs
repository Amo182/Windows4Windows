using System.ComponentModel;
using System.Windows.Media;
using Windows4Windows.Services;

namespace Windows4Windows.Models
{
    /// <summary>Une icône affichée dans une zone.</summary>
    public class DesktopItem : INotifyPropertyChanged
    {
        private bool _isSelected;
        private bool _isRenaming;

        public DesktopItem(string path)
        {
            Path = path;
            DisplayName = ShellIcons.GetDisplayName(path);
            Icon = ShellIcons.GetIcon(path);
            IsFolder = System.IO.Directory.Exists(path);
            Extension = IsFolder ? string.Empty : System.IO.Path.GetExtension(path).ToLowerInvariant();
            try
            {
                Modified = IsFolder ? System.IO.Directory.GetLastWriteTime(path) : System.IO.File.GetLastWriteTime(path);
            }
            catch (System.Exception)
            {
                Modified = System.DateTime.MinValue;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Path { get; }
        public string DisplayName { get; }
        public ImageSource? Icon { get; }
        public bool IsFolder { get; }
        public string Extension { get; }
        public System.DateTime Modified { get; }

        /// <summary>Icône sélectionnée : son nom complet est affiché.</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }
        }

        /// <summary>Nom en cours de modification.</summary>
        public bool IsRenaming
        {
            get => _isRenaming;
            set
            {
                if (_isRenaming != value)
                {
                    _isRenaming = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRenaming)));
                }
            }
        }
    }
}
