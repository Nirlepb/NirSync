using Avalonia.Controls;

namespace NirSync.CrossPlatform;

public sealed partial class MainWindow : Window
{
    private readonly CrossPlatformMainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new CrossPlatformMainViewModel();
        DataContext = _vm;
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.Dispose();
        base.OnClosed(e);
    }
}
