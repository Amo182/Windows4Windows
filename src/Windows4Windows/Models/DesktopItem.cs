using System.Windows.Media;
using Windows4Windows.Services;

namespace Windows4Windows.Models
{
    /// <summary>Une icône affichée dans une zone.</summary>
    public class DesktopItem
    {
        public DesktopItem(string path)
        {
            Path = path;
            DisplayName = ShellIcons.GetDisplayName(path);
            Icon = ShellIcons.GetIcon(path);
        }

        public string Path { get; }
        public string DisplayName { get; }
        public ImageSource? Icon { get; }
    }
}
