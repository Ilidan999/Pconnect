using System.Windows;

namespace Pconnect;

public partial class NoticeWindow : Window
{
    internal NoticeWindow(Window owner, string title, string message, bool confirm, bool warning)
    {
        InitializeComponent();
        if (owner != null)
        {
            Owner = owner;
            foreach (string key in new[] { "AccentBrush", "AccentText", "AccentTint" })
                if (owner.TryFindResource(key) is object brush) Resources[key] = brush;
        }
        string Label(string key) => owner?.TryFindResource("L_" + key) as string ?? Lang.T(key);
        Title = Heading.Text = title;
        Message.Text = message;
        if (warning)
        {
            Symbol.Text = "\uE7BA";
            Symbol.Foreground = Ui.MakeBrush("#FFBD73");
        }
        else if (confirm) Symbol.Text = "\uE897";
        Reject.Content = Label("no");
        Reject.Visibility = confirm ? Visibility.Visible : Visibility.Collapsed;
        Accept.Content = confirm ? Label("yes") : "OK";
        Accept.IsDefault = !confirm;
        Accept.Click += (s, e) => DialogResult = true;
        Loaded += (s, e) => (confirm ? Reject : Accept).Focus();
        Appearance.FitToScreen(this);
    }
}
