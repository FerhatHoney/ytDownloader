using System.Diagnostics;

#if WINDOWS
using System.Runtime.InteropServices;
#endif

namespace ytDownloader.Services;

public class WindowHelper
{
#if WINDOWS
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

    private const int SW_RESTORE = 9;
#endif

    public void BringToFront(Window? window)
    {
#if WINDOWS
        var platformWindow = GetPlatformWindow(window);
        if (platformWindow is null) return;

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(platformWindow);
        ShowWindow(hwnd, SW_RESTORE);
        SetForegroundWindow(hwnd);
        SwitchToThisWindow(hwnd, true);
#endif
    }

    public async Task<string?> PickFolderAsync(Window? window)
    {
#if WINDOWS
        var folderPicker = new Windows.Storage.Pickers.FolderPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads
        };
        folderPicker.FileTypeFilter.Add("*");

        var platformWindow = GetPlatformWindow(window);
        if (platformWindow is not null)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(platformWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(folderPicker, hwnd);
        }

        var result = await folderPicker.PickSingleFolderAsync();
        return result?.Path;
#else
        return await Task.FromResult<string?>(null);
#endif
    }

    public async Task<string?> PickTextFileAsync(Window? window)
    {
#if WINDOWS
        var filePicker = new Windows.Storage.Pickers.FileOpenPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads
        };
        filePicker.FileTypeFilter.Add(".txt");

        var platformWindow = GetPlatformWindow(window);
        if (platformWindow is not null)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(platformWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(filePicker, hwnd);
        }

        var result = await filePicker.PickSingleFileAsync();
        return result?.Path;
#else
        return await Task.FromResult<string?>(null);
#endif
    }

    public void OpenFolder(string path)
    {
#if WINDOWS
        if (!Directory.Exists(path)) return;

        var psi = new ProcessStartInfo
        {
            FileName = "explorer.exe",
            UseShellExecute = false
        };
        psi.ArgumentList.Add(path);
        Process.Start(psi);
#endif
    }

    public bool OpenFile(string filePath)
    {
#if WINDOWS
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        Process.Start(new ProcessStartInfo
        {
            FileName = filePath,
            UseShellExecute = true
        });
        return true;
#else
        return false;
#endif
    }

    public bool RevealFileInExplorer(string filePath, string fallbackDir)
    {
#if WINDOWS
        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            var psi = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = false
            };
            psi.ArgumentList.Add("/select,");
            psi.ArgumentList.Add(filePath);
            Process.Start(psi);
            return true;
        }

        string? parentDir = !string.IsNullOrWhiteSpace(filePath) ? Path.GetDirectoryName(filePath) : null;
        if (!string.IsNullOrWhiteSpace(parentDir) && Directory.Exists(parentDir))
        {
            OpenFolder(parentDir);
            return true;
        }

        if (Directory.Exists(fallbackDir))
        {
            OpenFolder(fallbackDir);
            return true;
        }

        return false;
#else
        return false;
#endif
    }

#if WINDOWS
    private static Microsoft.UI.Xaml.Window? GetPlatformWindow(Window? window) =>
        window?.Handler?.PlatformView as Microsoft.UI.Xaml.Window
        ?? Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
#endif
}