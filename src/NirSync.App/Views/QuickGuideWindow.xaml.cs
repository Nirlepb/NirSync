using System.Windows;

namespace NirSync.App.Views;

public partial class QuickGuideWindow : Window
{
    public QuickGuideWindow()
    {
        InitializeComponent();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
