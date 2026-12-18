using System.ComponentModel;

namespace ytDownloader.Models;

public enum VideoCodecPreference
{
    Auto = 0,
    H264 = 1,
    Vp9 = 2,
    Av1 = 3
}

public enum YouTubeUrlKind
{
    SingleVideo,
    PurePlaylist,
    VideoInPlaylist,
    MixVideo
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
    public string Url => $"https://www.youtube.com/watch?v={Id}";
    public string Thumbnail => $"https://img.youtube.com/vi/{Id}/hqdefault.jpg";

    private bool _isAudioMode;
    public bool IsAudioMode
    {
        get => _isAudioMode;
        set
        {
            if (_isAudioMode != value)
            {
                _isAudioMode = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAudioMode)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ModeIcon)));
            }
        }
    }

    public string ModeIcon => IsAudioMode ? "🎵" : "🎬";

    public string CustomFormatId { get; set; } = string.Empty;
    public string CustomFormatName { get; set; } = string.Empty;
    public string SelectedSubtitle { get; set; } = string.Empty;

    public string StatusText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(CustomFormatName)) parts.Add(CustomFormatName);
            if (!string.IsNullOrEmpty(SelectedSubtitle)) parts.Add($"[Altyazı: {SelectedSubtitle}]");
            return string.Join(" ", parts);
        }
    }

    public void RefreshStatus() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));

    private bool _isSelected = true;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public class DownloadRequest
{
    public required string Url { get; init; }
    public required string OutputDirectory { get; init; }
    public bool IsAudioOnly { get; init; }
    public string GlobalQuality { get; init; } = string.Empty;
    public VideoCodecPreference CodecPreference { get; init; } = VideoCodecPreference.Auto;
    public string? CustomFormatId { get; init; }
    public string? CustomFormatName { get; init; }
    public string? SubtitleLanguage { get; init; }
    public bool UseSponsorBlock { get; init; }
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

public record DownloadResult(bool Success, bool WasCancelled, string? ErrorMessage = null);