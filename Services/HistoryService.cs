using System.Text.Json;
using Microsoft.Maui.Storage;
using ytDownloader.Models;

namespace ytDownloader.Services;

public class HistoryService
{
    private const int MaxHistoryItems = 150;

    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public string HistoryFilePath { get; }
    public string ArchiveFilePath { get; }

    public HistoryService()
    {
        string appData = FileSystem.AppDataDirectory;
        if (!Directory.Exists(appData))
            Directory.CreateDirectory(appData);

        HistoryFilePath = Path.Combine(appData, "download_history.json");
        ArchiveFilePath = Path.Combine(appData, "download_archive.txt");
    }

    public async Task<List<DownloadHistoryItem>> LoadAsync()
    {
        await _ioLock.WaitAsync();
        try
        {
            return await ReadUnsafeAsync();
        }
        catch
        {
            return new List<DownloadHistoryItem>();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task AddAsync(DownloadHistoryItem item)
    {
        await _ioLock.WaitAsync();
        try
        {
            var list = await ReadUnsafeAsync();
            list.Insert(0, item);

            if (list.Count > MaxHistoryItems)
                list = list.Take(MaxHistoryItems).ToList();

            await WriteUnsafeAsync(list);
        }
        catch { }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task RemoveAsync(string id)
    {
        await _ioLock.WaitAsync();
        try
        {
            var list = await ReadUnsafeAsync();
            list.RemoveAll(x => x.Id == id);
            await WriteUnsafeAsync(list);
        }
        catch { }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task ClearHistoryAsync()
    {
        await _ioLock.WaitAsync();
        try
        {
            if (File.Exists(HistoryFilePath))
                File.Delete(HistoryFilePath);
        }
        catch { }
        finally
        {
            _ioLock.Release();
        }
    }

    public int GetArchiveCount()
    {
        try
        {
            if (!File.Exists(ArchiveFilePath)) return 0;

            // Paralel yt-dlp süreçleriyle çakışmaması için FileShare.ReadWrite ile oku
            using var fs = new FileStream(ArchiveFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            int count = 0;
            while (reader.ReadLine() is { } line)
            {
                if (!string.IsNullOrWhiteSpace(line)) count++;
            }
            return count;
        }
        catch
        {
            return 0;
        }
    }

    public void ClearArchive()
    {
        try
        {
            if (File.Exists(ArchiveFilePath))
                File.Delete(ArchiveFilePath);
        }
        catch { }
    }

    private async Task<List<DownloadHistoryItem>> ReadUnsafeAsync()
    {
        if (!File.Exists(HistoryFilePath))
            return new List<DownloadHistoryItem>();

        string json = await File.ReadAllTextAsync(HistoryFilePath);
        return JsonSerializer.Deserialize<List<DownloadHistoryItem>>(json)
               ?? new List<DownloadHistoryItem>();
    }

    private async Task WriteUnsafeAsync(List<DownloadHistoryItem> items)
    {
        string tempPath = HistoryFilePath + ".tmp";
        string json = JsonSerializer.Serialize(items, _jsonOptions);
        await File.WriteAllTextAsync(tempPath, json);
        File.Move(tempPath, HistoryFilePath, overwrite: true);
    }
}