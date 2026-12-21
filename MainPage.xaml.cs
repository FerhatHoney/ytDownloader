using System.Collections.ObjectModel;
using Microsoft.Maui.Storage;
using ytDownloader.Models;
using ytDownloader.Services;

namespace ytDownloader;

public partial class MainPage : ContentPage
{
    private readonly YtDlpService _ytDlp;
    private readonly WindowHelper _windowHelper;
    private readonly HistoryService _historyService;

    private readonly ObservableCollection<PlaylistItem> _playlistItems = new();
    private readonly ObservableCollection<DownloadQueueItem> _queueItems = new();
    private readonly ObservableCollection<DownloadHistoryItem> _historyItems = new();

    private string _downloadDir;
    private string _cookiesPath = string.Empty;
    private string _lastPastedLink = string.Empty;
    private string _currentVideoUrl = string.Empty;
    private string _currentThumbnailUrl = string.Empty;
    private string _singleVideoTitle = "Bilinmeyen Başlık";
    private string _currentPlaylistTitle = "Oynatma_Listesi";

    private string _singleCustomFormatId = string.Empty;
    private string _singleCustomFormatName = string.Empty;
    private string _singleSelectedSubtitle = string.Empty;

    private bool _isInitializing = true;
    private bool _isSystemReady;
    private bool _isDownloading;
    private bool _isFetching;

    private CancellationTokenSource? _downloadCts;

    public MainPage(YtDlpService ytDlp, WindowHelper windowHelper, HistoryService historyService)
    {
        InitializeComponent();

        _ytDlp = ytDlp;
        _windowHelper = windowHelper;
        _historyService = historyService;

        PlaylistCollectionView.ItemsSource = _playlistItems;
        QueueCollectionView.ItemsSource = _queueItems;
        HistoryCollectionView.ItemsSource = _historyItems;

        string defaultDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "ytDownloader_Indirilenler");

        _downloadDir = Preferences.Default.Get("DownloadDir", defaultDir);
        if (!Directory.Exists(_downloadDir)) Directory.CreateDirectory(_downloadDir);
        FolderEntry.Text = _downloadDir;

        _cookiesPath = Preferences.Default.Get("CookiesPath", string.Empty);
        RefreshCookiesDisplay();

        AutoPasteSwitch.IsToggled = Preferences.Default.Get("AutoPaste", true);
        BringToFrontSwitch.IsToggled = Preferences.Default.Get("BringToFront", true);
        AutoOpenFolderSwitch.IsToggled = Preferences.Default.Get("AutoOpenFolder", false);
        PreferOriginalAudioSwitch.IsToggled = Preferences.Default.Get("PreferOriginalAudio", true);
        EmbedChaptersSwitch.IsToggled = Preferences.Default.Get("EmbedChapters", true);
        SplitChaptersSwitch.IsToggled = Preferences.Default.Get("SplitChapters", false);
        SponsorBlockSwitch.IsToggled = Preferences.Default.Get("UseSponsorBlock", false);
        MultiPlatformSwitch.IsToggled = Preferences.Default.Get("MultiPlatform", false);
        UseArchiveSwitch.IsToggled = Preferences.Default.Get("UseArchive", false);

        AutoPasteSwitch.Toggled += (_, e) => Preferences.Default.Set("AutoPaste", e.Value);
        BringToFrontSwitch.Toggled += (_, e) => Preferences.Default.Set("BringToFront", e.Value);
        AutoOpenFolderSwitch.Toggled += (_, e) => Preferences.Default.Set("AutoOpenFolder", e.Value);
        PreferOriginalAudioSwitch.Toggled += (_, e) => Preferences.Default.Set("PreferOriginalAudio", e.Value);
        EmbedChaptersSwitch.Toggled += (_, e) => Preferences.Default.Set("EmbedChapters", e.Value);
        SplitChaptersSwitch.Toggled += (_, e) => Preferences.Default.Set("SplitChapters", e.Value);
        SponsorBlockSwitch.Toggled += (_, e) => Preferences.Default.Set("UseSponsorBlock", e.Value);
        UseArchiveSwitch.Toggled += (_, e) => Preferences.Default.Set("UseArchive", e.Value);
        MultiPlatformSwitch.Toggled += (_, e) =>
        {
            Preferences.Default.Set("MultiPlatform", e.Value);
            UpdateUrlPlaceholder();
        };

        ThemePicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("AppTheme", 1), 0, 3);
        ColorPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("AppColor", 0), 0, 7);
        DefaultAudioPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultAudio", 0), 0, 2);
        DefaultVideoPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultVideo", 0), 0, 5);
        CodecPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultCodec", 0), 0, 3);
        RateLimitPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("RateLimitIndex", 0), 0, 5);
        ParallelCountPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("ParallelIndex", 0), 0, 2);
        AudioFormatPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("AudioFormatIndex", 0), 0, 4);

        ApplyThemeAndColor();
        UpdateUrlPlaceholder();
        UpdateArchiveLabel();

        _isInitializing = false;
        LoadQualityOptions(true);

        _ = InitializeSystemAndDataAsync();
    }

    public void CancelActiveOperations()
    {
        try
        {
            Clipboard.Default.ClipboardContentChanged -= OnClipboardContentChanged;
            _downloadCts?.Cancel();
        }
        catch { }
    }

    private async Task InitializeSystemAndDataAsync()
    {
        DownloadBtn.IsEnabled = false;
        FetchInfoBtn.IsEnabled = false;
        PasteBtn.IsEnabled = false;

        await ReloadHistoryAsync();

        try
        {
            var statusReporter = new Progress<string>(msg => StatusLabel.Text = msg);
            var (ready, message) = await _ytDlp.EnsureReadyAsync(statusReporter);

            StatusLabel.Text = message;
            _isSystemReady = ready;
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"Başlatma hatası: {ex.Message}";
            _isSystemReady = _ytDlp.IsYtDlpAvailable;
        }
        finally
        {
            DownloadBtn.IsEnabled = _isSystemReady;
            FetchInfoBtn.IsEnabled = _isSystemReady;
            PasteBtn.IsEnabled = _isSystemReady;
        }

        if (_isSystemReady)
        {
            Clipboard.Default.ClipboardContentChanged += OnClipboardContentChanged;
            await CheckClipboardAsync();
        }
    }

    private void RefreshCookiesDisplay()
    {
        if (string.IsNullOrWhiteSpace(_cookiesPath))
        {
            CookiesPathEntry.Text = string.Empty;
            return;
        }

        CookiesPathEntry.Text = File.Exists(_cookiesPath)
            ? Path.GetFileName(_cookiesPath)
            : $"⚠️ Bulunamadı ({Path.GetFileName(_cookiesPath)})";
    }

    private string? GetValidCookiesPath() =>
        !string.IsNullOrWhiteSpace(_cookiesPath) && File.Exists(_cookiesPath)
            ? _cookiesPath
            : null;

    private void UpdateUrlPlaceholder()
    {
        UrlEntry.Placeholder = MultiPlatformSwitch.IsToggled
            ? "🔗 Video/Ses linkini yapıştırın (YouTube, X, Instagram, TikTok, 1000+ site)..."
            : "🔗 YouTube linkini buraya yapıştırın...";
    }

    private void UpdateArchiveLabel()
    {
        int count = _historyService.GetArchiveCount();
        ArchiveSwitchLabel.Text = count > 0
            ? $"Akıllı Arşiv ({count} kayıt)"
            : "Akıllı Arşiv (Tekrarı Önle)";
    }

    private void UpdateDownloadButtonText()
    {
        int pendingQueue = _queueItems.Count(q => !q.IsCompleted);
        DownloadBtn.Text = pendingQueue > 0
            ? $"🚀 KUYRUĞU İNDİR ({pendingQueue} Öğe)"
            : "🚀 İNDİRMEYİ BAŞLAT";
    }

    // --- TEMA & AYARLAR ---

    private void OnThemeOrColorChanged(object? sender, EventArgs e)
    {
        if (_isInitializing) return;
        Preferences.Default.Set("AppTheme", ThemePicker.SelectedIndex);
        Preferences.Default.Set("AppColor", ColorPicker.SelectedIndex);
        ApplyThemeAndColor();
    }

    private void OnCodecChanged(object? sender, EventArgs e)
    {
        if (_isInitializing) return;
        Preferences.Default.Set("DefaultCodec", CodecPicker.SelectedIndex);
    }

    private void OnMotorSettingChanged(object? sender, EventArgs e)
    {
        if (_isInitializing) return;
        Preferences.Default.Set("RateLimitIndex", RateLimitPicker.SelectedIndex);
        Preferences.Default.Set("ParallelIndex", ParallelCountPicker.SelectedIndex);
    }

    private void OnAudioFormatChanged(object? sender, EventArgs e)
    {
        if (_isInitializing) return;
        Preferences.Default.Set("AudioFormatIndex", AudioFormatPicker.SelectedIndex);
        if (RadioAudio.IsChecked)
            LoadQualityOptions(true);
    }

    private void ApplyThemeAndColor()
    {
        switch (ThemePicker.SelectedIndex)
        {
            case 0:
                Resources["BgColor"] = Color.FromArgb("#F3F4F6");
                Resources["PanelBgColor"] = Color.FromArgb("#FFFFFF");
                Resources["CardBgColor"] = Color.FromArgb("#F9FAFB");
                Resources["TextColor"] = Color.FromArgb("#111827");
                Resources["SubTextColor"] = Color.FromArgb("#6B7280");
                Resources["EntryBgColor"] = Color.FromArgb("#E5E7EB");
                Resources["BorderColor"] = Color.FromArgb("#D1D5DB");
                break;
            case 2:
                Resources["BgColor"] = Color.FromArgb("#000000");
                Resources["PanelBgColor"] = Color.FromArgb("#0A0A0A");
                Resources["CardBgColor"] = Color.FromArgb("#111111");
                Resources["TextColor"] = Color.FromArgb("#FFFFFF");
                Resources["SubTextColor"] = Color.FromArgb("#9CA3AF");
                Resources["EntryBgColor"] = Color.FromArgb("#1A1A1A");
                Resources["BorderColor"] = Color.FromArgb("#262626");
                break;
            case 3:
                Resources["BgColor"] = Color.FromArgb("#0D0D0D");
                Resources["PanelBgColor"] = Color.FromArgb("#121212");
                Resources["CardBgColor"] = Color.FromArgb("#1A1A1A");
                Resources["TextColor"] = Color.FromArgb("#00FF41");
                Resources["SubTextColor"] = Color.FromArgb("#008F11");
                Resources["EntryBgColor"] = Color.FromArgb("#1A1A1A");
                Resources["BorderColor"] = Color.FromArgb("#008F11");
                break;
            default:
                Resources["BgColor"] = Color.FromArgb("#18181B");
                Resources["PanelBgColor"] = Color.FromArgb("#27272A");
                Resources["CardBgColor"] = Color.FromArgb("#3F3F46");
                Resources["TextColor"] = Color.FromArgb("#F9FAFB");
                Resources["SubTextColor"] = Color.FromArgb("#A1A1AA");
                Resources["EntryBgColor"] = Color.FromArgb("#3F3F46");
                Resources["BorderColor"] = Color.FromArgb("#52525B");
                break;
        }

        string accentHex = ColorPicker.SelectedIndex switch
        {
            1 => "#06B6D4",
            2 => "#10B981",
            3 => "#8B5CF6",
            4 => "#F97316",
            5 => "#EC4899",
            6 => "#3B82F6",
            7 => "#EAB308",
            _ => "#EF4444"
        };

        if (ThemePicker.SelectedIndex == 3 && ColorPicker.SelectedIndex == 0)
            accentHex = "#00FF41";

        Resources["AccentColor"] = Color.FromArgb(accentHex);
    }

    private void OnSettingsClicked(object? sender, EventArgs e)
    {
        SettingsPanel.IsVisible = !SettingsPanel.IsVisible;
        if (SettingsPanel.IsVisible)
        {
            HistoryPanel.IsVisible = false;
            UpdateArchiveLabel();
            RefreshCookiesDisplay();
        }
    }

    private async void OnHistoryClicked(object? sender, EventArgs e)
    {
        HistoryPanel.IsVisible = !HistoryPanel.IsVisible;
        if (HistoryPanel.IsVisible)
        {
            SettingsPanel.IsVisible = false;
            await ReloadHistoryAsync();
        }
    }

    private async void OnCookiesInfoClicked(object? sender, EventArgs e)
    {
        await DisplayAlert(
            "Çerez Dosyası (cookies.txt) Nedir?",
            "Yaş kısıtlamalı (+18), üyelere özel veya YouTube'un 'Bot olmadığınızı doğrulayın' uyarısı verdiği videolarda tarayıcı oturumunuzu kullanır.\n\n" +
            "Nasıl hazırlanır?\n" +
            "1. Tarayıcınıza 'Get cookies.txt LOCALLY' eklentisini kurun.\n" +
            "2. Gizli sekmede YouTube'a giriş yapın, cookies.txt olarak dışa aktarın ve gizli sekmeyi kapatın.\n" +
            "3. Buradan dosyayı seçin (yalnızca yerel yt-dlp'ye iletilir, dışarıya gönderilmez).",
            "Anladım");
    }

    private async void OnSelectCookiesClicked(object? sender, EventArgs e)
    {
        try
        {
            string? initialDir = !string.IsNullOrWhiteSpace(_cookiesPath)
                ? Path.GetDirectoryName(_cookiesPath)
                : null;

            string? path = await _windowHelper.PickTextFileAsync(Window, initialDir);
            if (string.IsNullOrWhiteSpace(path)) return;

            if (!_ytDlp.ValidateCookiesFile(path, out string? errorMsg))
            {
                await DisplayAlert("Geçersiz Çerez Dosyası", errorMsg, "Tamam");
                return;
            }

            _cookiesPath = path;
            RefreshCookiesDisplay();
            Preferences.Default.Set("CookiesPath", path);
            StatusLabel.Text = $"Çerez dosyası aktif: {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            await DisplayAlert("Dosya Seçme Hatası", $"Dosya penceresi açılamadı: {ex.Message}", "Tamam");
        }
    }

    private void OnClearCookiesClicked(object? sender, EventArgs e)
    {
        _cookiesPath = string.Empty;
        RefreshCookiesDisplay();
        Preferences.Default.Remove("CookiesPath");
        StatusLabel.Text = "Çerez dosyası kaldırıldı.";
    }

    private async void OnClearArchiveClicked(object? sender, EventArgs e)
    {
        bool confirm = await DisplayAlert(
            "Arşivi Sıfırla",
            "Akıllı arşiv kayıtları silinecek ve daha önce indirilmiş videolar yeniden indirilebilecek. Devam edilsin mi?",
            "Sıfırla",
            "Vazgeç");

        if (!confirm) return;

        _historyService.ClearArchive();
        UpdateArchiveLabel();
        StatusLabel.Text = "Akıllı arşiv sıfırlandı.";
    }

    private void OnTogglePlaylistClicked(object? sender, EventArgs e)
    {
        PlaylistContentContainer.IsVisible = !PlaylistContentContainer.IsVisible;
        TogglePlaylistBtn.Text = PlaylistContentContainer.IsVisible ? "➖" : "➕";
    }

    private void OnToggleQueueClicked(object? sender, EventArgs e)
    {
        QueueContentContainer.IsVisible = !QueueContentContainer.IsVisible;
        ToggleQueueBtn.Text = QueueContentContainer.IsVisible ? "➖" : "➕";
    }

    private void OnToggleClipPanelClicked(object? sender, EventArgs e)
    {
        ClipPanel.IsVisible = !ClipPanel.IsVisible;
    }

    private void OnClipTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_isInitializing) UpdateSingleVideoStatus();
    }

    private void OnClearClipClicked(object? sender, EventArgs e)
    {
        ClipStartEntry.Text = string.Empty;
        ClipEndEntry.Text = string.Empty;
        ExactClipCutCheckBox.IsChecked = false;
        UpdateSingleVideoStatus();
    }

    private void OnDefaultQualityChanged(object? sender, EventArgs e)
    {
        if (_isInitializing) return;
        Preferences.Default.Set("DefaultAudio", DefaultAudioPicker.SelectedIndex);
        Preferences.Default.Set("DefaultVideo", DefaultVideoPicker.SelectedIndex);
        LoadQualityOptions(RadioAudio.IsChecked);
    }

    private void OnFormatChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (!e.Value || _isInitializing) return;

        bool isAudio = RadioAudio.IsChecked;
        LoadQualityOptions(isAudio);

        foreach (var item in _playlistItems)
        {
            if (string.IsNullOrEmpty(item.CustomFormatId))
                item.IsAudioMode = isAudio;
        }
    }

    private void LoadQualityOptions(bool isAudio)
    {
        AudioFormatPicker.IsVisible = isAudio;
        QualityPicker.Items.Clear();

        if (isAudio)
        {
            var audioFmt = (AudioFormatType)Math.Clamp(AudioFormatPicker.SelectedIndex, 0, 4);
            if (audioFmt is AudioFormatType.Flac or AudioFormatType.Wav)
            {
                QualityPicker.Items.Add("Kayıpsız (Lossless)");
                QualityPicker.SelectedIndex = 0;
                QualityPicker.IsEnabled = false;
            }
            else
            {
                QualityPicker.IsEnabled = true;
                QualityPicker.Items.Add("320 Kbps");
                QualityPicker.Items.Add("192 Kbps");
                QualityPicker.Items.Add("128 Kbps");
                QualityPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultAudio", 0), 0, 2);
            }
        }
        else
        {
            QualityPicker.IsEnabled = true;
            QualityPicker.Items.Add("En İyi (Max)");
            QualityPicker.Items.Add("2160p (4K)");
            QualityPicker.Items.Add("1440p (2K)");
            QualityPicker.Items.Add("1080p (FHD)");
            QualityPicker.Items.Add("720p (HD)");
            QualityPicker.Items.Add("480p (SD)");
            QualityPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultVideo", 0), 0, 5);
        }
    }

    // --- PANO VE KLASÖR ---

    private async void OnPasteClicked(object? sender, EventArgs e)
    {
        if (_isDownloading || _isFetching || !Clipboard.Default.HasText) return;

        string? text = await Clipboard.Default.GetTextAsync();
        if (string.IsNullOrWhiteSpace(text)) return;

        UrlEntry.Text = text.Trim();
        await FetchVideoInfoAsync(text.Trim());
    }

    private async void OnThumbnailTapped(object? sender, TappedEventArgs e)
    {
        if (_ytDlp.TryValidateUrl(_currentVideoUrl, MultiPlatformSwitch.IsToggled, isAutoPaste: false, out string validUrl))
            await Launcher.Default.OpenAsync(validUrl);
    }

    private void OnSelectAllChanged(object? sender, CheckedChangedEventArgs e)
    {
        foreach (var item in _playlistItems)
            item.IsSelected = e.Value;
    }

    private void OnToggleItemModeClicked(object? sender, EventArgs e)
    {
        if (_isDownloading) return;
        if (sender is Button { BindingContext: PlaylistItem item })
            item.IsAudioMode = !item.IsAudioMode;
    }

    private async void OnClipboardContentChanged(object? sender, EventArgs e)
    {
        if (_isDownloading || _isFetching) return;
        await Task.Delay(120);
        await CheckClipboardAsync();
    }

    private async Task CheckClipboardAsync()
    {
        if (!Preferences.Default.Get("AutoPaste", true)) return;
        if (!Clipboard.Default.HasText) return;

        string? text = await Clipboard.Default.GetTextAsync();
        if (!_ytDlp.TryValidateUrl(text, MultiPlatformSwitch.IsToggled, isAutoPaste: true, out string normalizedUrl))
            return;

        if (normalizedUrl == _lastPastedLink) return;
        _lastPastedLink = normalizedUrl;

        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            if (_isDownloading || _isFetching) return;

            if (Preferences.Default.Get("BringToFront", true))
                _windowHelper.BringToFront(Window);

            UrlEntry.Text = normalizedUrl;
            await FetchVideoInfoAsync(normalizedUrl);
        });
    }

    private async void OnSelectFolderClicked(object? sender, EventArgs e)
    {
        try
        {
            string? selectedPath = await _windowHelper.PickFolderAsync(Window, _downloadDir);
            if (string.IsNullOrWhiteSpace(selectedPath)) return;

            if (!Directory.Exists(selectedPath))
                Directory.CreateDirectory(selectedPath);

            _downloadDir = selectedPath;
            FolderEntry.Text = _downloadDir;
            Preferences.Default.Set("DownloadDir", _downloadDir);
        }
        catch (Exception ex)
        {
            // Sistem iletişim kutusunu engellerse elle yol girme yedeği sun
            string? manualPath = await DisplayPromptAsync(
                "Klasör Seçilemedi",
                $"Klasör penceresi açılamadı ({ex.Message}).\nKlasör yolunu doğrudan yapıştırabilirsiniz:",
                accept: "Kaydet",
                cancel: "İptal",
                initialValue: _downloadDir);

            if (!string.IsNullOrWhiteSpace(manualPath))
            {
                try
                {
                    string trimmed = manualPath.Trim().Trim('"');
                    if (!Directory.Exists(trimmed)) Directory.CreateDirectory(trimmed);

                    _downloadDir = trimmed;
                    FolderEntry.Text = _downloadDir;
                    Preferences.Default.Set("DownloadDir", _downloadDir);
                }
                catch (Exception dirEx)
                {
                    await DisplayAlert("Geçersiz Yol", dirEx.Message, "Tamam");
                }
            }
        }
    }

    private void OnOpenFolderClicked(object? sender, EventArgs e) =>
        _windowHelper.OpenFolder(_downloadDir);

    // --- TARAMA ---

    private async void OnFetchInfoClicked(object? sender, EventArgs e)
    {
        if (_isDownloading || _isFetching) return;

        string link = UrlEntry.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(link)) return;

        _lastPastedLink = link;
        await FetchVideoInfoAsync(link);
    }

    private async Task FetchVideoInfoAsync(string rawLink)
    {
        bool multiPlatform = MultiPlatformSwitch.IsToggled;
        if (!_ytDlp.TryValidateUrl(rawLink, multiPlatform, isAutoPaste: false, out string normalizedUrl))
        {
            string msg = multiPlatform
                ? "Lütfen geçerli bir http/https medya bağlantısı girin."
                : "Lütfen geçerli bir YouTube bağlantısı girin (diğer siteler için Ayarlar > Çoklu Platform Modu'nu açabilirsiniz).";
            await DisplayAlert("Geçersiz Bağlantı", msg, "Tamam");
            return;
        }

        bool fetchAsPlaylist = false;
        var kind = _ytDlp.AnalyzeUrlKind(normalizedUrl);

        if (kind == YouTubeUrlKind.PurePlaylist)
        {
            fetchAsPlaylist = true;
        }
        else if (kind == YouTubeUrlKind.VideoInPlaylist)
        {
            fetchAsPlaylist = await DisplayAlert(
                "Oynatma Listesi Algılandı",
                "Bu bağlantı bir oynatma listesine ait. Tüm listeyi mi yoksa sadece bu videoyu mu getirelim?",
                "Tüm Liste",
                "Sadece Bu Video");
        }

        _isFetching = true;
        FetchInfoBtn.IsEnabled = false;
        PasteBtn.IsEnabled = false;
        FetchInfoBtn.Text = "...";

        _singleCustomFormatId = string.Empty;
        _singleCustomFormatName = string.Empty;
        _singleSelectedSubtitle = string.Empty;
        ClipStartEntry.Text = string.Empty;
        ClipEndEntry.Text = string.Empty;
        ExactClipCutCheckBox.IsChecked = false;
        ClipPanel.IsVisible = false;

        PlaylistSelectionBorder.IsVisible = false;
        SingleVideoExtrasPanel.IsVisible = false;
        SingleStatusLabel.Text = string.Empty;
        SingleStatusLabel.IsVisible = false;
        FormatQualityPanel.IsEnabled = true;
        FormatQualityPanel.Opacity = 1.0;
        TotalProgressText.IsVisible = false;
        StatusLabel.Text = fetchAsPlaylist ? "Oynatma listesi taranıyor..." : "Medya bilgileri alınıyor...";

        string? cookies = GetValidCookiesPath();

        try
        {
            if (fetchAsPlaylist)
            {
                var playlist = await _ytDlp.FetchPlaylistInfoAsync(normalizedUrl, RadioAudio.IsChecked, cookies);

                _currentVideoUrl = normalizedUrl;
                _currentPlaylistTitle = playlist.Title;
                _playlistItems.Clear();
                foreach (var item in playlist.Items)
                    _playlistItems.Add(item);

                SelectAllCheckBox.IsChecked = true;
                PlaylistSelectionBorder.IsVisible = true;
                PlaylistContentContainer.IsVisible = true;
                TogglePlaylistBtn.Text = "➖";
                PlaylistCountLabel.Text = $"({_playlistItems.Count} Kayıt)";

                if (_playlistItems.Count > 0)
                {
                    VideoTitleLabel.Text = _currentPlaylistTitle;
                    _currentThumbnailUrl = _playlistItems[0].Thumbnail;
                    if (!string.IsNullOrEmpty(_currentThumbnailUrl))
                        ThumbnailImage.Source = ImageSource.FromUri(new Uri(_currentThumbnailUrl));
                    VideoDurationLabel.Text = "⏱ Liste";
                }

                StatusLabel.Text = $"{_playlistItems.Count} video listelendi.";
            }
            else
            {
                var meta = await _ytDlp.FetchSingleVideoInfoAsync(normalizedUrl, cookies);

                _currentVideoUrl = normalizedUrl;
                _singleVideoTitle = meta.Title;
                _currentThumbnailUrl = meta.ThumbnailUrl;
                VideoTitleLabel.Text = meta.Title;
                VideoDurationLabel.Text = $"⏱ {meta.DurationText}";
                if (!string.IsNullOrEmpty(meta.ThumbnailUrl))
                    ThumbnailImage.Source = ImageSource.FromUri(new Uri(meta.ThumbnailUrl));

                SingleVideoExtrasPanel.IsVisible = true;
                StatusLabel.Text = "Medya hazır.";
            }
        }
        catch (OperationCanceledException)
        {
            StatusLabel.Text = "Tarama zaman aşımına uğradı.";
            await DisplayAlert("Zaman Aşımı", "Bağlantı yanıt vermedi. İnternetinizi veya linki kontrol edin.", "Tamam");
        }
        catch (Exception ex)
        {
            StatusLabel.Text = "Bilgi alınamadı.";
            await DisplayAlert("Tarama Hatası", ex.Message, "Tamam");
        }
        finally
        {
            _isFetching = false;
            FetchInfoBtn.Text = "BUL";
            FetchInfoBtn.IsEnabled = _isSystemReady && !_isDownloading;
            PasteBtn.IsEnabled = _isSystemReady && !_isDownloading;
        }
    }

    // --- ALTYAZI, ÖZEL FORMAT VE SADECE KAPAK ---

    private async void OnFetchSubtitleClicked(object? sender, EventArgs e)
    {
        if (_isDownloading || _isFetching) return;

        string url = _currentVideoUrl;
        PlaylistItem? pItem = null;
        Button? clickedBtn = sender as Button;

        if (clickedBtn?.BindingContext is PlaylistItem item)
        {
            url = item.Url;
            pItem = item;
        }

        if (!_ytDlp.TryValidateUrl(url, MultiPlatformSwitch.IsToggled, isAutoPaste: false, out string validUrl)) return;

        if (clickedBtn is not null)
        {
            clickedBtn.IsEnabled = false;
            clickedBtn.Text = "⏳";
        }

        string? cookies = GetValidCookiesPath();

        try
        {
            var subLangs = await _ytDlp.FetchSubtitlesAsync(validUrl, cookies);
            if (subLangs.Count == 0)
            {
                await DisplayAlert("Bilgi", "Bu videoda uygun altyazı bulunamadı.", "Tamam");
                return;
            }

            subLangs.Insert(0, "Sıfırla (Altyazısız)");
            string action = await DisplayActionSheet("Altyazı Dili Seçin", "Kapat", null, subLangs.ToArray());

            if (string.IsNullOrEmpty(action) || action == "Kapat") return;

            string selCode = action == "Sıfırla (Altyazısız)" ? string.Empty : action;

            if (pItem is not null)
            {
                pItem.SelectedSubtitle = selCode;
                if (!string.IsNullOrEmpty(selCode)) pItem.IsAudioMode = false;
                pItem.RefreshStatus();
            }
            else if (!string.IsNullOrEmpty(selCode))
            {
                string mode = await DisplayActionSheet(
                    $"Altyazı ({selCode}) nasıl kullanılsın?",
                    "Vazgeç",
                    null,
                    "🎬 Videoya Göm (MKV)",
                    "📝 Sadece .SRT Olarak Şimdi İndir");

                if (mode == "📝 Sadece .SRT Olarak Şimdi İndir")
                {
                    StatusLabel.Text = "Altyazı (.srt) indiriliyor...";
                    var subRes = await _ytDlp.DownloadSubtitleOnlyAsync(validUrl, selCode, _downloadDir, cookies);
                    if (subRes.Success)
                    {
                        StatusLabel.Text = "Altyazı indirildi.";
                        bool open = await DisplayAlert("Altyazı İndirildi", "Altyazı dosyası Altyazilar klasörüne kaydedildi.", "Klasörü Aç", "Tamam");
                        if (open && !string.IsNullOrEmpty(subRes.OutputFilePath))
                            _windowHelper.OpenFolder(subRes.OutputFilePath);
                    }
                    else
                    {
                        StatusLabel.Text = "Altyazı indirilemedi.";
                        await DisplayAlert("Hata", subRes.ErrorMessage ?? "Altyazı indirilemedi.", "Tamam");
                    }
                }
                else if (mode == "🎬 Videoya Göm (MKV)")
                {
                    _singleSelectedSubtitle = selCode;
                    RadioVideo.IsChecked = true;
                    UpdateSingleVideoStatus();
                }
            }
            else
            {
                _singleSelectedSubtitle = string.Empty;
                UpdateSingleVideoStatus();
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Altyazı Hatası", ex.Message, "Tamam");
        }
        finally
        {
            if (clickedBtn is not null)
            {
                clickedBtn.Text = pItem is not null ? "💬" : "💬 Altyazı";
                clickedBtn.IsEnabled = true;
            }
        }
    }

    private async void OnFetchItemFormatClicked(object? sender, EventArgs e)
    {
        if (_isDownloading || _isFetching) return;

        string url = _currentVideoUrl;
        PlaylistItem? pItem = null;
        Button? clickedBtn = sender as Button;

        if (clickedBtn?.BindingContext is PlaylistItem item)
        {
            url = item.Url;
            pItem = item;
        }

        if (!_ytDlp.TryValidateUrl(url, MultiPlatformSwitch.IsToggled, isAutoPaste: false, out string validUrl)) return;

        if (clickedBtn is not null)
        {
            clickedBtn.IsEnabled = false;
            clickedBtn.Text = "⏳";
        }

        string? cookies = GetValidCookiesPath();

        try
        {
            var parsedFormats = await _ytDlp.FetchFormatsAsync(validUrl, cookies);
            if (parsedFormats.Count == 0)
            {
                await DisplayAlert("Bilgi", "Bu video için özel format bulunamadı.", "Tamam");
                return;
            }

            var formatNames = parsedFormats.Select(f => f.DisplayName).ToArray();
            string action = await DisplayActionSheet("Özel Video Formatı Seç", "Kapat", "Sıfırla (Genel Ayar)", formatNames);

            if (string.IsNullOrEmpty(action) || action == "Kapat") return;

            string targetFormatId = string.Empty;
            string displayStatus = string.Empty;

            if (action != "Sıfırla (Genel Ayar)")
            {
                var selectedFormat = parsedFormats.FirstOrDefault(f => f.DisplayName == action);
                if (selectedFormat is not null)
                {
                    targetFormatId = selectedFormat.FormatId;
                    displayStatus = $"[{selectedFormat.DisplayName}]";
                }
            }

            if (pItem is not null)
            {
                pItem.CustomFormatId = targetFormatId;
                pItem.CustomFormatName = displayStatus;
                if (!string.IsNullOrEmpty(targetFormatId)) pItem.IsAudioMode = false;
                pItem.RefreshStatus();
            }
            else
            {
                _singleCustomFormatId = targetFormatId;
                _singleCustomFormatName = displayStatus;
                UpdateSingleVideoStatus();

                if (!string.IsNullOrEmpty(targetFormatId))
                {
                    RadioVideo.IsChecked = true;
                    FormatQualityPanel.IsEnabled = false;
                    FormatQualityPanel.Opacity = 0.5;
                }
                else
                {
                    FormatQualityPanel.IsEnabled = true;
                    FormatQualityPanel.Opacity = 1.0;
                }
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Format Hatası", ex.Message, "Tamam");
        }
        finally
        {
            if (clickedBtn is not null)
            {
                clickedBtn.Text = pItem is not null ? "⚙️" : "⚙️ Format";
                clickedBtn.IsEnabled = true;
            }
        }
    }

    private async void OnDownloadThumbnailOnlyClicked(object? sender, EventArgs e)
    {
        if (_isDownloading || _isFetching) return;
        if (!_ytDlp.TryValidateUrl(_currentVideoUrl, MultiPlatformSwitch.IsToggled, isAutoPaste: false, out string validUrl))
            return;

        SingleThumbnailBtn.IsEnabled = false;
        SingleThumbnailBtn.Text = "⏳";
        StatusLabel.Text = "Kapak görseli indiriliyor...";

        try
        {
            var res = await _ytDlp.DownloadThumbnailOnlyAsync(validUrl, _downloadDir, GetValidCookiesPath());

            if (res.Success)
            {
                StatusLabel.Text = "Kapak görseli kaydedildi.";
                bool open = await DisplayAlert("Kapak İndirildi", "Yüksek çözünürlüklü kapak görseli Kapaklar klasörüne kaydedildi.", "Klasörü Aç", "Tamam");
                if (open && !string.IsNullOrEmpty(res.OutputFilePath))
                    _windowHelper.OpenFolder(res.OutputFilePath);
            }
            else
            {
                StatusLabel.Text = "Kapak indirilemedi.";
                await DisplayAlert("Hata", res.ErrorMessage ?? "Kapak indirilemedi.", "Tamam");
            }
        }
        finally
        {
            SingleThumbnailBtn.Text = "🖼️ Kapak";
            SingleThumbnailBtn.IsEnabled = true;
        }
    }

    private void UpdateSingleVideoStatus()
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(_singleSelectedSubtitle))
            parts.Add($"[Altyazı: {_singleSelectedSubtitle}]");
        if (!string.IsNullOrEmpty(_singleCustomFormatName))
            parts.Add(_singleCustomFormatName);

        string s = ClipStartEntry.Text?.Trim() ?? string.Empty;
        string e = ClipEndEntry.Text?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(s) || !string.IsNullOrEmpty(e))
            parts.Add($"[✂️ {(string.IsNullOrEmpty(s) ? "00:00" : s)}-{(string.IsNullOrEmpty(e) ? "son" : e)}]");

        SingleStatusLabel.Text = string.Join(" ", parts);
        SingleStatusLabel.IsVisible = parts.Count > 0;
    }

    // --- KUYRUK YÖNETİMİ ---

    private async void OnAddSingleToQueueClicked(object? sender, EventArgs e)
    {
        if (_isDownloading || string.IsNullOrWhiteSpace(_currentVideoUrl)) return;

        if (!_ytDlp.TryBuildClipSection(
                ClipStartEntry.Text,
                ClipEndEntry.Text,
                out string? clipSection,
                out string? clipLabel,
                out double? clipDuration,
                out string? clipErr))
        {
            await DisplayAlert("Geçersiz Kesit Aralığı", clipErr, "Tamam");
            return;
        }

        bool isAudio = RadioAudio.IsChecked && string.IsNullOrEmpty(_singleCustomFormatId);
        var audioFmt = (AudioFormatType)Math.Clamp(AudioFormatPicker.SelectedIndex, 0, 4);
        var codecPref = (VideoCodecPreference)Math.Clamp(CodecPicker.SelectedIndex, 0, 3);

        _queueItems.Add(new DownloadQueueItem
        {
            Url = _currentVideoUrl,
            Title = _singleVideoTitle,
            Thumbnail = _currentThumbnailUrl,
            IsAudioOnly = isAudio,
            AudioFormat = audioFmt,
            GlobalQuality = QualityPicker.SelectedItem?.ToString() ?? string.Empty,
            CodecPreference = codecPref,
            CustomFormatId = _singleCustomFormatId,
            CustomFormatName = _singleCustomFormatName,
            SubtitleLanguage = _singleSelectedSubtitle,
            ClipSection = clipSection,
            ClipRangeLabel = clipLabel,
            ClipDurationSeconds = clipDuration,
            ForceExactClipCut = ExactClipCutCheckBox.IsChecked,
            IsPlaylistItem = false
        });

        RefreshQueueUi();
        StatusLabel.Text = $"\"{_singleVideoTitle}\" kuyruğa eklendi.";
    }

    private void OnAddPlaylistToQueueClicked(object? sender, EventArgs e)
    {
        if (_isDownloading) return;

        var selected = _playlistItems.Where(x => x.IsSelected).ToList();
        if (selected.Count == 0) return;

        var audioFmt = (AudioFormatType)Math.Clamp(AudioFormatPicker.SelectedIndex, 0, 4);
        var codecPref = (VideoCodecPreference)Math.Clamp(CodecPicker.SelectedIndex, 0, 3);
        string globalQuality = QualityPicker.SelectedItem?.ToString() ?? string.Empty;

        int idx = 1;
        foreach (var item in selected)
        {
            bool isAudio = item.IsAudioMode && string.IsNullOrEmpty(item.CustomFormatId);
            _queueItems.Add(new DownloadQueueItem
            {
                Url = item.Url,
                Title = item.Title,
                Thumbnail = item.Thumbnail,
                IsAudioOnly = isAudio,
                AudioFormat = audioFmt,
                GlobalQuality = globalQuality,
                CodecPreference = codecPref,
                CustomFormatId = item.CustomFormatId,
                CustomFormatName = item.CustomFormatName,
                SubtitleLanguage = item.SelectedSubtitle,
                IsPlaylistItem = true,
                PlaylistTitle = _currentPlaylistTitle,
                PlaylistIndex = idx++
            });
        }

        PlaylistContentContainer.IsVisible = false;
        TogglePlaylistBtn.Text = "➕";
        RefreshQueueUi();
        StatusLabel.Text = $"{selected.Count} öğe kuyruğa eklendi.";
    }

    private void OnRemoveQueueItemClicked(object? sender, EventArgs e)
    {
        if (_isDownloading) return;
        if (sender is Button { BindingContext: DownloadQueueItem item })
        {
            _queueItems.Remove(item);
            RefreshQueueUi();
        }
    }

    private void OnClearCompletedQueueClicked(object? sender, EventArgs e)
    {
        if (_isDownloading) return;
        var done = _queueItems.Where(q => q.IsCompleted).ToList();
        foreach (var item in done) _queueItems.Remove(item);
        RefreshQueueUi();
    }

    private void OnClearAllQueueClicked(object? sender, EventArgs e)
    {
        if (_isDownloading) return;
        _queueItems.Clear();
        RefreshQueueUi();
    }

    private void RefreshQueueUi()
    {
        QueueBorder.IsVisible = _queueItems.Count > 0;
        QueueCountLabel.Text = $"({_queueItems.Count} Öğe)";
        UpdateDownloadButtonText();
    }

    // --- GEÇMİŞ YÖNETİMİ ---

    private async Task ReloadHistoryAsync()
    {
        var items = await _historyService.LoadAsync();
        _historyItems.Clear();
        foreach (var item in items) _historyItems.Add(item);
        HistoryHeaderLabel.Text = $"📜 İndirme Geçmişi ({_historyItems.Count})";
    }

    private async void OnOpenHistoryFileClicked(object? sender, EventArgs e)
    {
        if (sender is Button { BindingContext: DownloadHistoryItem item })
        {
            if (!_windowHelper.OpenFile(item.FilePath))
                await DisplayAlert("Dosya Bulunamadı", "Bu dosya taşınmış veya silinmiş olabilir.", "Tamam");
        }
    }

    private void OnRevealHistoryFileClicked(object? sender, EventArgs e)
    {
        if (sender is Button { BindingContext: DownloadHistoryItem item })
            _windowHelper.RevealFileInExplorer(item.FilePath, _downloadDir);
    }

    private async void OnRemoveHistoryItemClicked(object? sender, EventArgs e)
    {
        if (sender is Button { BindingContext: DownloadHistoryItem item })
        {
            await _historyService.RemoveAsync(item.Id);
            _historyItems.Remove(item);
            HistoryHeaderLabel.Text = $"📜 İndirme Geçmişi ({_historyItems.Count})";
        }
    }

    private async void OnClearHistoryClicked(object? sender, EventArgs e)
    {
        if (_historyItems.Count == 0) return;

        bool confirm = await DisplayAlert("Geçmişi Temizle", "Tüm indirme geçmişi kayıtları silinsin mi? (İndirilen dosyalar silinmez.)", "Temizle", "Vazgeç");
        if (!confirm) return;

        await _historyService.ClearHistoryAsync();
        _historyItems.Clear();
        HistoryHeaderLabel.Text = "📜 İndirme Geçmişi (0)";
    }

    // --- İNDİRME MOTORU ---

    private void OnCancelClicked(object? sender, EventArgs e)
    {
        if (_downloadCts is null || _downloadCts.IsCancellationRequested) return;

        _downloadCts.Cancel();
        CancelBtn.IsEnabled = false;
        CurrentFileLabel.Text = "❌ İşlem iptal ediliyor...";
        ProgressText.Text = "Kullanıcı durdurdu.";
        ProgressText.TextColor = Colors.Red;
    }

    private async void OnDownloadClicked(object? sender, EventArgs e)
    {
        if (_isDownloading || _isFetching) return;

        if (!_ytDlp.IsFfmpegAvailable || !_ytDlp.IsFfprobeAvailable)
        {
            await DisplayAlert(
                "Kritik Hata",
                "ffmpeg.exe ve ffprobe.exe dosyalarının her ikisi de uygulama klasöründe bulunmalıdır.",
                "Tamam");
            return;
        }

        if (!string.IsNullOrWhiteSpace(_cookiesPath) && !File.Exists(_cookiesPath))
        {
            bool cont = await DisplayAlert(
                "Çerez Dosyası Bulunamadı",
                "Ayarlarda seçili cookies.txt dosyası silinmiş veya taşınmış. Çerezsiz devam edilsin mi?",
                "Devam Et",
                "Vazgeç");
            if (!cont) return;
        }

        var pendingQueue = _queueItems.Where(q => !q.IsCompleted).ToList();
        bool isQueueDownload = pendingQueue.Count > 0;
        bool isPlaylistDownload = !isQueueDownload && PlaylistSelectionBorder.IsVisible;

        string validSingleUrl = string.Empty;
        string? singleClipSection = null;
        string? singleClipLabel = null;
        double? singleClipDuration = null;

        if (!isQueueDownload && !isPlaylistDownload)
        {
            string rawLink = UrlEntry.Text?.Trim() ?? string.Empty;
            if (!_ytDlp.TryValidateUrl(rawLink, MultiPlatformSwitch.IsToggled, isAutoPaste: false, out validSingleUrl))
            {
                await DisplayAlert("Hata", "Lütfen geçerli bir link yapıştırın.", "Tamam");
                return;
            }

            if (!_ytDlp.TryBuildClipSection(
                    ClipStartEntry.Text,
                    ClipEndEntry.Text,
                    out singleClipSection,
                    out singleClipLabel,
                    out singleClipDuration,
                    out string? clipErr))
            {
                await DisplayAlert("Geçersiz Kesit Aralığı", clipErr, "Tamam");
                return;
            }
        }

        var selectedPlaylistItems = isPlaylistDownload
            ? _playlistItems.Where(x => x.IsSelected).ToList()
            : new List<PlaylistItem>();

        if (isPlaylistDownload && selectedPlaylistItems.Count == 0)
        {
            await DisplayAlert("Uyarı", "Lütfen listeden indirilecek en az 1 video seçin.", "Tamam");
            return;
        }

        int maxParallel = ParallelCountPicker.SelectedIndex + 1;
        string? rateLimit = GetSelectedRateLimit();
        string? cookiesPath = GetValidCookiesPath();
        string? archivePath = UseArchiveSwitch.IsToggled ? _historyService.ArchiveFilePath : null;
        bool useSponsorBlock = SponsorBlockSwitch.IsToggled;
        bool embedChapters = EmbedChaptersSwitch.IsToggled;
        bool splitChapters = SplitChaptersSwitch.IsToggled;
        bool preferOriginalAudio = PreferOriginalAudioSwitch.IsToggled;
        var codecPref = (VideoCodecPreference)Math.Clamp(CodecPicker.SelectedIndex, 0, 3);
        var audioFormat = (AudioFormatType)Math.Clamp(AudioFormatPicker.SelectedIndex, 0, 4);
        bool isGlobalAudio = RadioAudio.IsChecked;
        string globalQuality = QualityPicker.SelectedItem?.ToString() ?? string.Empty;

        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();
        var ct = _downloadCts.Token;

        SetDownloadUiState(isDownloading: true);
        ProgressContainer.IsVisible = true;
        DownloadProgressBar.Progress = 0;
        ProgressText.TextColor = (Color)Resources["SubTextColor"];
        ProgressText.Text = "Hazırlanıyor...";

        int successCount = 0;
        int skippedCount = 0;
        int completedCount = 0;
        var failedDetails = new List<string>();
        bool wasCancelled = false;
        object stateLock = new();

        try
        {
            if (isQueueDownload)
            {
                int total = pendingQueue.Count;
                TotalProgressText.IsVisible = true;
                TotalProgressText.Text = $"📥 Kuyruk İlerlemesi: 0 / {total} (Paralel: {maxParallel})";
                CurrentFileLabel.Text = $"⬇ {total} öğelik kuyruk indiriliyor...";

                using var semaphore = new SemaphoreSlim(maxParallel);
                var tasks = pendingQueue.Select(async (qItem, idx) =>
                {
                    bool acquired = false;
                    try
                    {
                        await semaphore.WaitAsync(ct);
                        acquired = true;
                        if (ct.IsCancellationRequested) return;

                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            qItem.IsProgressVisible = true;
                            qItem.Progress = 0;
                            qItem.StatusText = "⬇ İndiriliyor...";
                        });

                        var req = new DownloadRequest
                        {
                            Url = qItem.Url,
                            OutputDirectory = _downloadDir,
                            IsAudioOnly = qItem.IsAudioOnly,
                            AudioFormat = qItem.AudioFormat,
                            GlobalQuality = qItem.GlobalQuality,
                            CodecPreference = qItem.CodecPreference,
                            CustomFormatId = qItem.CustomFormatId,
                            CustomFormatName = qItem.CustomFormatName,
                            SubtitleLanguage = qItem.SubtitleLanguage,
                            ClipSection = qItem.ClipSection,
                            ClipRangeLabel = qItem.ClipRangeLabel,
                            ClipDurationSeconds = qItem.ClipDurationSeconds,
                            ForceExactClipCut = qItem.ForceExactClipCut,
                            MaxParallelDownloads = maxParallel,
                            UseSponsorBlock = useSponsorBlock,
                            EmbedChapters = embedChapters,
                            SplitChapters = splitChapters,
                            PreferOriginalAudio = preferOriginalAudio,
                            RateLimit = rateLimit,
                            CookiesFilePath = cookiesPath,
                            ArchiveFilePath = archivePath,
                            IsPlaylistItem = qItem.IsPlaylistItem,
                            PlaylistTitle = qItem.PlaylistTitle,
                            ItemIndex = qItem.IsPlaylistItem ? qItem.PlaylistIndex : idx + 1,
                            TotalCount = total,
                            VideoTitle = qItem.Title
                        };

                        var rowProgress = new Progress<DownloadProgressInfo>(info =>
                        {
                            if (ct.IsCancellationRequested) return;
                            if (info.Progress.HasValue) qItem.Progress = info.Progress.Value;
                            if (!string.IsNullOrEmpty(info.ProgressText)) qItem.StatusText = info.ProgressText;

                            if (maxParallel == 1)
                            {
                                if (info.Progress.HasValue) DownloadProgressBar.Progress = info.Progress.Value;
                                if (!string.IsNullOrEmpty(info.CurrentFileLabel)) CurrentFileLabel.Text = info.CurrentFileLabel;
                                if (!string.IsNullOrEmpty(info.ProgressText)) ProgressText.Text = info.ProgressText;
                            }
                        });

                        var result = await _ytDlp.DownloadAsync(req, rowProgress, ct);

                        if (result.WasCancelled)
                        {
                            lock (stateLock) wasCancelled = true;
                            MainThread.BeginInvokeOnMainThread(() =>
                            {
                                qItem.IsProgressVisible = false;
                                qItem.StatusText = "❌ İptal edildi";
                            });
                            return;
                        }

                        if (result.Success)
                        {
                            if (result.SkippedByArchive)
                            {
                                lock (stateLock) { skippedCount++; completedCount++; }
                                MainThread.BeginInvokeOnMainThread(() =>
                                {
                                    qItem.IsCompleted = true;
                                    qItem.Progress = 1.0;
                                    qItem.IsProgressVisible = false;
                                    qItem.StatusText = "⏭ Arşivde mevcut (atlandı)";
                                });
                            }
                            else
                            {
                                lock (stateLock) { successCount++; completedCount++; }
                                MainThread.BeginInvokeOnMainThread(() =>
                                {
                                    qItem.IsCompleted = true;
                                    qItem.Progress = 1.0;
                                    qItem.IsProgressVisible = false;
                                    qItem.StatusText = "✅ Tamamlandı";
                                });
                                await RecordHistoryAsync(qItem.Title, qItem.Url, BuildHistoryBadge(req), result.OutputFilePath);
                            }
                        }
                        else
                        {
                            lock (stateLock)
                            {
                                completedCount++;
                                failedDetails.Add($"{qItem.Title}: {result.ErrorMessage}");
                            }
                            MainThread.BeginInvokeOnMainThread(() =>
                            {
                                qItem.HasError = true;
                                qItem.IsProgressVisible = false;
                                qItem.StatusText = $"❌ {result.ErrorMessage}";
                            });
                        }

                        int doneNow;
                        lock (stateLock) doneNow = completedCount;
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            TotalProgressText.Text = $"📥 Kuyruk İlerlemesi: {doneNow} / {total} (Paralel: {maxParallel})";
                            if (maxParallel > 1)
                            {
                                DownloadProgressBar.Progress = (double)doneNow / total;
                                ProgressText.Text = $"{doneNow} / {total} tamamlandı";
                            }
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        lock (stateLock) wasCancelled = true;
                    }
                    finally
                    {
                        if (acquired) semaphore.Release();
                    }
                }).ToList();

                await Task.WhenAll(tasks);
            }
            else if (isPlaylistDownload)
            {
                int total = selectedPlaylistItems.Count;
                TotalProgressText.IsVisible = true;
                TotalProgressText.Text = $"📁 Toplam İlerleme: 0 / {total} (Paralel: {maxParallel})";
                CurrentFileLabel.Text = $"⬇ {total} videoluk liste indiriliyor...";

                using var semaphore = new SemaphoreSlim(maxParallel);
                var tasks = selectedPlaylistItems.Select(async (item, idx) =>
                {
                    bool acquired = false;
                    try
                    {
                        await semaphore.WaitAsync(ct);
                        acquired = true;
                        if (ct.IsCancellationRequested) return;

                        int itemNo = idx + 1;
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            item.IsDownloadingRow = true;
                            item.Progress = 0;
                            item.LiveStatus = "⬇ İndiriliyor...";
                            if (maxParallel == 1)
                            {
                                if (!string.IsNullOrEmpty(item.Thumbnail))
                                    ThumbnailImage.Source = ImageSource.FromUri(new Uri(item.Thumbnail));
                                VideoTitleLabel.Text = item.Title;
                            }
                        });

                        bool processAudio = item.IsAudioMode && string.IsNullOrEmpty(item.CustomFormatId);
                        var req = new DownloadRequest
                        {
                            Url = item.Url,
                            OutputDirectory = _downloadDir,
                            IsAudioOnly = processAudio,
                            AudioFormat = audioFormat,
                            GlobalQuality = globalQuality,
                            CodecPreference = codecPref,
                            CustomFormatId = item.CustomFormatId,
                            CustomFormatName = item.CustomFormatName,
                            SubtitleLanguage = item.SelectedSubtitle,
                            MaxParallelDownloads = maxParallel,
                            UseSponsorBlock = useSponsorBlock,
                            EmbedChapters = embedChapters,
                            SplitChapters = splitChapters,
                            PreferOriginalAudio = preferOriginalAudio,
                            RateLimit = rateLimit,
                            CookiesFilePath = cookiesPath,
                            ArchiveFilePath = archivePath,
                            IsPlaylistItem = true,
                            PlaylistTitle = _currentPlaylistTitle,
                            ItemIndex = itemNo,
                            TotalCount = total,
                            VideoTitle = item.Title
                        };

                        var rowProgress = new Progress<DownloadProgressInfo>(info =>
                        {
                            if (ct.IsCancellationRequested) return;
                            if (info.Progress.HasValue) item.Progress = info.Progress.Value;
                            if (!string.IsNullOrEmpty(info.ProgressText)) item.LiveStatus = info.ProgressText;

                            if (maxParallel == 1)
                            {
                                if (info.Progress.HasValue) DownloadProgressBar.Progress = info.Progress.Value;
                                if (!string.IsNullOrEmpty(info.CurrentFileLabel)) CurrentFileLabel.Text = info.CurrentFileLabel;
                                if (!string.IsNullOrEmpty(info.ProgressText)) ProgressText.Text = info.ProgressText;
                            }
                        });

                        var result = await _ytDlp.DownloadAsync(req, rowProgress, ct);

                        if (result.WasCancelled)
                        {
                            lock (stateLock) wasCancelled = true;
                            MainThread.BeginInvokeOnMainThread(() =>
                            {
                                item.IsDownloadingRow = false;
                                item.LiveStatus = "❌ İptal edildi";
                            });
                            return;
                        }

                        if (result.Success)
                        {
                            if (result.SkippedByArchive)
                            {
                                lock (stateLock) { skippedCount++; completedCount++; }
                                MainThread.BeginInvokeOnMainThread(() =>
                                {
                                    item.Progress = 1.0;
                                    item.IsDownloadingRow = false;
                                    item.LiveStatus = "⏭ Arşivde mevcut";
                                });
                            }
                            else
                            {
                                lock (stateLock) { successCount++; completedCount++; }
                                MainThread.BeginInvokeOnMainThread(() =>
                                {
                                    item.Progress = 1.0;
                                    item.IsDownloadingRow = false;
                                    item.LiveStatus = "✅ Tamamlandı";
                                });
                                await RecordHistoryAsync(item.Title, item.Url, BuildHistoryBadge(req), result.OutputFilePath);
                            }
                        }
                        else
                        {
                            lock (stateLock)
                            {
                                completedCount++;
                                failedDetails.Add($"{item.Title}: {result.ErrorMessage}");
                            }
                            MainThread.BeginInvokeOnMainThread(() =>
                            {
                                item.IsDownloadingRow = false;
                                item.LiveStatus = "❌ Hata";
                            });
                        }

                        int doneNow;
                        lock (stateLock) doneNow = completedCount;
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            TotalProgressText.Text = $"📁 Toplam İlerleme: {doneNow} / {total} (Paralel: {maxParallel})";
                            if (maxParallel > 1)
                            {
                                DownloadProgressBar.Progress = (double)doneNow / total;
                                ProgressText.Text = $"{doneNow} / {total} tamamlandı";
                            }
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        lock (stateLock) wasCancelled = true;
                    }
                    finally
                    {
                        if (acquired) semaphore.Release();
                    }
                }).ToList();

                await Task.WhenAll(tasks);
            }
            else
            {
                TotalProgressText.IsVisible = false;
                bool processAudio = isGlobalAudio && string.IsNullOrEmpty(_singleCustomFormatId);

                var req = new DownloadRequest
                {
                    Url = validSingleUrl,
                    OutputDirectory = _downloadDir,
                    IsAudioOnly = processAudio,
                    AudioFormat = audioFormat,
                    GlobalQuality = globalQuality,
                    CodecPreference = codecPref,
                    CustomFormatId = _singleCustomFormatId,
                    CustomFormatName = _singleCustomFormatName,
                    SubtitleLanguage = _singleSelectedSubtitle,
                    ClipSection = singleClipSection,
                    ClipRangeLabel = singleClipLabel,
                    ClipDurationSeconds = singleClipDuration,
                    ForceExactClipCut = ExactClipCutCheckBox.IsChecked,
                    MaxParallelDownloads = 1,
                    UseSponsorBlock = useSponsorBlock,
                    EmbedChapters = embedChapters,
                    SplitChapters = splitChapters,
                    PreferOriginalAudio = preferOriginalAudio,
                    RateLimit = rateLimit,
                    CookiesFilePath = cookiesPath,
                    ArchiveFilePath = archivePath,
                    IsPlaylistItem = false,
                    VideoTitle = _singleVideoTitle
                };

                var singleProgress = new Progress<DownloadProgressInfo>(info =>
                {
                    if (ct.IsCancellationRequested) return;
                    if (info.Progress.HasValue) DownloadProgressBar.Progress = info.Progress.Value;
                    if (!string.IsNullOrEmpty(info.CurrentFileLabel)) CurrentFileLabel.Text = info.CurrentFileLabel;
                    if (!string.IsNullOrEmpty(info.ProgressText))
                    {
                        ProgressText.Text = info.ProgressText;
                        ProgressText.TextColor = info.IsWarning ? Colors.OrangeRed : (Color)Resources["SubTextColor"];
                    }
                });

                var result = await _ytDlp.DownloadAsync(req, singleProgress, ct);
                wasCancelled = result.WasCancelled;

                if (result.Success)
                {
                    if (result.SkippedByArchive)
                    {
                        skippedCount = 1;
                    }
                    else
                    {
                        successCount = 1;
                        await RecordHistoryAsync(_singleVideoTitle, validSingleUrl, BuildHistoryBadge(req), result.OutputFilePath);
                    }
                }
                else if (!result.WasCancelled)
                {
                    failedDetails.Add(result.ErrorMessage ?? "Bilinmeyen hata.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
        }
        finally
        {
            SetDownloadUiState(isDownloading: false);
            _downloadCts?.Dispose();
            _downloadCts = null;
            UpdateArchiveLabel();
            UpdateDownloadButtonText();
        }

        if (wasCancelled)
        {
            CurrentFileLabel.Text = "❌ İşlem iptal edildi.";
            ProgressText.Text = "Kullanıcı durdurdu.";
            ProgressText.TextColor = Colors.Red;
            return;
        }

        if (failedDetails.Count == 0)
        {
            DownloadProgressBar.Progress = 1.0;
            CurrentFileLabel.Text = skippedCount > 0 && successCount == 0
                ? $"⏭ {skippedCount} video zaten arşivde kayıtlıydı (atlandı)."
                : skippedCount > 0
                    ? $"✅ {successCount} indirildi, {skippedCount} arşivden atlandı!"
                    : "✅ Tüm İşlemler Başarıyla Tamamlandı!";

            ProgressText.Text = "İndirme bitti.";
            ProgressText.TextColor = (Color)Resources["AccentColor"];

            if (successCount > 0 && Preferences.Default.Get("AutoOpenFolder", false))
                _windowHelper.OpenFolder(_downloadDir);
        }
        else if (successCount > 0 || skippedCount > 0)
        {
            CurrentFileLabel.Text = $"⚠️ {successCount} indirildi, {failedDetails.Count} başarısız.";
            ProgressText.Text = failedDetails[0];
            ProgressText.TextColor = Colors.OrangeRed;
            await DisplayAlert("Kısmi Tamamlanma", string.Join("\n\n", failedDetails.Take(5)), "Tamam");
        }
        else
        {
            CurrentFileLabel.Text = "❌ İndirme başarısız oldu.";
            ProgressText.Text = failedDetails[0];
            ProgressText.TextColor = Colors.Red;
            await DisplayAlert("İndirme Hatası", failedDetails[0], "Tamam");
        }
    }

    private async Task RecordHistoryAsync(string title, string url, string badge, string? filePath)
    {
        var record = new DownloadHistoryItem
        {
            Title = title,
            Url = url,
            FormatBadge = badge,
            FilePath = filePath ?? _downloadDir,
            DownloadedAt = DateTime.Now
        };

        await _historyService.AddAsync(record);

        MainThread.BeginInvokeOnMainThread(() =>
        {
            _historyItems.Insert(0, record);
            HistoryHeaderLabel.Text = $"📜 İndirme Geçmişi ({_historyItems.Count})";
        });
    }

    private static string BuildHistoryBadge(DownloadRequest req)
    {
        string clip = !string.IsNullOrEmpty(req.ClipSection) ? " ✂️" : string.Empty;
        if (req.IsAudioOnly)
            return $"🎵 {req.AudioFormat.ToString().ToUpperInvariant()} • {req.GlobalQuality}{clip}";

        if (!string.IsNullOrEmpty(req.CustomFormatName))
            return $"🎬 {req.CustomFormatName}{clip}";

        return $"🎬 Video • {req.GlobalQuality}{clip}";
    }

    private string? GetSelectedRateLimit() => RateLimitPicker.SelectedIndex switch
    {
        1 => "1M",
        2 => "2M",
        3 => "5M",
        4 => "10M",
        5 => "25M",
        _ => null
    };

    private void SetDownloadUiState(bool isDownloading)
    {
        _isDownloading = isDownloading;

        DownloadBtn.IsEnabled = !isDownloading && _isSystemReady;
        FetchInfoBtn.IsEnabled = !isDownloading && _isSystemReady;
        PasteBtn.IsEnabled = !isDownloading && _isSystemReady;
        UrlEntry.IsEnabled = !isDownloading;
        SelectFolderBtn.IsEnabled = !isDownloading;
        SettingsBtn.IsEnabled = !isDownloading;
        HistoryBtn.IsEnabled = !isDownloading;
        SettingsPanel.IsEnabled = !isDownloading;
        SingleVideoExtrasPanel.IsEnabled = !isDownloading;
        ClipPanel.IsEnabled = !isDownloading;
        AddPlaylistToQueueBtn.IsEnabled = !isDownloading;
        ClearCompletedQueueBtn.IsEnabled = !isDownloading;
        ClearAllQueueBtn.IsEnabled = !isDownloading;

        bool hasSingleCustomFormat = !string.IsNullOrEmpty(_singleCustomFormatId);
        FormatQualityPanel.IsEnabled = !isDownloading && !hasSingleCustomFormat;
        FormatQualityPanel.Opacity = hasSingleCustomFormat ? 0.5 : 1.0;

        CancelBtn.IsVisible = isDownloading;
        CancelBtn.IsEnabled = isDownloading;
    }
}