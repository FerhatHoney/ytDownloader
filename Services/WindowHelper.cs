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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        string pszPath,
        IntPtr pbc,
        ref Guid riid,
        out IShellItem ppv);

    private const int SW_RESTORE = 9;

    // IFileDialog bayrakları (FOS)
    private const uint FOS_NOCHANGEDIR = 0x00000008;
    private const uint FOS_PICKFOLDERS = 0x00000020;
    private const uint FOS_FORCEFILESYSTEM = 0x00000040;
    private const uint FOS_PATHMUSTEXIST = 0x00000800;
    private const uint FOS_FILEMUSTEXIST = 0x00001000;
    private const uint SIGDN_FILESYSPATH = 0x80058000;
    private const int ERROR_CANCELLED = unchecked((int)0x800704C7);

    private static readonly Guid IID_IShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    [ComImport]
    [Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialogComObject
    {
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct COMDLG_FILTERSPEC
    {
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pszName;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string pszSpec;
    }

    [ComImport]
    [Guid("42f85136-db7e-439c-85f1-e4075d135fc8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr hwndOwner);
        [PreserveSig] int SetFileTypes(uint cFileTypes, [In, MarshalAs(UnmanagedType.LPArray)] COMDLG_FILTERSPEC[] rgFilterSpec);
        [PreserveSig] int SetFileTypeIndex(uint iFileType);
        [PreserveSig] int GetFileTypeIndex(out uint piFileType);
        [PreserveSig] int Advise(IntPtr pfde, out uint pdwCookie);
        [PreserveSig] int Unadvise(uint dwCookie);
        [PreserveSig] int SetOptions(uint fos);
        [PreserveSig] int GetOptions(out uint pfos);
        [PreserveSig] int SetDefaultFolder(IShellItem psi);
        [PreserveSig] int SetFolder(IShellItem psi);
        [PreserveSig] int GetFolder(out IShellItem ppsi);
        [PreserveSig] int GetCurrentSelection(out IShellItem ppsi);
        [PreserveSig] int SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig] int GetFileName(out IntPtr pszName);
        [PreserveSig] int SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        [PreserveSig] int SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        [PreserveSig] int SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        [PreserveSig] int GetResult(out IShellItem ppsi);
        [PreserveSig] int AddPlace(IShellItem psi, int alignment);
        [PreserveSig] int SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        [PreserveSig] int Close(int hr);
        [PreserveSig] int SetClientGuid(ref Guid guid);
        [PreserveSig] int ClearClientData();
        [PreserveSig] int SetFilter(IntPtr pFilter);
    }

    [ComImport]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, out IntPtr ppszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
    }
#endif

    public void BringToFront(Window? window)
    {
#if WINDOWS
        try
        {
            var hwnd = GetWindowHandle(window);
            if (hwnd == IntPtr.Zero) return;

            ShowWindow(hwnd, SW_RESTORE);
            SetForegroundWindow(hwnd);
            SwitchToThisWindow(hwnd, true);
        }
        catch { }
#endif
    }

    public Task<string?> PickFolderAsync(Window? window, string? initialDirectory = null)
    {
#if WINDOWS
        return MainThread.InvokeOnMainThreadAsync(() =>
            ShowNativeFileDialog(
                window,
                pickFolder: true,
                title: "İndirme Klasörünü Seçin",
                initialDirectory: initialDirectory));
#else
        return Task.FromResult<string?>(null);
#endif
    }

    public Task<string?> PickTextFileAsync(Window? window, string? initialDirectory = null)
    {
#if WINDOWS
        return MainThread.InvokeOnMainThreadAsync(() =>
            ShowNativeFileDialog(
                window,
                pickFolder: false,
                title: "cookies.txt Dosyasını Seçin",
                initialDirectory: initialDirectory));
#else
        return Task.FromResult<string?>(null);
#endif
    }

#if WINDOWS
    private static string? ShowNativeFileDialog(
        Window? window,
        bool pickFolder,
        string title,
        string? initialDirectory)
    {
        IFileDialog? dialog = null;
        IShellItem? initialItem = null;
        IShellItem? resultItem = null;

        try
        {
            dialog = (IFileDialog)new FileOpenDialogComObject();

            dialog.GetOptions(out uint options);
            options |= FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_NOCHANGEDIR;
            options |= pickFolder ? FOS_PICKFOLDERS : FOS_FILEMUSTEXIST;
            dialog.SetOptions(options);
            dialog.SetTitle(title);

            if (!pickFolder)
            {
                var filters = new[]
                {
                    new COMDLG_FILTERSPEC { pszName = "Metin Dosyaları (*.txt)", pszSpec = "*.txt" },
                    new COMDLG_FILTERSPEC { pszName = "Tüm Dosyalar (*.*)", pszSpec = "*.*" }
                };
                dialog.SetFileTypes((uint)filters.Length, filters);
                dialog.SetFileTypeIndex(1);
            }

            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            {
                Guid shellItemGuid = IID_IShellItem;
                if (SHCreateItemFromParsingName(initialDirectory, IntPtr.Zero, ref shellItemGuid, out initialItem) == 0 &&
                    initialItem is not null)
                {
                    dialog.SetFolder(initialItem);
                }
            }

            IntPtr hwnd = GetWindowHandle(window);
            int hr = dialog.Show(hwnd);

            if (hr == ERROR_CANCELLED || hr != 0)
                return null;

            if (dialog.GetResult(out resultItem) != 0 || resultItem is null)
                return null;

            if (resultItem.GetDisplayName(SIGDN_FILESYSPATH, out IntPtr pszPath) != 0 || pszPath == IntPtr.Zero)
                return null;

            try
            {
                return Marshal.PtrToStringUni(pszPath);
            }
            finally
            {
                Marshal.FreeCoTaskMem(pszPath);
            }
        }
        finally
        {
            if (resultItem is not null) Marshal.ReleaseComObject(resultItem);
            if (initialItem is not null) Marshal.ReleaseComObject(initialItem);
            if (dialog is not null) Marshal.ReleaseComObject(dialog);
        }
    }

    private static IntPtr GetWindowHandle(Window? window)
    {
        var platformWindow = window?.Handler?.PlatformView as Microsoft.UI.Xaml.Window
                             ?? Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;

        return platformWindow is not null
            ? WinRT.Interop.WindowNative.GetWindowHandle(platformWindow)
            : IntPtr.Zero;
    }
#endif

    public void OpenFolder(string path)
    {
#if WINDOWS
        try
        {
            if (!Directory.Exists(path)) return;

            var psi = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = false
            };
            psi.ArgumentList.Add(path);
            Process.Start(psi);
        }
        catch { }
#endif
    }

    public bool OpenFile(string filePath)
    {
#if WINDOWS
        try
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return false;

            Process.Start(new ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
#else
        return false;
#endif
    }

    public bool RevealFileInExplorer(string filePath, string fallbackDir)
    {
#if WINDOWS
        try
        {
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
        }
        catch
        {
            return false;
        }
#else
        return false;
#endif
    }
}