using System.Windows;

namespace RabbidLab.Setup
{
    /// <summary>Dev Setup looks like the release except for the DEV tag in the title bar and heading, and the DEV icon.</summary>
    internal static class DevLook
    {
        public static void Window(MainWindow window)
        {
            window.DevTag.Visibility = Visibility.Visible;
            window.HeadDevTag.Visibility = Visibility.Visible;
        }
    }
}
