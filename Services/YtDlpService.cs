using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using ytDownloader.Models;

namespace ytDownloader.Services;

public class YtDlpService
{
    private const string FinalFileMarker = "YTDL_FINAL_FILE::";

    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromMinutes(3)
    };

    private static readonly string[] PriorityAutoSubLangs =
    [
        "tr", "en", "en-orig", "de", "fr", "es", "it", "ru", "ar", "ja", "ko"
    ];

    private static readonly string[] AutoPasteMediaDomains =
    [
        "youtube.com", "youtu.be", "instagram.com", "x.com", "twitter.com",
        "tiktok.com", "vimeo.com", "soundcloud.com", "twitch.tv", "reddit.com",
        "facebook.com", "fb.watch", "dailymotion.com", "kick.com", "bilibili.com"
    ];

    private static readonly Regex ProgressRegex = new(
        @"\[download\]\s+([\d.]+)%(?:.*?at\s+([\d.\w]+/?s))?(?:.*?ETA\s+([\d:]+))?",
        RegexOptions.Compiled);

    private static readonly Regex FfmpegTimeRegex = new(
        @"time=(\d{2}):(\d{2}):(\d{2})(?:\.(\d+))?",
        RegexOptions.Compiled);

    private static readonly Regex DestRegex = new(
        @"\[download\] Destination:\s+(.+)$",
        RegexOptions.Compiled);

    private static readonly Regex AlreadyRegex = new(
        @"\[download\]\s+(.+?)\s+has already been downloaded",
        RegexOptions.Compiled);

    private static readonly Regex ArchiveSkipRegex = new(
        @"has already been recorded in the archive",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public string AppDir { get; }
    public string ToolsDir { get; }
    public string YtDlpPath { get; }
    public string FfmpegPath { get; }
    public string FfprobePath { get; }

    public YtDlpService()
    {
        AppDir = AppDomain.CurrentDomain.BaseDirectory
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // SFX geçici klasöre çıksa bile yt-dlp burada kalıcı ve yazılabilir kalır
        ToolsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ytDownloaderPro",
            "bin");

        if (!Directory.Exists(ToolsDir))
            Directory.CreateDirectory(ToolsDir);

        YtDlpPath = Path.Combine(ToolsDir, "yt-dlp.exe");
        FfmpegPath = Path.Combine(AppDir, "ffmpeg.exe");
        FfprobePath = Path.Combine(AppDir, "ffprobe.exe");

        string bundledYtDlp = Path.Combine(AppDir, "yt-dlp.exe");
        if (!File.Exists(YtDlpPath) && File.Exists(bundledYtDlp))
        {
            try
            {
                File.Copy(bundledYtDlp, YtDlpPath, overwrite: false);
            }
            catch { }
        }
    }

    public bool IsFfmpegAvailable => File.Exists(FfmpegPath);
    public bool IsFfprobeAvailable => File.Exists(FfprobePath);
    public bool IsYtDlpAvailable => File.Exists(YtDlpPath);

    public bool ValidateCookiesFile(string? path, out string? errorMessage)
    {
        errorMessage = null;
        if (string.IsNullOrWhiteSpace(path)) return true;

        if (!File.Exists(path))
        {
            errorMessage = "Seçili cookies.txt dosyası diskte bulunamadı.";
            return false;
        }

        try
        {
            bool hasNetscapeHeader = false;
            bool hasCookieRow = false;

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);

            int inspected = 0;
            while (reader.ReadLine() is { } line && inspected < 40)
            {
                inspected++;
                string trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                if (trimmed.Contains("Netscape HTTP Cookie File", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("HTTP Cookie File", StringComparison.OrdinalIgnoreCase))
                {
                    hasNetscapeHeader = true;
                    continue;
                }

                if (!trimmed.StartsWith('#') && trimmed.Split('\t').Length >= 7)
                {
                    hasCookieRow = true;
                    break;
                }
            }

            if (!hasNetscapeHeader && !hasCookieRow)
            {
                errorMessage = "Dosya geçerli Netscape cookies.txt formatında görünmüyor.";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Çerez dosyası okunamadı: {ex.Message}";
            return false;
        }
    }

    public bool TryValidateUrl(
        string? rawInput,
        bool allowMultiPlatform,
        bool isAutoPaste,
        out string normalizedUrl)
    {
        normalizedUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(rawInput)) return false;

        string trimmed = rawInput.Trim();
        if (trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '"' || c == '\''))
            return false;

        string candidate = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                           trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"https://{trimmed}";

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
            return false;

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        string host = uri.Host.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(host) || !host.Contains('.'))
            return false;

        bool isYouTube = IsDomainMatch(host, "youtube.com") || IsDomainMatch(host, "youtu.be");

        if (!allowMultiPlatform)
        {
            if (!isYouTube) return false;
            if (uri.AbsolutePath.Length <= 1 && string.IsNullOrEmpty(uri.Query)) return false;
        }
        else if (isAutoPaste)
        {
            bool isKnownMedia = AutoPasteMediaDomains.Any(d => IsDomainMatch(host, d));
            if (!isKnownMedia) return false;
            if (uri.AbsolutePath.Length <= 1 && string.IsNullOrEmpty(uri.Query)) return false;
        }

        normalizedUrl = uri.AbsoluteUri;
        return true;
    }

    public YouTubeUrlKind AnalyzeUrlKind(string normalizedUrl)
    {
        if (!Uri.TryCreate(normalizedUrl, UriKind.Absolute, out var uri))
            return YouTubeUrlKind.SingleVideo;

        string host = uri.Host.ToLowerInvariant();
        bool isYouTube = IsDomainMatch(host, "youtube.com") || IsDomainMatch(host, "youtu.be");
        if (!isYouTube)
            return YouTubeUrlKind.ExternalMedia;

        var query = HttpUtility.ParseQueryString(uri.Query);
        string? listId = query["list"];
        string? videoId = query["v"];
        bool isShortLink = IsDomainMatch(host, "youtu.be");

        if (string.IsNullOrWhiteSpace(listId))
            return YouTubeUrlKind.SingleVideo;

        if (listId.StartsWith("RD", StringComparison.OrdinalIgnoreCase))
            return YouTubeUrlKind.MixVideo;

        if (!string.IsNullOrWhiteSpace(videoId) || isShortLink)
            return YouTubeUrlKind.VideoInPlaylist;

        return YouTubeUrlKind.PurePlaylist;
    }

    public bool TryBuildClipSection(
        string? startRaw,
        string? endRaw,
        out string? sectionArg,
        out string? rangeLabel,
        out double? durationSeconds,
        out string? errorMessage)
    {
        sectionArg = null;
        rangeLabel = null;
        durationSeconds = null;
        errorMessage = null;

        string s = startRaw?.Trim() ?? string.Empty;
        string e = endRaw?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(s) && string.IsNullOrEmpty(e))
            return true;

        TimeSpan startTs = TimeSpan.Zero;
        TimeSpan? endTs = null;

        if (!string.IsNullOrEmpty(s))
        {
            if (!TryParseTime(s, out startTs))
            {
                errorMessage = "Başlangıç zamanı geçersiz. Örnek: 00:01:30, 01:30 veya 90";
                return false;
            }
        }

        if (!string.IsNullOrEmpty(e))
        {
            if (!TryParseTime(e, out TimeSpan parsedEnd))
            {
                errorMessage = "Bitiş zamanı geçersiz. Örnek: 00:02:45, 02:45 veya 165";
                return false;
            }
            endTs = parsedEnd;
        }

        if (endTs.HasValue && endTs.Value <= startTs)
        {
            errorMessage = "Bitiş zamanı başlangıç zamanından büyük olmalıdır.";
            return false;
        }

        string startFormatted = FormatTimeSpan(startTs);
        string endFormatted = endTs.HasValue ? FormatTimeSpan(endTs.Value) : "inf";
        sectionArg = $"*{startFormatted}-{endFormatted}";

        string startFileTag = startFormatted.Replace(':', '-');
        string endFileTag = endTs.HasValue ? endFormatted.Replace(':', '-') : "son";
        rangeLabel = $"{startFileTag}_{endFileTag}";

        if (endTs.HasValue)
            durationSeconds = (endTs.Value - startTs).TotalSeconds;

        return true;
    }

    public async Task<(bool Ready, string StatusMessage)> EnsureReadyAsync(
        IProgress<string>? statusProgress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(YtDlpPath))
        {
            statusProgress?.Report("yt-dlp bulunamadı, GitHub üzerinden indiriliyor...");
            string tempPath = YtDlpPath + ".tmp";
            try
            {
                Directory.CreateDirectory(ToolsDir);

                using var response = await HttpClient.GetAsync(
                    "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe",
                    HttpCompletionOption.ResponseHeadersRead,
                    ct);
                response.EnsureSuccessStatusCode();

                await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await response.Content.CopyToAsync(fs, ct);
                }

                File.Move(tempPath, YtDlpPath, overwrite: true);
            }
            catch (Exception ex)
            {
                TryDeleteFile(tempPath);
                return (false, $"yt-dlp indirilemedi: {ex.Message}");
            }
        }

        statusProgress?.Report("yt-dlp güncelliği kontrol ediliyor...");
        try
        {
            using var updateCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            updateCts.CancelAfter(TimeSpan.FromSeconds(60));

            var (exitCode, _, _) = await RunCaptureAsync(["-U"], updateCts.Token);
            return exitCode == 0
                ? (true, "Sistem hazır! Sürüm güncel.")
                : (true, "Sistem hazır (güncelleme kontrolü atlandı).");
        }
        catch
        {
            return (true, "Sistem hazır (çevrimdışı veya güncelleme zaman aşımı).");
        }
    }

    public async Task<VideoMetadata> FetchSingleVideoInfoAsync(
        string url,
        string? cookiesPath = null,
        CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));

        var args = new List<string> { "--dump-json", "--no-playlist", "--no-warnings" };
        AddCookiesArg(args, cookiesPath);
        args.Add("--");
        args.Add(url);

        var (exitCode, stdout, stderr) = await RunCaptureAsync(args, timeoutCts.Token);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            throw new InvalidOperationException(ExtractFriendlyError(stderr, "Video bilgisi alınamadı."));

        string firstLine = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0];
        using var doc = JsonDocument.Parse(firstLine);
        var root = doc.RootElement;

        string duration = "--:--";
        if (root.TryGetProperty("duration_string", out var durEl) && durEl.ValueKind == JsonValueKind.String)
            duration = durEl.GetString() ?? "--:--";
        else if (root.TryGetProperty("duration", out var durSec) && durSec.ValueKind == JsonValueKind.Number)
            duration = FormatTimeSpan(TimeSpan.FromSeconds(durSec.GetDouble()));

        return new VideoMetadata
        {
            Title = root.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? "Bilinmeyen Başlık" : "Bilinmeyen Başlık",
            ThumbnailUrl = root.TryGetProperty("thumbnail", out var thEl) ? thEl.GetString() ?? string.Empty : string.Empty,
            DurationText = duration,
            OriginalLanguage = root.TryGetProperty("language", out var langEl) ? langEl.GetString() : null
        };
    }

    public async Task<PlaylistMetadata> FetchPlaylistInfoAsync(
        string url,
        bool defaultAudioMode,
        string? cookiesPath = null,
        CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(90));

        var args = new List<string> { "--dump-json", "--flat-playlist", "--no-warnings" };
        AddCookiesArg(args, cookiesPath);
        args.Add("--");
        args.Add(url);

        var (exitCode, stdout, stderr) = await RunCaptureAsync(args, timeoutCts.Token);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            throw new InvalidOperationException(ExtractFriendlyError(stderr, "Oynatma listesi alınamadı."));

        var lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var metadata = new PlaylistMetadata();
        int index = 1;

        foreach (var line in lines)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;

                if (index == 1 &&
                    root.TryGetProperty("playlist_title", out var ptEl) &&
                    ptEl.ValueKind == JsonValueKind.String)
                {
                    string? parsedTitle = ptEl.GetString();
                    if (!string.IsNullOrWhiteSpace(parsedTitle))
                        metadata.Title = parsedTitle;
                }

                string id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
                string directUrl = root.TryGetProperty("url", out var uEl) ? uEl.GetString() ?? string.Empty : string.Empty;

                if (string.IsNullOrWhiteSpace(id) && string.IsNullOrWhiteSpace(directUrl)) continue;

                string title = root.TryGetProperty("title", out var titleEl)
                    ? titleEl.GetString() ?? "Bilinmeyen Başlık"
                    : "Bilinmeyen Başlık";

                if (title is "[Deleted video]" or "[Private video]") continue;

                string thumb = string.Empty;
                if (root.TryGetProperty("thumbnails", out var thumbsEl) &&
                    thumbsEl.ValueKind == JsonValueKind.Array &&
                    thumbsEl.GetArrayLength() > 0 &&
                    thumbsEl[0].TryGetProperty("url", out var firstThumbUrl))
                {
                    thumb = firstThumbUrl.GetString() ?? string.Empty;
                }

                metadata.Items.Add(new PlaylistItem
                {
                    Index = index++,
                    Id = id,
                    DirectUrl = directUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? directUrl : string.Empty,
                    Thumbnail = thumb,
                    Title = title,
                    IsAudioMode = defaultAudioMode
                });
            }
            catch (JsonException) { }
        }

        return metadata;
    }

    public async Task<List<string>> FetchSubtitlesAsync(
        string url,
        string? cookiesPath = null,
        CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));

        var args = new List<string> { "--dump-json", "--no-playlist", "--no-warnings" };
        AddCookiesArg(args, cookiesPath);
        args.Add("--");
        args.Add(url);

        var (exitCode, stdout, stderr) = await RunCaptureAsync(args, timeoutCts.Token);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            throw new InvalidOperationException(ExtractFriendlyError(stderr, "Altyazı bilgisi alınamadı."));

        string firstLine = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0];
        using var doc = JsonDocument.Parse(firstLine);
        var root = doc.RootElement;

        string? videoLang = root.TryGetProperty("language", out var lEl) ? lEl.GetString() : null;

        var manualSubs = new List<string>();
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (root.TryGetProperty("subtitles", out var subs) && subs.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in subs.EnumerateObject())
            {
                if (prop.Name.Equals("live_chat", StringComparison.OrdinalIgnoreCase)) continue;
                if (seenCodes.Add(prop.Name))
                    manualSubs.Add(prop.Name);
            }
        }

        var orderedManual = manualSubs
            .OrderBy(lang => GetLanguagePriority(lang, videoLang))
            .ThenBy(lang => lang, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var autoSubs = new List<string>();
        if (root.TryGetProperty("automatic_captions", out var autoEl) && autoEl.ValueKind == JsonValueKind.Object)
        {
            var allowedAuto = new HashSet<string>(PriorityAutoSubLangs, StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(videoLang))
            {
                allowedAuto.Add(videoLang);
                allowedAuto.Add($"{videoLang}-orig");
            }

            foreach (var prop in autoEl.EnumerateObject())
            {
                if (!allowedAuto.Contains(prop.Name)) continue;
                if (seenCodes.Add(prop.Name))
                    autoSubs.Add($"{prop.Name} (Oto)");
            }
        }

        var orderedAuto = autoSubs
            .OrderBy(label => GetLanguagePriority(label.Replace(" (Oto)", ""), videoLang))
            .ThenBy(label => label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return [.. orderedManual, .. orderedAuto];
    }

    public async Task<List<VideoFormatInfo>> FetchFormatsAsync(
        string url,
        string? cookiesPath = null,
        CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));

        var args = new List<string> { "--dump-json", "--no-playlist", "--no-warnings" };
        AddCookiesArg(args, cookiesPath);
        args.Add("--");
        args.Add(url);

        var (exitCode, stdout, stderr) = await RunCaptureAsync(args, timeoutCts.Token);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            throw new InvalidOperationException(ExtractFriendlyError(stderr, "Format listesi alınamadı."));

        string firstLine = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0];
        using var doc = JsonDocument.Parse(firstLine);
        var formats = new List<VideoFormatInfo>();

        if (doc.RootElement.TryGetProperty("formats", out var formatsArray) &&
            formatsArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var fmt in formatsArray.EnumerateArray())
            {
                string vcodec = fmt.TryGetProperty("vcodec", out var vc) ? vc.GetString() ?? "none" : "none";
                if (vcodec == "none" || vcodec.Contains("images", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!fmt.TryGetProperty("height", out var hEl) || hEl.ValueKind != JsonValueKind.Number)
                    continue;

                int height = hEl.GetInt32();
                if (height <= 0) continue;

                string ext = fmt.TryGetProperty("ext", out var ex) ? ex.GetString() ?? "" : "";
                string formatId = fmt.TryGetProperty("format_id", out var fIdEl) ? fIdEl.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(formatId)) continue;

                double fps = fmt.TryGetProperty("fps", out var fpsEl) && fpsEl.ValueKind == JsonValueKind.Number
                    ? fpsEl.GetDouble()
                    : 0;

                double filesizeMb = 0;
                if (fmt.TryGetProperty("filesize", out var fs) && fs.ValueKind == JsonValueKind.Number)
                    filesizeMb = fs.GetDouble() / (1024d * 1024d);
                else if (fmt.TryGetProperty("filesize_approx", out var fsa) && fsa.ValueKind == JsonValueKind.Number)
                    filesizeMb = fsa.GetDouble() / (1024d * 1024d);

                string codecShort = vcodec.Contains("avc", StringComparison.OrdinalIgnoreCase) ? "H264"
                    : vcodec.Contains("vp9", StringComparison.OrdinalIgnoreCase) ? "VP9"
                    : vcodec.Contains("av01", StringComparison.OrdinalIgnoreCase) ? "AV1"
                    : vcodec;

                string fpsSuffix = fps >= 50 ? $"{Math.Round(fps)}fps" : string.Empty;
                string sizeStr = filesizeMb > 0 ? $"~{filesizeMb:F1} MB" : "Boyut bilinmiyor";

                formats.Add(new VideoFormatInfo
                {
                    FormatId = formatId,
                    Height = height,
                    FileSizeMb = filesizeMb,
                    DisplayName = $"{height}p{fpsSuffix} | {ext.ToUpperInvariant()} ({codecShort}) | {sizeStr}"
                });
            }
        }

        return formats
            .OrderByDescending(f => f.Height)
            .ThenByDescending(f => f.FileSizeMb)
            .ToList();
    }

    public async Task<DownloadResult> DownloadThumbnailOnlyAsync(
        string url,
        string outputDir,
        string? cookiesPath = null,
        CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));

        string targetDir = Path.Combine(outputDir, "Kapaklar");
        Directory.CreateDirectory(targetDir);

        var args = new List<string>
        {
            "--skip-download",
            "--no-playlist",
            "--no-warnings",
            "--windows-filenames",
            "--trim-filenames", "140",
            "--write-thumbnail",
            "--convert-thumbnails", "jpg",
            "--ffmpeg-location", AppDir,
            "-o", Path.Combine(targetDir, "%(title)s.%(ext)s")
        };

        AddCookiesArg(args, cookiesPath);
        args.Add("--");
        args.Add(url);

        var (exitCode, _, stderr) = await RunCaptureAsync(args, timeoutCts.Token);
        return exitCode == 0
            ? new DownloadResult(true, false, OutputFilePath: targetDir)
            : new DownloadResult(false, false, ErrorMessage: ExtractFriendlyError(stderr, "Kapak indirilemedi."));
    }

    public async Task<DownloadResult> DownloadSubtitleOnlyAsync(
        string url,
        string subtitleLang,
        string outputDir,
        string? cookiesPath = null,
        CancellationToken ct = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));

        string targetDir = Path.Combine(outputDir, "Altyazilar");
        Directory.CreateDirectory(targetDir);

        bool isAuto = subtitleLang.Contains("(Oto)", StringComparison.OrdinalIgnoreCase);
        string cleanLang = subtitleLang.Replace(" (Oto)", "", StringComparison.OrdinalIgnoreCase).Trim();

        var args = new List<string>
        {
            "--skip-download",
            "--no-playlist",
            "--no-warnings",
            "--windows-filenames",
            "--trim-filenames", "140",
            isAuto ? "--write-auto-subs" : "--write-subs",
            "--sub-langs", cleanLang,
            "--convert-subs", "srt",
            "--ffmpeg-location", AppDir,
            "-o", Path.Combine(targetDir, "%(title)s.%(ext)s")
        };

        AddCookiesArg(args, cookiesPath);
        args.Add("--");
        args.Add(url);

        var (exitCode, _, stderr) = await RunCaptureAsync(args, timeoutCts.Token);
        return exitCode == 0
            ? new DownloadResult(true, false, OutputFilePath: targetDir)
            : new DownloadResult(false, false, ErrorMessage: ExtractFriendlyError(stderr, "Altyazı indirilemedi."));
    }

    public async Task<DownloadResult> DownloadAsync(
        DownloadRequest request,
        IProgress<DownloadProgressInfo> progress,
        CancellationToken ct)
    {
        // Kesit indirmede YouTube+FFmpeg doğrudan HTTP kısıtlaması/donmasını aşmak için
        // 2 aşamalı yerel kesim motorunu kullan (1: yt-dlp tam hız indir -> 2: yerel FFmpeg kes)
        if (!string.IsNullOrWhiteSpace(request.ClipSection))
            return await DownloadClipTwoStepAsync(request, progress, ct);

        return await RunYtDlpDownloadAsync(request, progress, ct);
    }

    private async Task<DownloadResult> DownloadClipTwoStepAsync(
        DownloadRequest request,
        IProgress<DownloadProgressInfo> progress,
        CancellationToken ct)
    {
        if (!TryParseClipSection(request.ClipSection!, out string startFormatted, out double? durationSeconds))
            return new DownloadResult(false, false, ErrorMessage: "Kesit zaman aralığı çözümlenemedi.");

        durationSeconds ??= request.ClipDurationSeconds;

        string tempDir = Path.Combine(Path.GetTempPath(), "ytDownloader_ClipTmp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        string safePlaylistTitle = SanitizePathSegment(request.PlaylistTitle, "Arsiv");
        string targetDir = request.IsPlaylistItem
            ? Path.Combine(request.OutputDirectory, "Playlist_Arsivleri", safePlaylistTitle)
            : Path.Combine(request.OutputDirectory, "Tekli_Indirmeler");
        Directory.CreateDirectory(targetDir);

        string? finalOutputPath = null;

        try
        {
            // AŞAMA 1: Kaynağı yt-dlp'nin kendi motoruyla tam hızda geçici klasöre indir
            var stage1Progress = new Progress<DownloadProgressInfo>(info =>
            {
                progress.Report(new DownloadProgressInfo
                {
                    Progress = info.Progress.HasValue ? info.Progress.Value * 0.85 : null,
                    CurrentFileLabel = info.CurrentFileLabel is not null
                        ? $"✂️ [1/2] {info.CurrentFileLabel.TrimStart('⬇', ' ')}"
                        : null,
                    ProgressText = !string.IsNullOrEmpty(info.ProgressText)
                        ? $"[1/2 Kaynak] {info.ProgressText}"
                        : null,
                    IsWarning = info.IsWarning
                });
            });

            var tempArgs = BuildClipSourceArguments(request, tempDir);
            var stage1Result = await ExecuteYtDlpProcessAsync(tempArgs, request, stage1Progress, ct);

            if (stage1Result.WasCancelled)
                return stage1Result;

            if (!stage1Result.Success)
                return stage1Result;

            string? sourceFile = stage1Result.OutputFilePath;
            if (string.IsNullOrWhiteSpace(sourceFile) || !File.Exists(sourceFile))
            {
                sourceFile = Directory.GetFiles(tempDir)
                    .Where(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase) &&
                                !f.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => new FileInfo(f).Length)
                    .FirstOrDefault();
            }

            if (string.IsNullOrWhiteSpace(sourceFile) || !File.Exists(sourceFile))
                return new DownloadResult(false, false, ErrorMessage: "Kesit için indirilen kaynak dosya bulunamadı.");

            // AŞAMA 2: Yerel FFmpeg ile anlık kesim
            bool isCustomFormat = !string.IsNullOrWhiteSpace(request.CustomFormatId);
            string fileSuffix = BuildFileSuffix(request, isCustomFormat);
            string baseTitle = Path.GetFileNameWithoutExtension(sourceFile);
            string outputExt = request.IsAudioOnly
                ? GetAudioExtension(request.AudioFormat)
                : Path.GetExtension(sourceFile);

            string finalFileName = request.IsPlaylistItem
                ? $"{request.ItemIndex:00} - {baseTitle} ({fileSuffix}){outputExt}"
                : $"{baseTitle} ({fileSuffix}){outputExt}";

            finalOutputPath = Path.Combine(targetDir, finalFileName);

            progress.Report(new DownloadProgressInfo
            {
                Progress = 0.86,
                CurrentFileLabel = $"✂️ [2/2] Kesiliyor: {finalFileName}",
                ProgressText = "[2/2 Kesim] FFmpeg yerel kesim yapıyor..."
            });

            var ffResult = await RunLocalFfmpegTrimAsync(
                sourceFile,
                finalOutputPath,
                startFormatted,
                durationSeconds,
                request,
                progress,
                ct);

            if (ffResult.WasCancelled)
            {
                TryDeleteFile(finalOutputPath);
                return ffResult;
            }

            if (!ffResult.Success)
            {
                TryDeleteFile(finalOutputPath);
                return ffResult;
            }

            if (!File.Exists(finalOutputPath) || new FileInfo(finalOutputPath).Length < 512)
            {
                TryDeleteFile(finalOutputPath);
                return new DownloadResult(
                    false,
                    false,
                    ErrorMessage: "Kesit aralığı video süresinin dışında kaldı veya boş dosya oluştu.");
            }

            progress.Report(new DownloadProgressInfo
            {
                Progress = 1.0,
                CurrentFileLabel = $"✅ {finalFileName}",
                ProgressText = "Kesit hazır!"
            });

            return new DownloadResult(true, false, OutputFilePath: finalOutputPath);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private async Task<DownloadResult> RunLocalFfmpegTrimAsync(
        string inputPath,
        string outputPath,
        string startFormatted,
        double? durationSeconds,
        DownloadRequest req,
        IProgress<DownloadProgressInfo> progress,
        CancellationToken ct)
    {
        var ffArgs = new List<string>
        {
            "-y",
            "-nostdin",
            "-hide_banner",
            "-loglevel", "error",
            "-stats",
            "-ss", startFormatted,
            "-i", inputPath
        };

        if (durationSeconds is > 0)
        {
            ffArgs.Add("-t");
            ffArgs.Add(durationSeconds.Value.ToString("0.###", CultureInfo.InvariantCulture));
        }

        if (req.IsAudioOnly)
        {
            ffArgs.Add("-vn");
            ffArgs.Add("-map_metadata");
            ffArgs.Add("0");

            string kbps = Regex.Match(req.GlobalQuality, @"\d+").Value;
            if (string.IsNullOrEmpty(kbps)) kbps = "192";

            switch (req.AudioFormat)
            {
                case AudioFormatType.M4a:
                    ffArgs.AddRange(["-c:a", "aac", "-b:a", $"{kbps}k"]);
                    break;
                case AudioFormatType.Opus:
                    ffArgs.AddRange(["-c:a", "libopus", "-b:a", $"{kbps}k"]);
                    break;
                case AudioFormatType.Flac:
                    ffArgs.AddRange(["-c:a", "flac"]);
                    break;
                case AudioFormatType.Wav:
                    ffArgs.AddRange(["-c:a", "pcm_s16le"]);
                    break;
                default:
                    ffArgs.AddRange(["-c:a", "libmp3lame", "-b:a", $"{kbps}k"]);
                    break;
            }
        }
        else
        {
            bool isMp4 = outputPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);

            if (req.ForceExactClipCut)
            {
                ffArgs.AddRange(["-map", "0:v:0", "-map", "0:a?"]);
                if (!isMp4)
                    ffArgs.AddRange(["-map", "0:s?", "-c:s", "copy"]);

                ffArgs.AddRange([
                    "-c:v", "libx264",
                    "-preset", "veryfast",
                    "-crf", "18",
                    "-pix_fmt", "yuv420p",
                    "-c:a", "aac",
                    "-b:a", "192k"
                ]);
            }
            else
            {
                ffArgs.AddRange([
                    "-map", "0",
                    "-c", "copy",
                    "-avoid_negative_ts", "make_zero"
                ]);
            }

            if (isMp4)
                ffArgs.AddRange(["-movflags", "+faststart"]);
        }

        ffArgs.Add(outputPath);

        var psi = new ProcessStartInfo
        {
            FileName = FfmpegPath,
            WorkingDirectory = AppDir,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var arg in ffArgs)
            psi.ArgumentList.Add(arg);

        var stderrTail = new ConcurrentQueue<string>();
        var stdoutEof = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrEof = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var process = new Process { StartInfo = psi };

        process.OutputDataReceived += (sender, e) =>
        {
            if (e.Data is null) stdoutEof.TrySetResult(true);
        };

        process.ErrorDataReceived += (sender, e) =>
        {
            if (e.Data is null)
            {
                stderrEof.TrySetResult(true);
                return;
            }

            if (ct.IsCancellationRequested || string.IsNullOrEmpty(e.Data)) return;

            var ffMatch = FfmpegTimeRegex.Match(e.Data);
            if (ffMatch.Success)
            {
                int hh = int.Parse(ffMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                int mm = int.Parse(ffMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                int ss = int.Parse(ffMatch.Groups[3].Value, CultureInfo.InvariantCulture);
                double elapsed = hh * 3600d + mm * 60d + ss;

                if (durationSeconds is > 0)
                {
                    double ratio = Math.Clamp(elapsed / durationSeconds.Value, 0.0, 1.0);
                    progress.Report(new DownloadProgressInfo
                    {
                        Progress = 0.85 + (ratio * 0.14),
                        ProgressText = $"[2/2 Kesim] {hh:00}:{mm:00}:{ss:00} (% {ratio * 100:F0})"
                    });
                }
                else
                {
                    progress.Report(new DownloadProgressInfo
                    {
                        ProgressText = $"[2/2 Kesim] İşleniyor: {hh:00}:{mm:00}:{ss:00}"
                    });
                }
                return;
            }

            stderrTail.Enqueue(e.Data);
            while (stderrTail.Count > 10) stderrTail.TryDequeue(out _);
        };

        using var cancelRegistration = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch { }
        });

        try
        {
            if (!process.Start())
                return new DownloadResult(false, false, ErrorMessage: "ffmpeg.exe başlatılamadı.");

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdoutEof.Task, stderrEof.Task);

            if (ct.IsCancellationRequested)
                return new DownloadResult(false, true, ErrorMessage: "Kullanıcı iptal etti.");

            if (process.ExitCode != 0)
            {
                string err = ExtractFriendlyError(
                    string.Join("\n", stderrTail),
                    $"FFmpeg kesim hatası (kod: {process.ExitCode}).");
                return new DownloadResult(false, false, ErrorMessage: err);
            }

            return new DownloadResult(true, false, OutputFilePath: outputPath);
        }
        catch (OperationCanceledException)
        {
            return new DownloadResult(false, true, ErrorMessage: "Kullanıcı iptal etti.");
        }
        catch (Exception ex)
        {
            return new DownloadResult(false, false, ErrorMessage: ex.Message);
        }
    }

    private Task<DownloadResult> RunYtDlpDownloadAsync(
        DownloadRequest request,
        IProgress<DownloadProgressInfo> progress,
        CancellationToken ct)
    {
        var args = BuildDownloadArguments(request);
        return ExecuteYtDlpProcessAsync(args, request, progress, ct);
    }

    private async Task<DownloadResult> ExecuteYtDlpProcessAsync(
        List<string> args,
        DownloadRequest request,
        IProgress<DownloadProgressInfo> progress,
        CancellationToken ct)
    {
        var psi = CreateStartInfo(args);

        var stderrTail = new ConcurrentQueue<string>();
        var stdoutEof = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrEof = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        string? finalFilePath = null;
        bool skippedByArchive = false;

        string currentIcon = request.IsAudioOnly ? "🎵" : "🎬";
        string displayTitle = request.IsPlaylistItem
            ? $"{request.ItemIndex:00} - {request.VideoTitle}"
            : request.VideoTitle;

        progress.Report(new DownloadProgressInfo
        {
            Progress = 0,
            CurrentFileLabel = $"⬇ {displayTitle}",
            ProgressText = "Bağlantı kuruluyor..."
        });

        using var process = new Process { StartInfo = psi };

        process.OutputDataReceived += (sender, e) =>
        {
            if (e.Data is null)
            {
                stdoutEof.TrySetResult(true);
                return;
            }

            if (ct.IsCancellationRequested || string.IsNullOrEmpty(e.Data)) return;

            if (e.Data.StartsWith(FinalFileMarker, StringComparison.Ordinal))
            {
                string captured = e.Data[FinalFileMarker.Length..].Trim();
                if (!string.IsNullOrWhiteSpace(captured) && !captured.Equals("NA", StringComparison.OrdinalIgnoreCase))
                    finalFilePath = captured;
                return;
            }

            if (ArchiveSkipRegex.IsMatch(e.Data))
            {
                skippedByArchive = true;
                progress.Report(new DownloadProgressInfo
                {
                    Progress = 1.0,
                    CurrentFileLabel = $"⏭ Arşivde mevcut: {displayTitle}",
                    ProgressText = "Arşivde kayıtlı olduğu için atlandı."
                });
                return;
            }

            HandleOutputLine(e.Data, request, currentIcon, progress);
        };

        process.ErrorDataReceived += (sender, e) =>
        {
            if (e.Data is null)
            {
                stderrEof.TrySetResult(true);
                return;
            }

            if (ct.IsCancellationRequested || string.IsNullOrEmpty(e.Data)) return;

            stderrTail.Enqueue(e.Data);
            while (stderrTail.Count > 10) stderrTail.TryDequeue(out _);

            if (e.Data.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
            {
                progress.Report(new DownloadProgressInfo
                {
                    ProgressText = e.Data,
                    IsWarning = true
                });
            }
        };

        using var cancelRegistration = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch { }
        });

        try
        {
            if (!process.Start())
                return new DownloadResult(false, false, ErrorMessage: "yt-dlp süreci başlatılamadı.");

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdoutEof.Task, stderrEof.Task);

            if (ct.IsCancellationRequested)
                return new DownloadResult(false, true, ErrorMessage: "Kullanıcı iptal etti.");

            if (process.ExitCode != 0)
            {
                string err = ExtractFriendlyError(
                    string.Join("\n", stderrTail),
                    $"İndirme hata koduyla sonlandı ({process.ExitCode}).");
                return new DownloadResult(false, false, ErrorMessage: err);
            }

            return new DownloadResult(
                Success: true,
                WasCancelled: false,
                SkippedByArchive: skippedByArchive,
                OutputFilePath: finalFilePath);
        }
        catch (OperationCanceledException)
        {
            return new DownloadResult(false, true, ErrorMessage: "Kullanıcı iptal etti.");
        }
        catch (Exception ex)
        {
            return new DownloadResult(false, false, ErrorMessage: ex.Message);
        }
    }

    private List<string> BuildClipSourceArguments(DownloadRequest req, string tempDir)
    {
        bool isCustomFormat = !string.IsNullOrWhiteSpace(req.CustomFormatId);
        int concurrentFragments = req.MaxParallelDownloads switch
        {
            >= 3 => 1,
            2 => 2,
            _ => 4
        };

        var args = new List<string>
        {
            "--newline",
            "--progress",
            "--no-color",
            "--no-warnings",
            "--no-quiet",
            "--no-playlist",
            "--no-simulate",
            "--print", $"after_move:{FinalFileMarker}%(filepath,_filename)s",
            "--windows-filenames",
            "--trim-filenames", "110",
            "--no-write-info-json",
            "--clean-info-json",
            "--retries", "10",
            "--fragment-retries", "10",
            "--retry-sleep", "linear=1::2",
            "--file-access-retries", "10",
            "--ffmpeg-location", AppDir
        };

        if (concurrentFragments > 1)
        {
            args.Add("-N");
            args.Add(concurrentFragments.ToString(CultureInfo.InvariantCulture));
        }

        AddCookiesArg(args, req.CookiesFilePath);

        if (!string.IsNullOrWhiteSpace(req.RateLimit))
        {
            args.Add("--limit-rate");
            args.Add(req.RateLimit);
        }

        if (req.IsAudioOnly)
        {
            // Ses kesitinde tüm dosyayı dönüştürmeden sadece ham sesi indir; 2. aşamada FFmpeg yalnızca kesiti dönüştürür
            string audioSelector = req.PreferOriginalAudio
                ? "bestaudio[format_note*=original]/bestaudio/best"
                : "bestaudio/best";

            args.AddRange(["-f", audioSelector]);
        }
        else
        {
            bool hasSubtitle = !string.IsNullOrWhiteSpace(req.SubtitleLanguage);
            string mergeFmt = (hasSubtitle || req.CodecPreference == VideoCodecPreference.Vp9)
                ? "mkv"
                : "mp4";

            string audioGroup = BuildAudioGroupForVideo(req.CodecPreference, req.PreferOriginalAudio);
            string formatExpr = isCustomFormat
                ? $"{req.CustomFormatId}+{audioGroup}/{req.CustomFormatId}/bestvideo+bestaudio/best"
                : BuildVideoFormatExpression(req.GlobalQuality, req.CodecPreference, audioGroup);

            args.AddRange([
                "-f", formatExpr,
                "--merge-output-format", mergeFmt
            ]);

            if (hasSubtitle)
            {
                bool isAuto = req.SubtitleLanguage!.Contains("(Oto)", StringComparison.OrdinalIgnoreCase);
                string cleanLang = req.SubtitleLanguage.Replace(" (Oto)", "", StringComparison.OrdinalIgnoreCase).Trim();

                args.AddRange([
                    isAuto ? "--write-auto-subs" : "--write-subs",
                    "--sub-langs", cleanLang,
                    "--convert-subs", "srt",
                    "--embed-subs",
                    "--compat-options", "no-keep-subs"
                ]);
            }
        }

        args.Add("-o");
        args.Add(Path.Combine(tempDir, "%(title)s.%(ext)s"));
        args.Add("--");
        args.Add(req.Url);

        return args;
    }

    private List<string> BuildDownloadArguments(DownloadRequest req)
    {
        bool isCustomFormat = !string.IsNullOrWhiteSpace(req.CustomFormatId);
        string fileSuffix = BuildFileSuffix(req, isCustomFormat);

        string safePlaylistTitle = SanitizePathSegment(req.PlaylistTitle, "Arsiv");
        string targetDir = req.IsPlaylistItem
            ? Path.Combine(req.OutputDirectory, "Playlist_Arsivleri", safePlaylistTitle)
            : Path.Combine(req.OutputDirectory, "Tekli_Indirmeler");

        Directory.CreateDirectory(targetDir);

        string outputTemplate = req.IsPlaylistItem
            ? Path.Combine(targetDir, $"{req.ItemIndex:00} - %(title)s ({fileSuffix}).%(ext)s")
            : Path.Combine(targetDir, $"%(title)s ({fileSuffix}).%(ext)s");

        // Paralel indirme arttıkça parça sayısını (-N) düşür; büyük dosyalarda YouTube 403/kopmasını önler
        int concurrentFragments = req.MaxParallelDownloads switch
        {
            >= 3 => 1,
            2 => 2,
            _ => 4
        };

        var args = new List<string>
        {
            "--newline",
            "--progress",
            "--no-color",
            "--no-warnings",
            "--no-quiet",
            "--no-playlist",
            "--no-simulate",
            "--print", $"after_move:{FinalFileMarker}%(filepath,_filename)s",
            "--continue",
            "--windows-filenames",
            "--trim-filenames", "140",
            "--no-write-info-json",
            "--clean-info-json",
            "--retries", "10",
            "--fragment-retries", "10",
            "--retry-sleep", "linear=1::2",
            "--file-access-retries", "10",
            "--ffmpeg-location", AppDir
        };

        if (concurrentFragments > 1)
        {
            args.Add("-N");
            args.Add(concurrentFragments.ToString(CultureInfo.InvariantCulture));
        }

        AddCookiesArg(args, req.CookiesFilePath);

        if (!string.IsNullOrWhiteSpace(req.ArchiveFilePath))
        {
            args.Add("--download-archive");
            args.Add(req.ArchiveFilePath);
        }

        if (!string.IsNullOrWhiteSpace(req.RateLimit))
        {
            args.Add("--limit-rate");
            args.Add(req.RateLimit);
        }

        if (req.UseSponsorBlock)
        {
            args.Add("--sponsorblock-remove");
            args.Add("all");
        }

        if (req.EmbedChapters)
            args.Add("--embed-chapters");

        if (req.SplitChapters)
        {
            string chaptersDir = Path.Combine(req.OutputDirectory, "Bolumler");
            Directory.CreateDirectory(chaptersDir);

            args.Add("--split-chapters");
            args.Add("-o");
            args.Add($"chapter:{Path.Combine(chaptersDir, "%(title)s", "%(section_number)02d - %(section_title)s.%(ext)s")}");
        }

        if (req.IsAudioOnly)
        {
            string audioSelector = req.PreferOriginalAudio
                ? "bestaudio[format_note*=original]/bestaudio/best"
                : "bestaudio/best";

            string formatName = req.AudioFormat switch
            {
                AudioFormatType.M4a => "m4a",
                AudioFormatType.Opus => "opus",
                AudioFormatType.Flac => "flac",
                AudioFormatType.Wav => "wav",
                _ => "mp3"
            };

            args.AddRange([
                "-f", audioSelector,
                "-x",
                "--audio-format", formatName,
                "--embed-metadata"
            ]);

            bool isLossless = req.AudioFormat is AudioFormatType.Flac or AudioFormatType.Wav;
            if (!isLossless)
            {
                string kbps = Regex.Match(req.GlobalQuality, @"\d+").Value;
                if (string.IsNullOrEmpty(kbps)) kbps = "192";
                args.Add("--audio-quality");
                args.Add($"{kbps}K");
            }

            if (req.AudioFormat != AudioFormatType.Wav)
                args.Add("--embed-thumbnail");
        }
        else
        {
            bool hasSubtitle = !string.IsNullOrWhiteSpace(req.SubtitleLanguage);
            string mergeFmt = (hasSubtitle || req.CodecPreference == VideoCodecPreference.Vp9)
                ? "mkv"
                : "mp4";

            string audioGroup = BuildAudioGroupForVideo(req.CodecPreference, req.PreferOriginalAudio);
            string formatExpr = isCustomFormat
                ? $"{req.CustomFormatId}+{audioGroup}/{req.CustomFormatId}/bestvideo+bestaudio/best"
                : BuildVideoFormatExpression(req.GlobalQuality, req.CodecPreference, audioGroup);

            args.AddRange([
                "-f", formatExpr,
                "--merge-output-format", mergeFmt,
                "--embed-metadata"
            ]);

            if (hasSubtitle)
            {
                bool isAuto = req.SubtitleLanguage!.Contains("(Oto)", StringComparison.OrdinalIgnoreCase);
                string cleanLang = req.SubtitleLanguage.Replace(" (Oto)", "", StringComparison.OrdinalIgnoreCase).Trim();

                args.AddRange([
                    isAuto ? "--write-auto-subs" : "--write-subs",
                    "--sub-langs", cleanLang,
                    "--convert-subs", "srt",
                    "--embed-subs",
                    "--compat-options", "no-keep-subs"
                ]);
            }
        }

        args.Add("-o");
        args.Add(outputTemplate);
        args.Add("--");
        args.Add(req.Url);

        return args;
    }

    private static string GetAudioExtension(AudioFormatType fmt) => fmt switch
    {
        AudioFormatType.M4a => ".m4a",
        AudioFormatType.Opus => ".opus",
        AudioFormatType.Flac => ".flac",
        AudioFormatType.Wav => ".wav",
        _ => ".mp3"
    };

    private static bool TryParseClipSection(
        string sectionArg,
        out string startFormatted,
        out double? durationSeconds)
    {
        startFormatted = "00:00:00";
        durationSeconds = null;

        string clean = sectionArg.Trim().TrimStart('*');
        string[] parts = clean.Split('-', 2);
        if (parts.Length != 2) return false;

        if (!TryParseTime(parts[0].Trim(), out var startTs)) return false;
        startFormatted = FormatTimeSpan(startTs);

        string endPart = parts[1].Trim();
        if (!endPart.Equals("inf", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseTime(endPart, out var endTs) || endTs <= startTs) return false;
            durationSeconds = (endTs - startTs).TotalSeconds;
        }

        return true;
    }

    private static string BuildAudioGroupForVideo(VideoCodecPreference codec, bool preferOriginal)
    {
        if (codec == VideoCodecPreference.Vp9)
        {
            return preferOriginal
                ? "(bestaudio[format_note*=original]/bestaudio)"
                : "bestaudio";
        }

        return preferOriginal
            ? "(bestaudio[format_note*=original][ext=m4a]/bestaudio[format_note*=original]/bestaudio[ext=m4a]/bestaudio)"
            : "(bestaudio[ext=m4a]/bestaudio)";
    }

    private static string BuildVideoFormatExpression(
        string globalQuality,
        VideoCodecPreference codec,
        string audioGroup)
    {
        string codecFilter = codec switch
        {
            VideoCodecPreference.H264 => "[vcodec^=avc1]",
            VideoCodecPreference.Vp9 => "[vcodec^=vp9]",
            VideoCodecPreference.Av1 => "[vcodec^=av01]",
            _ => string.Empty
        };

        if (globalQuality.Contains("En İyi", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrEmpty(codecFilter)
                ? $"bestvideo+{audioGroup}/bestvideo+bestaudio/best"
                : $"bestvideo{codecFilter}+{audioGroup}/bestvideo+{audioGroup}/best";
        }

        string res = Regex.Match(globalQuality, @"\d{3,4}").Value;
        if (string.IsNullOrEmpty(res))
        {
            return string.IsNullOrEmpty(codecFilter)
                ? $"bestvideo+{audioGroup}/best"
                : $"bestvideo{codecFilter}+{audioGroup}/bestvideo+{audioGroup}/best";
        }

        return string.IsNullOrEmpty(codecFilter)
            ? $"bestvideo[height<={res}]+{audioGroup}/best[height<={res}]/best"
            : $"bestvideo{codecFilter}[height<={res}]+{audioGroup}/bestvideo[height<={res}]+{audioGroup}/best[height<={res}]/best";
    }

    private static string BuildFileSuffix(DownloadRequest req, bool isCustomFormat)
    {
        string clipTag = !string.IsNullOrWhiteSpace(req.ClipRangeLabel)
            ? $"_Kesit_{req.ClipRangeLabel}"
            : (!string.IsNullOrWhiteSpace(req.ClipSection) ? "_Kesit" : string.Empty);

        if (isCustomFormat)
        {
            var match = Regex.Match(req.CustomFormatName ?? string.Empty, @"\d{3,4}p");
            string res = match.Success ? match.Value : "Ozel";
            return $"{res}_{req.CustomFormatId}{clipTag}";
        }

        if (req.IsAudioOnly)
        {
            string fmt = req.AudioFormat.ToString().ToUpperInvariant();
            if (req.AudioFormat is AudioFormatType.Flac or AudioFormatType.Wav)
                return $"{fmt}_Kayipsiz{clipTag}";

            string kbpsNum = Regex.Match(req.GlobalQuality, @"\d+").Value;
            return string.IsNullOrEmpty(kbpsNum) ? $"{fmt}{clipTag}" : $"{fmt}_{kbpsNum}K{clipTag}";
        }

        if (req.GlobalQuality.Contains("En İyi", StringComparison.OrdinalIgnoreCase))
            return $"Maksimum{clipTag}";

        string resNum = Regex.Match(req.GlobalQuality, @"\d{3,4}").Value;
        return string.IsNullOrEmpty(resNum) ? $"Video{clipTag}" : $"{resNum}p{clipTag}";
    }

    private static void HandleOutputLine(
        string line,
        DownloadRequest req,
        string currentIcon,
        IProgress<DownloadProgressInfo> progress)
    {
        var destMatch = DestRegex.Match(line);
        if (destMatch.Success)
        {
            progress.Report(new DownloadProgressInfo
            {
                CurrentFileLabel = $"⬇ {Path.GetFileName(destMatch.Groups[1].Value)}"
            });
            return;
        }

        var alreadyMatch = AlreadyRegex.Match(line);
        if (alreadyMatch.Success)
        {
            progress.Report(new DownloadProgressInfo
            {
                Progress = 1.0,
                CurrentFileLabel = $"✅ Mevcut: {Path.GetFileName(alreadyMatch.Groups[1].Value)}"
            });
            return;
        }

        var progMatch = ProgressRegex.Match(line);
        if (progMatch.Success &&
            double.TryParse(progMatch.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out double pct))
        {
            string speed = progMatch.Groups[2].Success ? progMatch.Groups[2].Value : string.Empty;
            string eta = progMatch.Groups[3].Success ? progMatch.Groups[3].Value : string.Empty;

            var sb = new StringBuilder();
            if (req.TotalCount > 1) sb.Append($"[{currentIcon} {req.ItemIndex}/{req.TotalCount}] ");
            sb.Append($"% {pct:F1}");
            if (!string.IsNullOrEmpty(speed)) sb.Append($" | {speed}");
            if (!string.IsNullOrEmpty(eta)) sb.Append($" | Kalan: {eta}");

            progress.Report(new DownloadProgressInfo
            {
                Progress = Math.Clamp(pct / 100.0, 0.0, 1.0),
                ProgressText = sb.ToString()
            });
            return;
        }

        if (line.Contains("[ExtractAudio]", StringComparison.Ordinal) ||
            line.Contains("[Merger]", StringComparison.Ordinal) ||
            line.Contains("[EmbedSubtitle]", StringComparison.Ordinal) ||
            line.Contains("[SplitChapters]", StringComparison.Ordinal))
        {
            string prefix = req.TotalCount > 1 ? $"[{currentIcon} {req.ItemIndex}/{req.TotalCount}] " : string.Empty;
            progress.Report(new DownloadProgressInfo
            {
                Progress = 1.0,
                ProgressText = $"{prefix}İşleniyor (Dönüştürme / Birleştirme)..."
            });
        }
    }

    private async Task<(int ExitCode, string StdOut, string StdErr)> RunCaptureAsync(
        IEnumerable<string> arguments,
        CancellationToken ct)
    {
        var psi = CreateStartInfo(arguments);
        using var process = new Process { StartInfo = psi };

        using var reg = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch { }
        });

        process.Start();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        await process.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    private ProcessStartInfo CreateStartInfo(IEnumerable<string> arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = YtDlpPath,
            WorkingDirectory = ToolsDir,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        psi.EnvironmentVariables["PYTHONUTF8"] = "1";
        psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        return psi;
    }

    private static void AddCookiesArg(List<string> args, string? cookiesPath)
    {
        if (!string.IsNullOrWhiteSpace(cookiesPath) && File.Exists(cookiesPath))
        {
            args.Add("--cookies");
            args.Add(cookiesPath);
        }
    }

    private static bool IsDomainMatch(string host, string domain) =>
        host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

    private static bool TryParseTime(string input, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        if (Regex.IsMatch(input, @"^\d+$") && double.TryParse(input, out double secs))
        {
            result = TimeSpan.FromSeconds(secs);
            return true;
        }

        string[] parts = input.Split(':');
        if (parts.Length == 2 &&
            int.TryParse(parts[0], out int mm) &&
            int.TryParse(parts[1], out int ss) &&
            mm >= 0 && ss >= 0 && ss < 60)
        {
            result = new TimeSpan(0, mm, ss);
            return true;
        }

        if (parts.Length == 3 &&
            int.TryParse(parts[0], out int hh) &&
            int.TryParse(parts[1], out int m) &&
            int.TryParse(parts[2], out int s) &&
            hh >= 0 && m >= 0 && m < 60 && s >= 0 && s < 60)
        {
            result = new TimeSpan(hh, m, s);
            return true;
        }

        return false;
    }

    private static string FormatTimeSpan(TimeSpan ts) =>
        $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}";

    private static int GetLanguagePriority(string langCode, string? videoLang)
    {
        if (langCode.Equals("tr", StringComparison.OrdinalIgnoreCase)) return 0;
        if (!string.IsNullOrWhiteSpace(videoLang) &&
            (langCode.Equals(videoLang, StringComparison.OrdinalIgnoreCase) ||
             langCode.Equals($"{videoLang}-orig", StringComparison.OrdinalIgnoreCase))) return 1;
        if (langCode.Equals("en", StringComparison.OrdinalIgnoreCase) ||
            langCode.Equals("en-orig", StringComparison.OrdinalIgnoreCase)) return 2;
        return 10;
    }

    private static string SanitizePathSegment(string? name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;

        var invalidChars = Path.GetInvalidFileNameChars();
        string cleaned = string.Join("_", name.Split(invalidChars, StringSplitOptions.RemoveEmptyEntries))
            .Trim()
            .TrimEnd('.');

        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    private static string ExtractFriendlyError(string stderr, string fallback)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return fallback;

        var lines = stderr
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .ToList();

        var errorLine = lines.LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(errorLine)) return errorLine;

        return lines.LastOrDefault() ?? fallback;
    }

    private static void TryDeleteFile(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch { }
    }
}