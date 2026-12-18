using System.ComponentModel;

namespace ytDownloader.Models;

public enum VideoCodecPreference
{
    Auto = 0,
    H264 = 1,
    Vp9 = 2,
    Av1 = 3
}

public enum AudioFormatType
{
    Mp3 = 0,
    M4a = 1,
    Opus = 2,
    Flac = 3,
    Wav = 4
}

public enum YouTubeUrlKind
{
    SingleVideo,
    PurePlaylist,
    VideoInPlaylist,
    MixVideo,
    ExternalMedia
}

public class VideoFormatInfo
{
    public string FormatId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int Height { get; set; }
    public double FileSizeMb { get; set; }

    public override string ToString() => DisplayName;
}

public class VideoMetadata
{
    public string Title { get; set; } = "Bilinmeyen Başlık";
    public string ThumbnailUrl { get; set; } = string.Empty;
    public string DurationText { get; set; } = "--:--";
    public string? OriginalLanguage { get; set; }
}

public class PlaylistMetadata
{
    public string Title { get; set; } = "Oynatma_Listesi";
    public List<PlaylistItem> Items { get; set; } = new();
}

public class PlaylistItem : INotifyPropertyChanged
{
    public int Index { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Url => string.IsNullOrWhiteSpace(_directUrl)
        ? $"https://www.youtube.com/watch?v={Id}"
        : _directUrl;

    private string _directUrl = string.Empty;
    public string DirectUrl
    {
        get => _directUrl;
        set => _directUrl = value;
    }

    private string _thumbnailUrl = string.Empty;
    public string Thumbnail
    {
        get => !string.IsNullOrWhiteSpace(_thumbnailUrl)
            ? _thumbnailUrl
            : (!string.IsNullOrWhiteSpace(Id) ? $"https://img.youtube.com/vi/{Id}/hqdefault.jpg" : string.Empty);
        set => _thumbnailUrl = value;
    }

    private bool _isAudioMode;
    public bool IsAudioMode
    {
        get => _isAudioMode;
        set
        {
            if (_isAudioMode != value)
            {
                _isAudioMode = value;
                OnPropertyChanged(nameof(IsAudioMode));
                OnPropertyChanged(nameof(ModeIcon));
            }
        }
    }

    public string ModeIcon => IsAudioMode ? "🎵" : "🎬";

    public string CustomFormatId { get; set; } = string.Empty;
    public string CustomFormatName { get; set; } = string.Empty;
    public string SelectedSubtitle { get; set; } = string.Empty;

    private double _progress;
    public double Progress
    {
        get => _progress;
        set
        {
            if (Math.Abs(_progress - value) > 0.001)
            {
                _progress = value;
                OnPropertyChanged(nameof(Progress));
            }
        }
    }

    private bool _isDownloadingRow;
    public bool IsDownloadingRow
    {
        get => _isDownloadingRow;
        set
        {
            if (_isDownloadingRow != value)
            {
                _isDownloadingRow = value;
                OnPropertyChanged(nameof(IsDownloadingRow));
            }
        }
    }

    private string _liveStatus = string.Empty;
    public string LiveStatus
    {
        get => _liveStatus;
        set
        {
            if (_liveStatus != value)
            {
                _liveStatus = value;
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string StatusText
    {
        get
        {
            if (!string.IsNullOrEmpty(_liveStatus)) return _liveStatus;

            var parts = new List<string>();
            if (!string.IsNullOrEmpty(CustomFormatName)) parts.Add(CustomFormatName);
            if (!string.IsNullOrEmpty(SelectedSubtitle)) parts.Add($"[Altyazı: {SelectedSubtitle}]");
            return string.Join(" ", parts);
        }
    }

    public void RefreshStatus() => OnPropertyChanged(nameof(StatusText));

    private bool _isSelected = true;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged(nameof(IsSelected));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class DownloadQueueItem : INotifyPropertyChanged
{
    public string QueueId { get; init; } = Guid.NewGuid().ToString("N");
    public required string Url { get; init; }
    public required string Title { get; init; }
    public string Thumbnail { get; init; } = string.Empty;
    public bool IsAudioOnly { get; init; }
    public AudioFormatType AudioFormat { get; init; } = AudioFormatType.Mp3;
    public string GlobalQuality { get; init; } = string.Empty;
    public VideoCodecPreference CodecPreference { get; init; } = VideoCodecPreference.Auto;
    public string CustomFormatId { get; init; } = string.Empty;
    public string CustomFormatName { get; init; } = string.Empty;
    public string SubtitleLanguage { get; init; } = string.Empty;
    public string? ClipSection { get; init; }
    public string? ClipRangeLabel { get; init; }
    public double? ClipDurationSeconds { get; init; }
    public bool ForceExactClipCut { get; init; }
    public bool IsPlaylistItem { get; init; }
    public string PlaylistTitle { get; init; } = "Arsiv";
    public int PlaylistIndex { get; init; } = 1;

    public string SummaryText
    {
        get
        {
            var parts = new List<string>();
            if (IsAudioOnly)
                parts.Add($"🎵 {AudioFormat.ToString().ToUpperInvariant()} ({GlobalQuality})");
            else if (!string.IsNullOrEmpty(CustomFormatName))
                parts.Add($"🎬 {CustomFormatName}");
            else
                parts.Add($"🎬 Video ({GlobalQuality})");

            if (!string.IsNullOrEmpty(SubtitleLanguage))
                parts.Add($"💬 {SubtitleLanguage}");

            if (!string.IsNullOrEmpty(ClipSection))
                parts.Add($"✂️ {ClipSection.TrimStart('*')}");

            return string.Join(" • ", parts);
        }
    }

    private double _progress;
    public double Progress
    {
        get => _progress;
        set
        {
            if (Math.Abs(_progress - value) > 0.001)
            {
                _progress = value;
                OnPropertyChanged(nameof(Progress));
            }
        }
    }

    private bool _isProgressVisible;
    public bool IsProgressVisible
    {
        get => _isProgressVisible;
        set
        {
            if (_isProgressVisible != value)
            {
                _isProgressVisible = value;
                OnPropertyChanged(nameof(IsProgressVisible));
            }
        }
    }

    private string _statusText = "⏳ Sırada bekliyor";
    public string StatusText
    {
        get => _statusText;
        set
        {
            if (_statusText != value)
            {
                _statusText = value;
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    private bool _isCompleted;
    public bool IsCompleted
    {
        get => _isCompleted;
        set
        {
            if (_isCompleted != value)
            {
                _isCompleted = value;
                OnPropertyChanged(nameof(IsCompleted));
            }
        }
    }

    public bool HasError { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class DownloadHistoryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string FormatBadge { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public DateTime DownloadedAt { get; set; } = DateTime.Now;

    public string FormattedDate => DownloadedAt.ToString("dd.MM.yyyy HH:mm");
}

public class DownloadRequest
{
    public required string Url { get; init; }
    public required string OutputDirectory { get; init; }
    public bool IsAudioOnly { get; init; }
    public AudioFormatType AudioFormat { get; init; } = AudioFormatType.Mp3;
    public string GlobalQuality { get; init; } = string.Empty;
    public VideoCodecPreference CodecPreference { get; init; } = VideoCodecPreference.Auto;
    public string? CustomFormatId { get; init; }
    public string? CustomFormatName { get; init; }
    public string? SubtitleLanguage { get; init; }
    public string? ClipSection { get; init; }
    public string? ClipRangeLabel { get; init; }
    public double? ClipDurationSeconds { get; init; }
    public bool ForceExactClipCut { get; init; }
    public int MaxParallelDownloads { get; init; } = 1;
    public bool UseSponsorBlock { get; init; }
    public bool EmbedChapters { get; init; } = true;
    public bool SplitChapters { get; init; }
    public bool PreferOriginalAudio { get; init; } = true;
    public string? RateLimit { get; init; }
    public string? CookiesFilePath { get; init; }
    public string? ArchiveFilePath { get; init; }
    public bool IsPlaylistItem { get; init; }
    public string PlaylistTitle { get; init; } = "Arsiv";
    public int ItemIndex { get; init; } = 1;
    public int TotalCount { get; init; } = 1;
    public string VideoTitle { get; init; } = "Video";
}

public class DownloadProgressInfo
{
    public double? Progress { get; init; }
    public string? CurrentFileLabel { get; init; }
    public string? ProgressText { get; init; }
    public bool IsWarning { get; init; }
}

public record DownloadResult(
    bool Success,
    bool WasCancelled,
    bool SkippedByArchive = false,
    string? OutputFilePath = null,
    string? ErrorMessage = null);