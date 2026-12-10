using System.Windows;

namespace Windows4Windows
{
    /// <summary>Petite boîte de saisie (ex. : renommer une zone).</summary>
    public partial class InputDialog : Window
    {
        public InputDialog(string prompt, string value)
        {
            InitializeComponent();
            PromptText.Text = prompt;
            ValueBox.Text = value;
            Loaded += (_, _) =>
            {
                ValueBox.Focus();
                ValueBox.SelectAll();
            };
        }

        public string Value => ValueBox.Text.Trim();

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}
