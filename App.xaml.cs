namespace ytDownloader;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new AppShell())
        {
            Width = 1040,
            Height = 820,
            MinimumWidth = 720,
            MinimumHeight = 640,
            Title = "YouTube İndirici Pro"
        };

#if WINDOWS
        window.HandlerChanged += (s, e) =>
        {
            if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWindow)
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
                var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
                var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);

                string iconPath = Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory,
                    "Resources", "AppIcon", "appicon.ico");

                if (File.Exists(iconPath))
                    appWindow.SetIcon(iconPath);
            }
        };
#endif

        window.Destroying += (s, e) =>
        {
            var mainPage = Handler?.MauiContext?.Services.GetService<MainPage>();
            mainPage?.CancelActiveOperations();
        };

        return window;
    }
}