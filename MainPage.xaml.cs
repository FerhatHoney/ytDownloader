using System.Collections.ObjectModel;
using ytDownloader.Models;
using ytDownloader.Services;

namespace ytDownloader;

public partial class MainPage : ContentPage
{
    private readonly YtDlpService _ytDlp;
    private readonly WindowHelper _windowHelper;

    private readonly ObservableCollection<PlaylistItem> _playlistItems = new();

    private string _downloadDir;
    private string _lastPastedLink = string.Empty;
    private string _currentVideoUrl = string.Empty;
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

    public MainPage(YtDlpService ytDlp, WindowHelper windowHelper)
    {
        InitializeComponent();

        _ytDlp = ytDlp;
        _windowHelper = windowHelper;

        PlaylistCollectionView.ItemsSource = _playlistItems;

        string defaultDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "ytDownloader_Indirilenler");

        _downloadDir = Preferences.Default.Get("DownloadDir", defaultDir);
        if (!Directory.Exists(_downloadDir)) Directory.CreateDirectory(_downloadDir);
        FolderEntry.Text = _downloadDir;

        AutoPasteSwitch.IsToggled = Preferences.Default.Get("AutoPaste", true);
        BringToFrontSwitch.IsToggled = Preferences.Default.Get("BringToFront", true);
        AutoOpenFolderSwitch.IsToggled = Preferences.Default.Get("AutoOpenFolder", false);
        SponsorBlockSwitch.IsToggled = Preferences.Default.Get("UseSponsorBlock", false);

        AutoPasteSwitch.Toggled += (_, e) => Preferences.Default.Set("AutoPaste", e.Value);
        BringToFrontSwitch.Toggled += (_, e) => Preferences.Default.Set("BringToFront", e.Value);
        AutoOpenFolderSwitch.Toggled += (_, e) => Preferences.Default.Set("AutoOpenFolder", e.Value);
        SponsorBlockSwitch.Toggled += (_, e) => Preferences.Default.Set("UseSponsorBlock", e.Value);

        ThemePicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("AppTheme", 1), 0, 3);
        ColorPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("AppColor", 0), 0, 7);
        DefaultAudioPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultAudio", 0), 0, 2);
        DefaultVideoPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultVideo", 0), 0, 5);
        CodecPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultCodec", 0), 0, 3);

        ApplyThemeAndColor();
        _isInitializing = false;
        LoadQualityOptions(true);

        _ = InitializeSystemAndClipboardAsync();
    }

    private async Task InitializeSystemAndClipboardAsync()
    {
        DownloadBtn.IsEnabled = false;
        FetchInfoBtn.IsEnabled = false;
        PasteBtn.IsEnabled = false;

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

    private void ApplyThemeAndColor()
    {
        switch (ThemePicker.SelectedIndex)
        {
            case 0: // Açık
                Resources["BgColor"] = Color.FromArgb("#F3F4F6");
                Resources["PanelBgColor"] = Color.FromArgb("#FFFFFF");
                Resources["CardBgColor"] = Color.FromArgb("#F9FAFB");
                Resources["TextColor"] = Color.FromArgb("#111827");
                Resources["SubTextColor"] = Color.FromArgb("#6B7280");
                Resources["EntryBgColor"] = Color.FromArgb("#E5E7EB");
                Resources["BorderColor"] = Color.FromArgb("#D1D5DB");
                break;
            case 2: // OLED
                Resources["BgColor"] = Color.FromArgb("#000000");
                Resources["PanelBgColor"] = Color.FromArgb("#0A0A0A");
                Resources["CardBgColor"] = Color.FromArgb("#111111");
                Resources["TextColor"] = Color.FromArgb("#FFFFFF");
                Resources["SubTextColor"] = Color.FromArgb("#9CA3AF");
                Resources["EntryBgColor"] = Color.FromArgb("#1A1A1A");
                Resources["BorderColor"] = Color.FromArgb("#262626");
                break;
            case 3: // Matrix
                Resources["BgColor"] = Color.FromArgb("#0D0D0D");
                Resources["PanelBgColor"] = Color.FromArgb("#121212");
                Resources["CardBgColor"] = Color.FromArgb("#1A1A1A");
                Resources["TextColor"] = Color.FromArgb("#00FF41");
                Resources["SubTextColor"] = Color.FromArgb("#008F11");
                Resources["EntryBgColor"] = Color.FromArgb("#1A1A1A");
                Resources["BorderColor"] = Color.FromArgb("#008F11");
                break;
            default: // Koyu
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

    private void OnSettingsClicked(object? sender, EventArgs e) =>
        SettingsPanel.IsVisible = !SettingsPanel.IsVisible;

    private void OnTogglePlaylistClicked(object? sender, EventArgs e)
    {
        PlaylistContentContainer.IsVisible = !PlaylistContentContainer.IsVisible;
        TogglePlaylistBtn.Text = PlaylistContentContainer.IsVisible ? "➖" : "➕";
    }

    private void OnDefaultQualityChanged(object? sender, EventArgs e)
    {
        if (_isInitializing) return;
        Preferences.Default.Set("DefaultAudio", DefaultAudioPicker.SelectedIndex);
        Preferences.Default.Set("DefaultVideo", DefaultVideoPicker.SelectedIndex);
        LoadQualityOptions(RadioMp3.IsChecked);
    }

    private void OnFormatChanged(object? sender, CheckedChangedEventArgs e)
    {
        // RadioButton geçişinde yalnızca seçilen (true) olayını işle
        if (!e.Value || _isInitializing) return;

        bool isMp3 = RadioMp3.IsChecked;
        LoadQualityOptions(isMp3);

        // Özel format atanmış öğelerin tercihini bozmadan diğerlerini güncelle
        foreach (var item in _playlistItems)
        {
            if (string.IsNullOrEmpty(item.CustomFormatId))
                item.IsAudioMode = isMp3;
        }
    }

    private void LoadQualityOptions(bool isMp3)
    {
        QualityPicker.Items.Clear();

        if (isMp3)
        {
            QualityPicker.Items.Add("320 Kbps");
            QualityPicker.Items.Add("192 Kbps");
            QualityPicker.Items.Add("128 Kbps");
            QualityPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultAudio", 0), 0, 2);
        }
        else
        {
            QualityPicker.Items.Add("En İyi (Max)");
            QualityPicker.Items.Add("2160p (4K)");
            QualityPicker.Items.Add("1440p (2K)");
            QualityPicker.Items.Add("1080p (FHD)");
            QualityPicker.Items.Add("720p (HD)");
            QualityPicker.Items.Add("480p (SD)");
            QualityPicker.SelectedIndex = Math.Clamp(Preferences.Default.Get("DefaultVideo", 0), 0, 5);
        }
    }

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
        if (_ytDlp.TryValidateYouTubeUrl(_currentVideoUrl, out string validUrl))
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
        if (!_ytDlp.TryValidateYouTubeUrl(text, out string normalizedUrl)) return;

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
        string? selectedPath = await _windowHelper.PickFolderAsync(Window);
        if (string.IsNullOrWhiteSpace(selectedPath)) return;

        _downloadDir = selectedPath;
        FolderEntry.Text = _downloadDir;
        Preferences.Default.Set("DownloadDir", _downloadDir);
    }

    private void OnOpenFolderClicked(object? sender, EventArgs e) =>
        _windowHelper.OpenFolder(_downloadDir);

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
        if (!_ytDlp.TryValidateYouTubeUrl(rawLink, out string normalizedUrl))
        {
            await DisplayAlert("Geçersiz Bağlantı", "Lütfen geçerli bir YouTube bağlantısı girin.", "Tamam");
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

        _currentVideoUrl = normalizedUrl;
        _singleCustomFormatId = string.Empty;
        _singleCustomFormatName = string.Empty;
        _singleSelectedSubtitle = string.Empty;

        PlaylistSelectionBorder.IsVisible = false;
        SingleVideoExtrasPanel.IsVisible = false;
        SingleStatusLabel.Text = string.Empty;
        FormatQualityPanel.IsEnabled = true;
        FormatQualityPanel.Opacity = 1.0;
        TotalProgressText.IsVisible = false;
        StatusLabel.Text = fetchAsPlaylist ? "Oynatma listesi taranıyor..." : "Video bilgileri alınıyor...";

        try
        {
            if (fetchAsPlaylist)
            {
                var playlist = await _ytDlp.FetchPlaylistInfoAsync(normalizedUrl, RadioMp3.IsChecked);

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
                    ThumbnailImage.Source = ImageSource.FromUri(new Uri(_playlistItems[0].Thumbnail));
                    VideoDurationLabel.Text = "⏱ Liste";
                }

                StatusLabel.Text = $"{_playlistItems.Count} video listelendi.";
            }
            else
            {
                var meta = await _ytDlp.FetchSingleVideoInfoAsync(normalizedUrl);

                _singleVideoTitle = meta.Title;
                VideoTitleLabel.Text = meta.Title;
                VideoDurationLabel.Text = $"⏱ {meta.DurationText}";
                if (!string.IsNullOrEmpty(meta.ThumbnailUrl))
                    ThumbnailImage.Source = ImageSource.FromUri(new Uri(meta.ThumbnailUrl));

                SingleVideoExtrasPanel.IsVisible = true;
                StatusLabel.Text = "Video hazır.";
            }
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

        if (!_ytDlp.TryValidateYouTubeUrl(url, out string validUrl)) return;

        if (clickedBtn is not null)
        {
            clickedBtn.IsEnabled = false;
            clickedBtn.Text = "⏳";
        }

        try
        {
            var subLangs = await _ytDlp.FetchSubtitlesAsync(validUrl);
            if (subLangs.Count == 0)
            {
                await DisplayAlert("Bilgi", "Bu videoda uygun altyazı bulunamadı.", "Tamam");
                return;
            }

            subLangs.Insert(0, "Sıfırla (Altyazısız)");
            string action = await DisplayActionSheet("Altyazı Seçin (Gömülü MKV İnecek)", "Kapat", null, subLangs.ToArray());

            if (string.IsNullOrEmpty(action) || action == "Kapat") return;

            string selCode = action == "Sıfırla (Altyazısız)" ? string.Empty : action;

            if (pItem is not null)
            {
                pItem.SelectedSubtitle = selCode;
                if (!string.IsNullOrEmpty(selCode)) pItem.IsAudioMode = false;
                pItem.RefreshStatus();
            }
            else
            {
                _singleSelectedSubtitle = selCode;
                if (!string.IsNullOrEmpty(selCode)) RadioMp4.IsChecked = true;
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

        if (!_ytDlp.TryValidateYouTubeUrl(url, out string validUrl)) return;

        if (clickedBtn is not null)
        {
            clickedBtn.IsEnabled = false;
            clickedBtn.Text = "⏳";
        }

        try
        {
            var parsedFormats = await _ytDlp.FetchFormatsAsync(validUrl);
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
                    RadioMp4.IsChecked = true;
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
                clickedBtn.Text = pItem is not null ? "⚙️" : "⚙️ Özel Format";
                clickedBtn.IsEnabled = true;
            }
        }
    }

    private void UpdateSingleVideoStatus()
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(_singleSelectedSubtitle))
            parts.Add($"[Altyazı: {_singleSelectedSubtitle}]");
        if (!string.IsNullOrEmpty(_singleCustomFormatName))
            parts.Add(_singleCustomFormatName);

        SingleStatusLabel.Text = string.Join(" ", parts);
    }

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

        string rawLink = UrlEntry.Text?.Trim() ?? string.Empty;
        if (!_ytDlp.TryValidateYouTubeUrl(rawLink, out string validUrl))
        {
            await DisplayAlert("Hata", "Lütfen geçerli bir YouTube linki yapıştırın.", "Tamam");
            return;
        }

        if (!_ytDlp.IsFfmpegAvailable)
        {
            await DisplayAlert("Kritik Hata", "ffmpeg.exe uygulama klasöründe bulunamadı.", "Tamam");
            return;
        }

        bool isPlaylistDownload = PlaylistSelectionBorder.IsVisible;
        var selectedItems = isPlaylistDownload
            ? _playlistItems.Where(x => x.IsSelected).ToList()
            : new List<PlaylistItem>();

        if (isPlaylistDownload && selectedItems.Count == 0)
        {
            await DisplayAlert("Uyarı", "Lütfen listeden indirilecek en az 1 video seçin.", "Tamam");
            return;
        }

        bool isGlobalMp3 = RadioMp3.IsChecked;
        string globalQuality = QualityPicker.SelectedItem?.ToString() ?? string.Empty;
        var codecPref = (VideoCodecPreference)Math.Clamp(CodecPicker.SelectedIndex, 0, 3);
        bool useSponsorBlock = SponsorBlockSwitch.IsToggled;

        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();
        var ct = _downloadCts.Token;

        SetDownloadUiState(isDownloading: true);
        ProgressContainer.IsVisible = true;
        DownloadProgressBar.Progress = 0;
        ProgressText.TextColor = (Color)Resources["SubTextColor"];
        ProgressText.Text = "Hazırlanıyor...";

        if (isPlaylistDownload)
        {
            PlaylistContentContainer.IsVisible = false;
            TogglePlaylistBtn.Text = "➕";
            TotalProgressText.IsVisible = true;
            TotalProgressText.Text = $"📁 Toplam İlerleme: 0 / {selectedItems.Count} Video Tamamlandı";
        }
        else
        {
            TotalProgressText.IsVisible = false;
        }

        var progressReporter = new Progress<DownloadProgressInfo>(info =>
        {
            if (ct.IsCancellationRequested) return;

            if (info.Progress.HasValue)
                DownloadProgressBar.Progress = info.Progress.Value;

            if (!string.IsNullOrEmpty(info.CurrentFileLabel))
                CurrentFileLabel.Text = info.CurrentFileLabel;

            if (!string.IsNullOrEmpty(info.ProgressText))
            {
                ProgressText.Text = info.ProgressText;
                ProgressText.TextColor = info.IsWarning
                    ? Colors.OrangeRed
                    : (Color)Resources["SubTextColor"];
            }
        });

        int successCount = 0;
        var failedDetails = new List<string>();
        bool wasCancelled = false;

        try
        {
            if (isPlaylistDownload)
            {
                int total = selectedItems.Count;
                for (int i = 0; i < total; i++)
                {
                    if (ct.IsCancellationRequested)
                    {
                        wasCancelled = true;
                        break;
                    }

                    var item = selectedItems[i];
                    int current = i + 1;

                    ThumbnailImage.Source = ImageSource.FromUri(new Uri(item.Thumbnail));
                    VideoTitleLabel.Text = item.Title;
                    TotalProgressText.Text = $"📁 Toplam İlerleme: {successCount} / {total} Video Tamamlandı";

                    bool processAudio = item.IsAudioMode && string.IsNullOrEmpty(item.CustomFormatId);

                    var req = new DownloadRequest
                    {
                        Url = item.Url,
                        OutputDirectory = _downloadDir,
                        IsAudioOnly = processAudio,
                        GlobalQuality = globalQuality,
                        CodecPreference = codecPref,
                        CustomFormatId = item.CustomFormatId,
                        CustomFormatName = item.CustomFormatName,
                        SubtitleLanguage = item.SelectedSubtitle,
                        UseSponsorBlock = useSponsorBlock,
                        IsPlaylistItem = true,
                        PlaylistTitle = _currentPlaylistTitle,
                        ItemIndex = current,
                        TotalCount = total,
                        VideoTitle = item.Title
                    };

                    var result = await _ytDlp.DownloadAsync(req, progressReporter, ct);
                    if (result.WasCancelled)
                    {
                        wasCancelled = true;
                        break;
                    }

                    if (result.Success)
                        successCount++;
                    else
                        failedDetails.Add($"{item.Title}: {result.ErrorMessage}");

                    TotalProgressText.Text = $"📁 Toplam İlerleme: {successCount} / {total} Video Tamamlandı";
                }
            }
            else
            {
                bool processAudio = isGlobalMp3 && string.IsNullOrEmpty(_singleCustomFormatId);

                var req = new DownloadRequest
                {
                    Url = validUrl,
                    OutputDirectory = _downloadDir,
                    IsAudioOnly = processAudio,
                    GlobalQuality = globalQuality,
                    CodecPreference = codecPref,
                    CustomFormatId = _singleCustomFormatId,
                    CustomFormatName = _singleCustomFormatName,
                    SubtitleLanguage = _singleSelectedSubtitle,
                    UseSponsorBlock = useSponsorBlock,
                    IsPlaylistItem = false,
                    VideoTitle = _singleVideoTitle
                };

                var result = await _ytDlp.DownloadAsync(req, progressReporter, ct);
                wasCancelled = result.WasCancelled;

                if (result.Success)
                    successCount = 1;
                else if (!result.WasCancelled)
                    failedDetails.Add(result.ErrorMessage ?? "Bilinmeyen hata.");
            }
        }
        finally
        {
            SetDownloadUiState(isDownloading: false);
            _downloadCts?.Dispose();
            _downloadCts = null;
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
            CurrentFileLabel.Text = "✅ Tüm İşlemler Başarıyla Tamamlandı!";
            ProgressText.Text = "İndirme bitti.";
            ProgressText.TextColor = (Color)Resources["AccentColor"];

            if (Preferences.Default.Get("AutoOpenFolder", false))
                _windowHelper.OpenFolder(_downloadDir);
        }
        else if (successCount > 0)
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

    private void SetDownloadUiState(bool isDownloading)
    {
        _isDownloading = isDownloading;

        DownloadBtn.IsEnabled = !isDownloading && _isSystemReady;
        FetchInfoBtn.IsEnabled = !isDownloading && _isSystemReady;
        PasteBtn.IsEnabled = !isDownloading && _isSystemReady;
        UrlEntry.IsEnabled = !isDownloading;
        SelectFolderBtn.IsEnabled = !isDownloading;
        SettingsBtn.IsEnabled = !isDownloading;
        SettingsPanel.IsEnabled = !isDownloading;
        SingleVideoExtrasPanel.IsEnabled = !isDownloading;
        PlaylistSelectionBorder.IsEnabled = !isDownloading;

        bool hasSingleCustomFormat = !string.IsNullOrEmpty(_singleCustomFormatId);
        FormatQualityPanel.IsEnabled = !isDownloading && !hasSingleCustomFormat;
        FormatQualityPanel.Opacity = hasSingleCustomFormat ? 0.5 : 1.0;

        CancelBtn.IsVisible = isDownloading;
        CancelBtn.IsEnabled = isDownloading;
    }
}