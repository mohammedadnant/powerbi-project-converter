using System.Windows;
using System.Windows.Media;

namespace Converter.Gui;

public enum DialogKind
{
    Info,
    Question,
    Warning,
    Error
}

public partial class DialogWindow : Window
{
    static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    static readonly SolidColorBrush InfoBackground = Brush("#EAF3FD");
    static readonly SolidColorBrush InfoForeground = Brush("#0F6CBD");
    static readonly SolidColorBrush WarningBackground = Brush("#FFF3D1");
    static readonly SolidColorBrush WarningForeground = Brush("#A66A00");
    static readonly SolidColorBrush ErrorBackground = Brush("#FDECEA");
    static readonly SolidColorBrush ErrorForeground = Brush("#C42B1C");

    public DialogWindow()
    {
        InitializeComponent();
    }

    public static void ShowNotice(Window owner, string title, string message, DialogKind kind = DialogKind.Info)
    {
        var dialog = new DialogWindow();
        dialog.Configure(owner, title, message, kind, confirmText: "OK", showCancel: false);
        dialog.ShowDialog();
    }

    public static bool ShowConfirm(Window owner, string title, string message, string confirmText,
        string cancelText = "Cancel", DialogKind kind = DialogKind.Warning)
    {
        var dialog = new DialogWindow();
        dialog.Configure(owner, title, message, kind, confirmText, showCancel: true, cancelText);
        return dialog.ShowDialog() == true;
    }

    void Configure(Window owner, string title, string message, DialogKind kind, string confirmText,
        bool showCancel, string cancelText = "Cancel")
    {
        Owner = owner;
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        PrimaryButton.Content = confirmText;
        CancelButton.Content = cancelText;
        CancelButton.Visibility = showCancel ? Visibility.Visible : Visibility.Collapsed;
        PrimaryButton.IsCancel = !showCancel;
        CancelButton.IsCancel = showCancel;

        var (glyph, background, foreground) = kind switch
        {
            DialogKind.Warning => ("\uE7BA", WarningBackground, WarningForeground),
            DialogKind.Error => ("\uE783", ErrorBackground, ErrorForeground),
            DialogKind.Question => ("\uE897", InfoBackground, InfoForeground),
            _ => ("\uE946", InfoBackground, InfoForeground)
        };
        IconBadge.Background = background;
        IconGlyph.Text = glyph;
        IconGlyph.Foreground = foreground;
    }

    void PrimaryButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
