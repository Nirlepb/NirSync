using System.Diagnostics;
using System.IO;
using System.Windows;

namespace NirSync.App.Views;

public partial class QuickGuideWindow : Window
{
    private const string VbCableUrl = "https://vb-audio.com/Cable/";
    private const string TutorialVideoUrl = "https://github.com/Nirlepb/NirSync/raw/main/docs/NirSync-Tutorial.mp4";

    public QuickGuideWindow()
    {
        InitializeComponent();
        Services.GlassWindow.Attach(this);
    }

    private void OnSoundSettingsClick(object sender, RoutedEventArgs e) => OpenUrl("ms-settings:sound");

    private void OnVbCableClick(object sender, RoutedEventArgs e) => OpenUrl(VbCableUrl);

    private void OnWatchVideoClick(object sender, RoutedEventArgs e)
    {
        var local = Path.Combine(AppContext.BaseDirectory, "docs", "NirSync-Tutorial.mp4");
        OpenUrl(File.Exists(local) ? local : TutorialVideoUrl);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private static void OpenUrl(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell open errors
        }
    }
}
