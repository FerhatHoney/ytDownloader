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
            Width = 1040,
            Height = 820,
            MinimumWidth = 720,
            MinimumHeight = 640,
            Title = "YouTube İndirici Pro"
        };
    }
}