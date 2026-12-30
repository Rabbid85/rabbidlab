using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RabbidLab.Setup;

/// <summary>a short message with an OK button</summary>
internal sealed class MessageWindow : Window
{
    private readonly TextBlock text;
    private readonly Button ok;

    public MessageWindow(string message)
    {
        text = new TextBlock
        {
            Text = message,
            FontSize = 14,
            Foreground = (Brush) FindResource("Muted"),
            LineHeight = 21,
            Margin = new Thickness(0, 0, 0, 20),
        };
        ok = new Button
        {
            Content = "OK",
            Style = (Style) FindResource("Primary"),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsDefault = true,
            IsCancel = true,
        };
        ok.Click += (_, _) => Close();

        var panel = new StackPanel { Margin = new Thickness(28, 24, 28, 22) };
        panel.Children.Add(new TextBlock
        {
            Text = Edition.Name,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10),
        });
        panel.Children.Add(text);
        panel.Children.Add(ok);

        Title = Edition.Name;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Background = (Brush) FindResource("PanelSolid");
        Content = panel;
    }

    public string Message
    {
        set => text.Text = value;
    }

    /// <summary>can't be closed halfway through</summary>
    public bool IsBusy
    {
        get => !ok.IsEnabled;
        set => ok.IsEnabled = !value;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = IsBusy;
        base.OnClosing(e);
    }
}
