namespace ytDownloader;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(new AppShell())
        {
            Width = 1000,
            Height = 760,
            MinimumWidth = 680,
            MinimumHeight = 600,
            Title = "YouTube İndirici"
        };
    }
}