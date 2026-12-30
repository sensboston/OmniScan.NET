using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OmniScan.Net.Assist;
using OmniScan.Net.Core;
using OmniScan.Net.Imaging;
using OmniScan.Net.Ocr;
using OmniScan.Net.Remote;

namespace OmniScan.Net.App;

public sealed record Option<T>(T Value, string Label);

public sealed class MainViewModel : INotifyPropertyChanged
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);
    private const int PreviewDpi = 75;

    // Built per instance: the window (and this model) is rebuilt when the UI language changes.
    private Option<ScanSource>[] AllSources = [];

    private static Option<ScanSource>[] SourceOptions() =>
    [
        new(ScanSource.Flatbed, Strings.Flatbed),
        new(ScanSource.Feeder, Strings.Feeder),
    ];

    private Option<ColorMode>[] AllColorModes = [];

    private static Option<ColorMode>[] ColorModeOptions() =>
    [
        new(ColorMode.Color, Strings.ColorFull),
        new(ColorMode.Grayscale, Strings.Grayscale),
        new(ColorMode.BlackWhite, Strings.BlackWhite),
    ];

    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly IReadOnlyList<IScannerBackend> _backends;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _busyTimer;
    private readonly Stopwatch _busyClock = new();
    private AssistClient? _assist;
    private string? _assistFor;
    private CancellationTokenSource? _assistRun;
    private readonly PageTexts _texts = new();
    private string _busyText = "";
    private ScannerDevice? _device;
    private string _deviceStatus = "";
    private string _status = Strings.Ready;
    private bool _isBusy;
    private bool _isSearching;

    /// <summary>A scan (false: a preview) asked for on the command line, made once a scanner is found.</summary>
    private bool? _startRequest;
    private BitmapSource? _previewImage;
    private IReadOnlyList<Option<ScanSource>> _sources;
    private IReadOnlyList<int> _dpiValues = AppSettings.StandardDpi;
    private IReadOnlyList<Option<ColorMode>> _colorModes;
    private string? _lastSavedFile;
    private ScannedFrame? _previewFrame;
    private bool _framesEdited;

    // The last scan that found nothing on the glass, kept for "save anyway" until the next scan.
    private ScannedFrame? _blankFrame;
    private SaveOptions? _blankOptions;
    private int _blankRotation;

    // "Looks like a document": offered once per run when a sheet of text is scanned into an image file.
    // "Looks like photos" is its reverse, offered once per run for the first page of a new PDF.
    private bool _documentHintUsed;
    private bool _photosHintUsed;
    private bool _hasDocumentHint;
    private ScannedFrame? _hintFrame;   // set when the scan is already saved: it is redone in the other format
    private int _hintRotation;
    private BitmapSource? _hintPageThumb;   // the PDF page a photos hint stands for, to show its card on dismiss

    // The image format the photos hint offers: the last one chosen.
    private OutputFormat _imageFormat;

    // The last PDF saved in this run, kept so that pages can still be added to it.
    private (string Path, PdfPage[] Pages, DateTime Started)? _lastPdf;
    private int _previewRotation;
    private int _previewVersion;

    public MainViewModel(SettingsStore store, AppSettings settings, IReadOnlyList<IScannerBackend> backends)
    {
        _store = store;
        _settings = settings;
        // The letter-shape guess of which way up a page is checked by reading it (see FindTextRotation).
        PageTools.ReadingSays = (page, turn) => PageReader.ReadsBetterTurnedAsync(page, turn, TextLanguage).GetAwaiter().GetResult();
        PageTools.ReadTurn = page => NotLatin(TextLanguage) && PageReader.IsAvailable
            ? PageReader.ReadUprightAsync(page, TextLanguage).GetAwaiter().GetResult().Turn
            : null;
        PageTools.ReadWhenUnsure = page => PageReader.IsAvailable
            ? PageReader.ReadUprightAsync(page, TextLanguage).GetAwaiter().GetResult().Turn
            : null;
        _imageFormat = settings.Format == OutputFormat.Pdf ? OutputFormat.Jpeg : settings.Format;
        AllSources = SourceOptions();
        AllColorModes = ColorModeOptions();
        _sources = AllSources;
        _colorModes = AllColorModes;
        _backends = backends;
        _saveTimer = new DispatcherTimer { Interval = SaveDelay };
        _saveTimer.Tick += (_, _) => SaveNow();
        _busyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _busyTimer.Tick += (_, _) => UpdateBusyStatus();
        _releaseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _releaseTimer.Tick += (_, _) => CountDownRelease();
        // Shared scanners: whether someone is using them at their computer, shown in the list.
        _inUseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _inUseTimer.Tick += (_, _) => _ = RefreshInUseAsync();
        _inUseTimer.Start();
        AskReleaseCommand = new RelayCommand(() => _ = AskReleaseAsync());
        CloseInUseCardCommand = new RelayCommand(() => SetInUseCard(null));
        GiveScannerCommand = new RelayCommand(GiveScanner);
        RefuseReleaseCommand = new RelayCommand(() => SetReleaseRequest(null, 0));

        BrowseFolderCommand = new RelayCommand(BrowseFolder);
        FramesEditedCommand = new RelayCommand(() => _framesEdited = true);
        SavePdfCommand = new RelayCommand(() => _ = SavePdfAsync(), () => Session.HasPages && !IsBusy);
        SaveAnywayCommand = new RelayCommand(() => _ = SaveAnywayAsync(), () => HasBlank && !IsBusy);
        AppendLastPdfCommand = new RelayCommand(() => _ = AppendLastPdfAsync(), () => CanAppendLastPdf && !IsBusy);
        DiscardPdfCommand = new RelayCommand(DiscardPdf, () => Session.HasPages && !IsBusy);
        DocumentHintCommand = new RelayCommand(() => _ = AcceptDocumentHintAsync(), () => HasDocumentHint && !IsBusy);
        DismissDocumentHintCommand = new RelayCommand(DismissDocumentHint);
        Session.ScanRequested += automatic =>
        {
            if (CanScan())
                _ = ScanAsync(preview: false, automatic);
        };
        Session.ShowRequested += image => PreviewImage = image;
        Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PdfSession.HasPages))
            {
                OnPropertyChanged(nameof(CanAppendLastPdf));
                AppendLastPdfCommand.RaiseCanExecuteChanged();
                SavePdfCommand.RaiseCanExecuteChanged();
                DiscardPdfCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(IsFormatSelectable));
            }
        };
        SettingsCommand = new RelayCommand(() => SettingsRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy);
        OpenFolderCommand = new RelayCommand(OpenTodayFolder);
        RefreshCommand = new RelayCommand(() => _ = RefreshDevicesAsync(), () => !_isSearching && !IsBusy);
        ScanCommand = new RelayCommand(() => _ = ScanAsync(preview: false), CanScan);
        PreviewCommand = new RelayCommand(() => _ = ScanAsync(preview: true), CanScan);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public AppSettings Settings => _settings;

    public ObservableCollection<ScannerDevice> Devices { get; } = [];

    /// <summary>The scanners are still being looked for.</summary>
    public bool IsSearchingDevices => _isSearching;

    /// <summary>Frames to cut, shown on the preview and editable by the user.</summary>
    public ObservableCollection<EditableFrame> PreviewFrames { get; } = [];

    /// <summary>The user changed the frames: the next scan cuts exactly those.</summary>
    public ICommand FramesEditedCommand { get; }

    /// <summary>A preview is on screen: its frames can be changed.</summary>
    public bool CanEditFrames => _previewFrame is not null && !IsBusy;

    /// <summary>Files saved by the last scan, with buttons to turn each one.</summary>
    public ObservableCollection<ResultItem> Results { get; } = [];

    public IReadOnlyList<Option<ScanSource>> Sources
    {
        get => _sources;
        private set => Set(ref _sources, value);
    }

    public IReadOnlyList<int> DpiValues
    {
        get => _dpiValues;
        private set => Set(ref _dpiValues, value);
    }

    public IReadOnlyList<Option<ColorMode>> ColorModes
    {
        get => _colorModes;
        private set => Set(ref _colorModes, value);
    }

    public IReadOnlyList<Option<OutputFormat>> Formats { get; } =
    [
        new(OutputFormat.Jpeg, "JPEG"),
        new(OutputFormat.Png, "PNG"),
        new(OutputFormat.Tiff, "TIFF"),
        new(OutputFormat.Pdf, "PDF"),
    ];

    public ICommand BrowseFolderCommand { get; }
    public RelayCommand SettingsCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand ScanCommand { get; }
    public RelayCommand PreviewCommand { get; }

    public ScannerDevice? Device
    {
        get => _device;
        set
        {
            if (!Set(ref _device, value))
                return;
            _previewFrame = null;
            _framesEdited = false;
            PreviewFrames.Clear();
            if (value is not null)
            {
                _settings.DeviceId = value.Id;
                ScheduleSave();
                _ = LoadCapabilitiesAsync(value);
            }

            OnPropertyChanged(nameof(Rotation));
            OnPropertyChanged(nameof(HasDevice));
            RaiseCommands();
        }
    }

    public bool HasDevice => Device is not null;

    /// <summary>Fixed rotation of the selected device (set in the settings dialog).</summary>
    public int Rotation => _settings.GetRotation(Device?.Id);

    /// <summary>Raised when the user asks for the settings dialog; the application owns it.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>Re-reads the option texts after a language change (the window itself is rebuilt by the app).</summary>
    public void LanguageChanged()
    {
        AllSources = SourceOptions();
        AllColorModes = ColorModeOptions();
        Sources = AllSources.Where(o => Sources.Any(old => old.Value == o.Value)).ToArray();
        ColorModes = AllColorModes.Where(o => ColorModes.Any(old => old.Value == o.Value)).ToArray();
        OnPropertyChanged(nameof(Source));
        OnPropertyChanged(nameof(ColorMode));
        OnPropertyChanged(nameof(Session));

        // Messages already shown are in the old language.
        Status = Session.HasPages ? Session.Summary : Strings.Ready;
    }

    /// <summary>The settings dialog changed something the window shows or uses.</summary>
    /// <summary>The key that scans, null for none (see <see cref="Shortcuts"/>).</summary>
    public System.Windows.Input.Key? ScanKey => Shortcuts.Parse(_settings.ScanKey);

    /// <summary>The key that makes a preview, null for none.</summary>
    public System.Windows.Input.Key? PreviewKey => Shortcuts.Parse(_settings.PreviewKey);

    public string? ScanShortcut => ScanKey is { } k ? string.Format(Strings.ShortcutFormat, k) : null;

    public string? PreviewShortcut => PreviewKey is { } k ? string.Format(Strings.ShortcutFormat, k) : null;

    public void SettingsApplied()
    {
        OnPropertyChanged(nameof(Rotation));
        OnPropertyChanged(nameof(ScanShortcut));
        OnPropertyChanged(nameof(PreviewShortcut));
        _ = RedrawPreviewAsync();
    }

    public string DeviceStatus
    {
        get => _deviceStatus;
        private set => Set(ref _deviceStatus, value);
    }

    public ScanSource Source
    {
        get => _settings.Source;
        set => SetSetting(_settings.Source, value, v => _settings.Source = v);
    }

    public int Dpi
    {
        get => _settings.Dpi;
        set => SetSetting(_settings.Dpi, value, v => _settings.Dpi = v);
    }

    public ColorMode ColorMode
    {
        get => _settings.ColorMode;
        set
        {
            if (SetSetting(_settings.ColorMode, value, v => _settings.ColorMode = v))
            {
                OnPropertyChanged(nameof(CanWhitePaper));
                OnPropertyChanged(nameof(CanEnhance));
                _ = RedrawPreviewAsync();   // a color preview is shown in gray or black and white at once
            }
        }
    }

    /// <summary>Black &amp; white has no paper color to remove.</summary>
    public bool CanWhitePaper => ColorMode != ColorMode.BlackWhite;

    /// <summary>Black &amp; white has no levels to stretch.</summary>
    public bool CanEnhance => ColorMode != ColorMode.BlackWhite;

    public OutputFormat Format
    {
        get => _settings.Format;
        set
        {
            if (!SetSetting(_settings.Format, value, v => _settings.Format = v))
                return;
            if (value != OutputFormat.Pdf)
                _imageFormat = value;
            OnPropertyChanged(nameof(IsPdf));
            OnPropertyChanged(nameof(IsImageFormat));
            OnPropertyChanged(nameof(IsPng));
            OnPropertyChanged(nameof(CanAppendLastPdf));
            AppendLastPdfCommand.RaiseCanExecuteChanged();
            Session.HideCard();
            HideDocumentHint();
            _ = RedrawPreviewAsync();
        }
    }

    /// <summary>The scan looks like a document while an image format is chosen.</summary>
    public bool HasDocumentHint => _hasDocumentHint;

    private enum HintKind
    {
        /// <summary>A sheet of text scanned into an image: PDF is offered.</summary>
        Document,
        /// <summary>Stickers: cutting them along their outline is offered.</summary>
        Stickers,
        /// <summary>Photos scanned into a PDF: an image format is offered.</summary>
        Photos,
    }

    private HintKind _hint;
    private bool _stickersHintUsed;

    private string ImageFormatName => Formats.First(f => f.Value == _imageFormat).Label;

    public string DocumentHintTitle => _hint switch
    {
        HintKind.Stickers => Strings.LooksLikeStickers,
        HintKind.Photos => Strings.LooksLikePhotos,
        _ => Strings.LooksLikeDocument,
    };

    /// <summary>"Scan to PDF" after a preview, "Redo as PDF" when the scan is already saved; likewise for the others.</summary>
    public string DocumentHintAction => _hint switch
    {
        HintKind.Stickers => _hintFrame is null ? Strings.ScanAsStickers : Strings.RedoAsStickers,
        HintKind.Photos => string.Format(_hintFrame is null ? Strings.ScanAsImagesFormat : Strings.RedoAsImagesFormat, ImageFormatName),
        _ => _hintFrame is null ? Strings.ScanToPdf : Strings.RedoAsPdf,
    };

    /// <summary>What happens: the scan is made in the other format, or what is saved is redone without scanning again.</summary>
    public string DocumentHintText => _hint switch
    {
        HintKind.Stickers => _hintFrame is null
            ? Strings.StickersHintDetail
            : string.Format(Strings.StickersHintSavedFormat, Results.Count),
        HintKind.Photos => string.Format(_hintFrame is null ? Strings.PhotosHintDetailFormat : Strings.PhotosHintSavedFormat,
            ImageFormatName),
        _ => _hintFrame is null
            ? Strings.DocumentHintDetail
            : string.Format(Strings.DocumentHintSavedFormat, Results.Count > 0 ? Results[0].FileName : ""),
    };

    /// <summary>Whether to look for stickers on the next scan: not in the sticker mode already, and once per run.</summary>
    private bool WantStickersGuess => ProcessingOn && IsImageFormat && !(Stickers && IsPng) && !_stickersHintUsed;

    public RelayCommand DocumentHintCommand { get; private set; } = null!;
    public RelayCommand DismissDocumentHintCommand { get; private set; } = null!;

    /// <summary>Whether to look at the content of the next scan (image formats, until the hint was shown once).</summary>
    private bool WantContentGuess => ProcessingOn && IsImageFormat && !_documentHintUsed;

    /// <summary>
    /// Whether to look for photos: scanning into a new PDF (not adding to a saved one), before its first
    /// page, until the hint was shown once.
    /// </summary>
    private bool WantPhotosGuess => ProcessingOn && IsPdf && !_photosHintUsed && !Session.HasPages && Session.TargetPath is null;

    private void ShowStickersHint(ScannedFrame? savedFrame, int rotation)
    {
        _stickersHintUsed = true;
        ShowHint(savedFrame, rotation, HintKind.Stickers);
    }

    private void ShowDocumentHint(ScannedFrame? savedFrame, int rotation)
    {
        _documentHintUsed = true;
        ShowHint(savedFrame, rotation, HintKind.Document);
    }

    /// <summary>After a preview, or for the first PDF page just scanned (<paramref name="pageThumb"/>: its card waits).</summary>
    private void ShowPhotosHint(ScannedFrame? savedFrame, int rotation, BitmapSource? pageThumb)
    {
        _photosHintUsed = true;
        _hintPageThumb = pageThumb;
        ShowHint(savedFrame, rotation, HintKind.Photos);
    }

    private void ShowHint(ScannedFrame? savedFrame, int rotation, HintKind kind)
    {
        _hint = kind;
        _hasDocumentHint = true;
        _hintFrame = savedFrame;
        _hintRotation = rotation;
        OnPropertyChanged(nameof(HasDocumentHint));
        OnPropertyChanged(nameof(DocumentHintTitle));
        OnPropertyChanged(nameof(DocumentHintAction));
        OnPropertyChanged(nameof(DocumentHintText));
        DocumentHintCommand.RaiseCanExecuteChanged();
    }

    private void HideDocumentHint()
    {
        if (!_hasDocumentHint)
            return;
        _hasDocumentHint = false;
        _hintFrame = null;
        _hintPageThumb = null;
        OnPropertyChanged(nameof(HasDocumentHint));
        DocumentHintCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// Switches to PDF and goes on as a PDF session: after a preview the sheet is scanned as page 1;
    /// when the scan was already saved as an image, that file is removed and the same scan becomes
    /// page 1. Either way the page card follows, with the countdown to the next page.
    /// </summary>
    private async Task AcceptDocumentHintAsync()
    {
        if (_hint == HintKind.Stickers)
        {
            await AcceptStickersHintAsync();
            return;
        }

        if (_hint == HintKind.Photos)
        {
            await AcceptPhotosHintAsync();
            return;
        }

        ScannedFrame? frame = _hintFrame;
        int rotation = _hintRotation;
        string[] saved = Results.Select(r => r.Path).ToArray();
        Format = OutputFormat.Pdf;   // also hides the hint
        if (frame is null)
        {
            if (CanScan())
                await ScanAsync(preview: false);
            return;
        }

        BeginBusy(Strings.ProcessingBusy);
        try
        {
            bool deskew = DoDeskew, orient = DoDeskew, white = DoWhitePaper, enhance = DoEnhance;
            (PdfPage page, BitmapSource thumb, BitmapSource full) = await Task.Run(() =>
            {
                PdfPage p = PdfPages.Make(frame, rotation, deskew, orient, null, allowBlank: true, whitePaper: white, enhance: enhance).Page!;
                return (p, LoadBitmap(p.ThumbnailBmp), LoadBitmap(PdfPages.PreviewBmp(p)));
            });

            foreach (string path in saved)
            {
                File.Delete(path);
                Descriptions.Set(path, null);
            }

            if (saved.Contains(_lastSavedFile))
                _lastSavedFile = null;
            ClearResults();

            int number = Session.NextNumber;
            Session.Put(page, thumb);
            ReadText(page);
            PreviewImage = full;
            Status = Session.Summary;
            Session.ShowPageCard(number, thumb, _settings.AutoContinueSeconds);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Strings.SaveFailed + " " + e.Message;
        }
        finally
        {
            EndBusy();
        }
    }

    /// <summary>
    /// Switches to stickers (PNG, cut along the outline). After a preview, the preview shows their outlines
    /// (the scan is the user's next step); when the scan was already saved, those files are replaced by the
    /// stickers cut from the same scan.
    /// </summary>
    private async Task AcceptStickersHintAsync()
    {
        bool saved = _hintFrame is not null;
        HideDocumentHint();
        Format = OutputFormat.Png;
        if (!Stickers)
            Stickers = true;   // redraws the preview with the outlines, or redoes the saved scan
        else if (saved)
            await RedoLastScanAsync();
    }

    /// <summary>
    /// "Stickers" switched after a scan was saved as pictures: those files are made again from the same
    /// scan, cut along the outlines or not (the switch is mostly used after looking at the result).
    /// </summary>
    private async Task RedoLastScanAsync()
    {
        if (IsBusy || !IsPng || _lastScan is not { } last || Results.Count == 0)
            return;
        await RedoSavedAsync(last.Frame, last.Options with
        {
            Date = DateTime.Now,
            Format = Format,
            Processing = EffectiveProcessing(),
            Frames = null,
            GuessContent = false,
            GuessStickers = false,
        });
    }

    /// <summary>The files of the last scan are removed and the scan is saved again with <paramref name="options"/>.</summary>
    private async Task RedoSavedAsync(ScannedFrame frame, SaveOptions options)
    {
        string[] saved = Results.Select(r => r.Path).ToArray();
        BeginBusy(Strings.ProcessingBusy);
        try
        {
            foreach (string path in saved)
            {
                File.Delete(path);
                Descriptions.Set(path, null);
            }

            if (saved.Contains(_lastSavedFile))
                _lastSavedFile = null;
            ClearResults();
            await SaveScanAsync(frame, options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Strings.SaveFailed + " " + e.Message;
        }
        finally
        {
            EndBusy();
        }
    }

    /// <summary>Not now: the first PDF page a photos hint stood for goes on as usual, with its page card.</summary>
    private void DismissDocumentHint()
    {
        BitmapSource? pageThumb = _hint == HintKind.Photos && _hintFrame is not null ? _hintPageThumb : null;
        HideDocumentHint();
        if (pageThumb is not null && Session.HasPages)
            Session.ShowPageCard(1, pageThumb, _settings.AutoContinueSeconds);
    }

    /// <summary>
    /// Switches to the image format: after a preview, the preview shows the photo frames (the scan is the
    /// user's next step); when the first PDF page was already scanned, it is dropped and the same scan is
    /// saved as pictures, one file per photo.
    /// </summary>
    private async Task AcceptPhotosHintAsync()
    {
        ScannedFrame? frame = _hintFrame;
        int rotation = _hintRotation;
        HideDocumentHint();
        Session.Clear();
        Format = _imageFormat;   // redraws the preview with the photo frames
        if (frame is null)
            return;

        BeginBusy(Strings.ProcessingBusy);
        try
        {
            SaveOptions options = new(RootFolder, DateTime.Now, Format, _settings.JpegQuality, rotation, EffectiveProcessing());
            await SaveScanAsync(frame, options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Strings.SaveFailed + " " + e.Message;
        }
        finally
        {
            EndBusy();
        }
    }

    /// <summary>Scanning into a PDF: whole pages, collected into one file.</summary>
    public bool IsPdf => Format == OutputFormat.Pdf;

    /// <summary>Splitting and cropping apply to pictures; a PDF keeps whole pages.</summary>
    public bool IsImageFormat => !IsPdf;

    /// <summary>The format cannot change while PDF pages wait to be saved.</summary>
    public bool IsFormatSelectable => !Session.HasPages && !IsBusy;

    /// <summary>The PDF being scanned.</summary>
    public PdfSession Session { get; } = new();

    public RelayCommand SavePdfCommand { get; private set; } = null!;

    /// <summary>The last scan was blank and was not saved; it can still be saved.</summary>
    public bool HasBlank => _blankFrame is not null;

    public RelayCommand SaveAnywayCommand { get; private set; } = null!;

    /// <summary>The last saved PDF can be reopened to add pages (only while no other PDF is being scanned).</summary>
    public bool CanAppendLastPdf => _lastPdf is not null && !Session.HasPages && IsPdf;

    public string AppendLastPdfText => _lastPdf is { } last ? string.Format(Strings.AppendLastPdfFormat, Path.GetFileName(last.Path)) : "";

    public RelayCommand AppendLastPdfCommand { get; private set; } = null!;

    private Uri? _reviewPage;
    private RatePrompt? _ratePrompt;
    private bool _hasRateCard;
    private RelayCommand? _rateCommand, _closeRateCardCommand;

    /// <summary>
    /// The Store page for a rating (the Store version only). Once, in the fifth run in which something was
    /// saved, a card asks for a rating and opens it. Null in every other build: no card.
    /// </summary>
    public Uri? ReviewPage
    {
        get => _reviewPage;
        set
        {
            _reviewPage = value;
            _ratePrompt = value is null ? null : new RatePrompt(_settings);
        }
    }

    /// <summary>The card "rate the program" is shown.</summary>
    public bool HasRateCard => _hasRateCard;

    public RelayCommand RateCommand => _rateCommand ??= new RelayCommand(() =>
    {
        SetRateCard(false);
        try
        {
            if (_reviewPage is { } page)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    });

    public RelayCommand CloseRateCardCommand => _closeRateCardCommand ??= new RelayCommand(() => SetRateCard(false));

    /// <summary>
    /// Something was saved: counts the run and, when the time has come and no other card is up, asks once.
    /// The question is remembered as asked as soon as it is shown.
    /// </summary>
    private void NoteSaved()
    {
        if (_ratePrompt is not { } prompt)
            return;
        if (!prompt.NoteSaved())
        {
            ScheduleSave();
            return;
        }
        if (_hasRateCard || HasDocumentHint || HasInUseCard || HasReleaseRequest || Session.HasPages)
        {
            ScheduleSave();
            return;
        }
        prompt.MarkAsked();
        SaveNow();
        SetRateCard(true);
    }

    private void SetRateCard(bool shown)
    {
        _hasRateCard = shown;
        OnPropertyChanged(nameof(HasRateCard));
    }

    private Uri? _buyPage;

    /// <summary>
    /// A trial copy from the Microsoft Store: the scans get a TRIAL mark and the status line offers the full
    /// version on this page. Null in every other build.
    /// </summary>
    public Uri? BuyPage
    {
        get => _buyPage;
        set
        {
            _buyPage = value;
            OnPropertyChanged(nameof(IsTrial));
            OnPropertyChanged(nameof(ShowsTrialMark));
        }
    }

    public bool IsTrial => _buyPage is not null;

    /// <summary>The TRIAL mark over a scan shown in the preview pane.</summary>
    public bool ShowsTrialMark => IsTrial && HasPreview;

    public RelayCommand BuyCommand => _buyCommand ??= new RelayCommand(() =>
    {
        try
        {
            if (_buyPage is { } page)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    });

    private RelayCommand? _buyCommand;
    public RelayCommand DiscardPdfCommand { get; private set; } = null!;

    /// <summary>
    /// The scan as the scanner gave it when off (see <see cref="AppSettings.Processing"/>): applied at once
    /// to the preview, the PDF pages so far or the last scan saved, like the switches it stands for.
    /// </summary>
    public bool ProcessingOn
    {
        get => _settings.Processing;
        set
        {
            if (!SetSetting(_settings.Processing, value, v => _settings.Processing = v))
                return;
            if (_previewFrame is not null)
                _ = RedrawPreviewAsync();
            else if (IsPdf || Session.HasPages)
                _ = ApplyProcessingAsync();
            else
                _ = RedoLastImagesAsync();
        }
    }

    /// <summary>The files of the last scan made again with the switches as they are now.</summary>
    private async Task RedoLastImagesAsync()
    {
        if (IsBusy || _lastScan is not { } last || Results.Count == 0)
            return;
        await RedoSavedAsync(last.Frame, last.Options with
        {
            Date = DateTime.Now,
            Processing = EffectiveProcessing(),
            Frames = null,
            GuessContent = false,
            GuessStickers = false,
        });
    }

    public bool AutoCrop
    {
        get => _settings.AutoCrop;
        set
        {
            if (SetSetting(_settings.AutoCrop, value, v => _settings.AutoCrop = v))
                _ = RedrawPreviewAsync();
        }
    }

    public bool SplitPhotos
    {
        get => _settings.SplitPhotos;
        set
        {
            if (SetSetting(_settings.SplitPhotos, value, v => _settings.SplitPhotos = v))
                _ = RedrawPreviewAsync();
        }
    }

    /// <summary>
    /// Paper of any color made white on documents and PDF pages, kept between runs (photos are recognized
    /// and left alone, so it may stay on).
    /// </summary>
    public bool WhitePaper
    {
        get => _settings.WhitePaper;
        set
        {
            if (!SetSetting(_settings.WhitePaper, value, v => _settings.WhitePaper = v))
                return;
            _ = RedrawPreviewAsync();
            _ = ApplyProcessingAsync();
        }
    }

    /// <summary>Auto contrast on everything saved, kept between runs; applied right away like Remove paper color.</summary>
    public bool Enhance
    {
        get => _settings.Enhance;
        set
        {
            if (!SetSetting(_settings.Enhance, value, v => _settings.Enhance = v))
                return;
            _ = RedrawPreviewAsync();
            _ = ApplyProcessingAsync();
        }
    }

    /// <summary>The last scan saved as image files, kept to redo them when "remove paper color" is switched.</summary>
    private (ScannedFrame Frame, SaveOptions Options)? _lastScan;

    /// <summary>
    /// "Remove paper color" and "Enhance" work on what is on screen right away: the PDF pages scanned so
    /// far, or the files of the last scan (made again from that scan, without scanning again).
    /// </summary>
    private async Task ApplyProcessingAsync()
    {
        // A preview on screen is what the switch is about (it is redrawn); the file saved before stays.
        if (IsBusy || _previewFrame is not null)
            return;
        bool whitePaper = DoWhitePaper, enhance = DoEnhance;
        if (Session.HasPages)
        {
            await Session.SetProcessingAsync(whitePaper, enhance);
            return;
        }

        // The PDF just saved: its pages are made again and the file is written over (the option was
        // often switched only after looking at the result).
        if (_lastPdf is { } pdf && _lastSavedFile == pdf.Path && File.Exists(pdf.Path))
        {
            await RedoLastPdfAsync(pdf.Path, pdf.Pages, pdf.Started, whitePaper, enhance);
            return;
        }

        if (_lastScan is not { } last || Results.Count == 0)
            return;
        await RedoSavedAsync(last.Frame, last.Options with
        {
            Date = DateTime.Now,
            Processing = last.Options.Processing with { WhitePaper = whitePaper, Enhance = enhance },
            GuessContent = false,
            GuessStickers = false,
        });
    }

    private async Task RedoLastPdfAsync(string path, PdfPage[] pages, DateTime started, bool whitePaper, bool enhance)
    {
        BeginBusy(Strings.ProcessingBusy);
        try
        {
            int quality = _settings.JpegQuality;
            string? title = Descriptions.Get(path);
            // Pages redrawn by the online service have no paper to give back: ours are made again instead,
            // and with the paper white again the redrawn ones come back (they are kept, not asked for again).
            bool restored = _restoredPdf is { } r && r.Path == path;
            PdfPage[] source = restored ? _restoredPdf!.Value.Ours : pages;
            (PdfPage[] redone, BitmapSource view) = await Task.Run(() =>
            {
                PdfPage[] p = source.Select(page => PdfPages.With(page, whitePaper, enhance)).ToArray();
                if (restored)
                    _restoredPdf = _restoredPdf!.Value with { Ours = p.Select((page, i) => whitePaper ? page : source[i]).ToArray() };
                if (restored && whitePaper && _useRestored)
                    p = _restoredPdf!.Value.Restored;
                PdfPages.SaveTo(p, path, quality, null, title);
                return (p, LoadBitmap(PdfPages.PreviewBmp(p[^1])));
            });
            _lastPdf = (path, redone, started);
            OnPropertyChanged(nameof(HasRestored));
            OnPropertyChanged(nameof(ShowsRestoreBadge));
            PreviewImage = view;
            Status = string.Format(Strings.PdfSavedFormat, Path.GetFileName(path), redone.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Strings.SaveFailed + " " + e.Message;
        }
        finally
        {
            EndBusy();
        }
    }

    /// <summary>Only PNG keeps the transparency around a sticker.</summary>
    public bool IsPng => Format == OutputFormat.Png;

    private bool _stickers;

    /// <summary>
    /// Cut pictures along their outline with a white border (PNG). Off at every start: left on, it would
    /// cut the next drawing or card along its outline too.
    /// </summary>
    public bool Stickers
    {
        get => _stickers;
        set
        {
            if (!Set(ref _stickers, value))
                return;
            if (_previewFrame is not null)
                _ = RedrawPreviewAsync();
            else
                _ = RedoLastScanAsync();
        }
    }

    public bool Deskew
    {
        get => _settings.Deskew;
        set
        {
            if (SetSetting(_settings.Deskew, value, v => _settings.Deskew = v))
                _ = RedrawPreviewAsync();
        }
    }

    public string RootFolder
    {
        get => _settings.RootFolder;
        set => SetSetting(_settings.RootFolder, value, v => _settings.RootFolder = v);
    }

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                OnPropertyChanged(nameof(CanEditFrames));
                RaiseCommands();
            }
        }
    }

    public bool IsIdle => !IsBusy;

    public BitmapSource? PreviewImage
    {
        get => _previewImage;
        private set
        {
            if (Set(ref _previewImage, value))
                OnPropertyChanged(nameof(HasPreview));
                OnPropertyChanged(nameof(ShowsTrialMark));
        }
    }

    public bool HasPreview => PreviewImage is not null;

    /// <summary>Called once the window is visible: device enumeration never delays the first paint.</summary>
    public async Task RefreshDevicesAsync()
    {
        if (_isSearching)
            return;
        _isSearching = true;
        RaiseCommands();
        DeviceStatus = Strings.SearchingDevices;
        try
        {
            // Backends answer at different speeds (USB at once, the network after a broadcast round):
            // show each one's devices as soon as they arrive.
            string? wanted = _device?.Id ?? _settings.DeviceId;
            Devices.Clear();
            List<string> errors = [];
            List<Task<IReadOnlyList<ScannerDevice>>> pending = _backends.Select(b => b.GetDevicesAsync()).ToList();
            while (pending.Count > 0)
            {
                Task<IReadOnlyList<ScannerDevice>> done = await Task.WhenAny(pending);
                pending.Remove(done);
                try
                {
                    foreach (ScannerDevice d in await done)
                        Devices.Add(d);
                }
                catch (ScannerException e)
                {
                    errors.Add(e.Message);
                }

                if (Device is null || (Device.Id != wanted && Devices.Any(d => d.Id == wanted)))
                    Device = Devices.FirstOrDefault(d => d.Id == wanted) ?? Devices.FirstOrDefault();
            }

            DeviceStatus = Devices.Count == 0
                ? (errors.Count > 0 ? errors[0] : Strings.NoDevices)
                : "";
        }
        finally
        {
            _isSearching = false;
            RaiseCommands();
        }

        if (_startRequest is bool preview)
        {
            _startRequest = null;
            if (CanScan())
                _ = ScanAsync(preview);
        }
    }

    /// <summary>
    /// A scan or a preview asked for from outside (<c>/scan</c>, <c>/preview</c>): made at once when a
    /// scanner is chosen and nothing is under way, or as soon as the scanners have been looked for.
    /// Asked while a scan is under way, it is let go: the scan asked for is already being made.
    /// </summary>
    public void RequestStart(bool preview)
    {
        if (_isSearching || Device is null)
            _startRequest = preview;
        else if (CanScan())
            _ = ScanAsync(preview);
    }

    /// <summary>Stores the window placement and writes settings immediately (on close).</summary>
    public void SaveNow(WindowPlacement? placement = null)
    {
        _saveTimer.Stop();
        if (placement is not null)
            _settings.Window = placement;
        try
        {
            _store.Save(_settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = e.Message;
        }
    }

    private async Task LoadCapabilitiesAsync(ScannerDevice device)
    {
        try
        {
            ScanCapabilities caps = await BackendOf(device).GetCapabilitiesAsync(device.Id);
            if (!ReferenceEquals(device, _device))
                return;

            // Replacing a list makes its ComboBox drop the selection; restore the stored values after.
            ScanSource source = Source;
            int dpi = Dpi;
            ColorMode colorMode = ColorMode;

            Sources = AllSources.Where(o => caps.Sources.Contains(o.Value)).ToArray();
            DpiValues = caps.Resolutions;
            ColorModes = AllColorModes.Where(o => caps.ColorModes.Contains(o.Value)).ToArray();

            Source = caps.Sources.Contains(source) ? source : caps.Sources.FirstOrDefault();
            Dpi = caps.Resolutions.Contains(dpi) ? dpi : Nearest(caps.Resolutions, dpi);
            ColorMode = caps.ColorModes.Contains(colorMode) ? colorMode : caps.ColorModes.FirstOrDefault();
            OnPropertyChanged(nameof(Source));
            OnPropertyChanged(nameof(Dpi));
            OnPropertyChanged(nameof(ColorMode));
        }
        catch (ScannerException e)
        {
            DeviceStatus = ErrorText(e);
        }
    }

    private bool CanScan() => Device is not null && !IsBusy;

    private async Task ScanAsync(bool preview, bool automatic = false)
    {
        if (Device is not { } device)
            return;
        SetBlank(null, null, 0);
        HideDocumentHint();

        if (!preview && IsPdf)
        {
            await ScanPdfPageAsync(device, automatic);
            return;
        }

        ScanRequest request = new(preview ? PreviewDpi : Dpi, ColorMode, Source);
        PipelineOptions processing = EffectiveProcessing();
        // Frames adjusted on the preview are cut from the full scan; the paper must not have moved.
        IReadOnlyList<CutFrame>? frames = !preview && _framesEdited && _previewFrame is not null
            ? PreviewFrames.Select(f => f.ToCutFrame()).ToList()
            : null;
        SaveOptions options = new(RootFolder, DateTime.Now, Format,
            _settings.JpegQuality, Rotation, processing, frames, GuessContent: WantContentGuess, GuessStickers: WantStickersGuess);

        BeginBusy(preview ? Strings.Previewing : Strings.Scanning);
        CancellationToken cancel = BeginCancellable();
        try
        {
            ScannedFrame frame;
            BeginScanHere(device);
            try
            {
                frame = await BackendOf(device).ScanAsync(device.Id, request, cancel).WaitAsync(cancel);
            }
            finally
            {
                EndScanHere(device);
            }

            BeginBusy(Strings.ProcessingBusy);
            KeepFrame(frame, preview);

            // A frame from another computer comes with the rotation configured there for its scanner.
            if (frame.DeviceRotation is int remoteRotation)
                options = options with { Rotation = remoteRotation };

            if (preview)
            {
                Session.HideCard();

                // Kept, so that changing a processing option redraws the preview without scanning again.
                _previewFrame = frame;
                ForgetRestored();   // the badge belonged to the PDF saved before
                _previewRotation = options.Rotation;
                ClearResults();
                await ShowPreviewAsync(frame, options.Rotation, options.Processing, ++_previewVersion, cancel: cancel);
                Status = Strings.PreviewReady;
            }
            else
            {
                _previewFrame = null;
                _framesEdited = false;
                PreviewFrames.Clear();
                OnPropertyChanged(nameof(CanEditFrames));
                ForgetRestored();   // the badge belonged to the PDF saved before
                await SaveScanAsync(frame, options, cancel);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Status = Strings.Cancelled;
        }
        catch (ScannerException e)
        {
            Status = ErrorText(e);
            if (e.Error == ScannerError.InUse)
                SetInUseCard(device);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Strings.SaveFailed + " " + e.Message;
        }
        finally
        {
            EndBusy();
        }
    }

    /// <summary>Saves a scan as files and shows them; offers PDF or stickers when the content suggests it.</summary>
    /// <param name="cancel">Esc: nothing is saved (files written meanwhile are removed when the work is done).</param>
    private async Task SaveScanAsync(ScannedFrame frame, SaveOptions options, CancellationToken cancel = default)
    {
        Task<SaveResult> saving = Task.Run(() => ScanSaver.Save(frame, options));
        SaveResult result;
        try
        {
            result = await saving.WaitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            _ = saving.ContinueWith(t =>
            {
                foreach (string path in t.Result.Files)
                    File.Delete(path);
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            throw;
        }

        _lastScan = result.Files.Count > 0 ? (frame, options) : null;
        PreviewImage = await Task.Run(() => LoadBitmap(result.PreviewBmp));
        if (result.Files.Count == 0)
        {
            ClearResults();
            SetBlank(frame, options, options.Rotation);
            Status = Strings.BlankNotSaved;
            return;
        }

        await ShowResultsAsync(result, options);
        _lastSavedFile = result.Files[^1];
        string files = result.Files.Count <= 3
            ? string.Join(", ", result.Files.Select(Path.GetFileName))
            : $"{Path.GetFileName(result.Files[0])} … {Path.GetFileName(result.Files[^1])}";
        string found = result.Kind == PageKind.Photos ? string.Format(Strings.PhotosFoundFormat, result.Files.Count) + " " : "";
        Status = found + string.Format(Strings.SavedFormat, files, _busyClock.Elapsed.TotalSeconds);
        if (result.Content == ContentKind.Document && result.Files.Count == 1 && WantContentGuess)
            ShowDocumentHint(frame, options.Rotation);
        else if (result.Stickers && WantStickersGuess)
            ShowStickersHint(frame, options.Rotation);
        NoteSaved();
    }

    private static BitmapSource LoadBitmap(byte[] bmp) => ResultItem.LoadBitmap(bmp);

    /// <summary>The processing switches as they apply to the chosen format: a PDF is never split or cropped.</summary>
    private PipelineOptions EffectiveProcessing() =>
        !ProcessingOn ? PipelineOptions.None
        : IsPdf ? new PipelineOptions(false, false, Deskew, Deskew, WhitePaper: DoWhitePaper, Enhance: DoEnhance)
        : new PipelineOptions(AutoCrop, SplitPhotos, Deskew, Deskew, Stickers: Stickers && IsPng, WhitePaper: DoWhitePaper,
            Receipts: _settings.DetectReceipts, Enhance: DoEnhance);

    // The switches as they act now: nothing while processing is off.
    private bool DoDeskew => ProcessingOn && Deskew;
    private bool DoWhitePaper => ProcessingOn && WhitePaper && CanWhitePaper;
    private bool DoEnhance => ProcessingOn && Enhance && CanEnhance;

    /// <summary>
    /// Scans one PDF page (or the replacement of a page). An automatic scan that finds the same sheet as
    /// the previous page, or an empty glass, is thrown away and stops the automatic sequence.
    /// </summary>
    private async Task ScanPdfPageAsync(ScannerDevice device, bool automatic)
    {
        Session.HideCard();
        BeginBusy(Strings.Scanning);
        CancellationToken cancel = BeginCancellable();
        Session.IsBusy = true;
        try
        {
            ScannedFrame frame;
            BeginScanHere(device);
            try
            {
                frame = await BackendOf(device).ScanAsync(device.Id, new ScanRequest(Dpi, ColorMode, Source), cancel).WaitAsync(cancel);
            }
            finally
            {
                EndScanHere(device);
            }

            BeginBusy(Strings.ProcessingBusy);
            int rotation = frame.DeviceRotation ?? Rotation;
            PdfPage? previous = automatic && !Session.HasReplaceTarget ? Session.LastPage : null;
            bool deskew = DoDeskew, orient = DoDeskew, white = DoWhitePaper, enhance = DoEnhance, guessPhotos = WantPhotosGuess;
            (PdfPage? page, PageCheck check, BitmapSource? thumb, BitmapSource? full, bool photos) = await Task.Run(() =>
            {
                (PdfPage? p, PageCheck c) = PdfPages.Make(frame, rotation, deskew, orient, previous, whitePaper: white, enhance: enhance);
                return p is null
                    ? (p, c, (BitmapSource?)null, (BitmapSource?)null, false)
                    : (p, c, LoadBitmap(p.ThumbnailBmp), LoadBitmap(PdfPages.PreviewBmp(p)),
                        guessPhotos && ScanSaver.LooksLikePhotos(frame, rotation));
            }).WaitAsync(cancel);

            _previewFrame = null;
            PreviewFrames.Clear();
            OnPropertyChanged(nameof(CanEditFrames));
            if (page is null)
            {
                if (check == PageCheck.Empty)
                {
                    SetBlank(frame, null, rotation);
                    Status = Strings.BlankNotSaved;
                }
                else
                {
                    Status = Strings.PageUnchanged;
                    Session.ShowUnchangedCard();
                }

                return;
            }

            int number = Session.NextNumber;
            bool replaced = Session.Put(page, thumb!);
            ReadText(page);
            PreviewImage = full;
            ClearResults();
            Status = Session.Summary;
            if (photos && number == 1 && !replaced)
                ShowPhotosHint(frame, rotation, thumb);   // its page card (and countdown) waits for the answer
            else if (!replaced)
                Session.ShowPageCard(number, thumb!, _settings.AutoContinueSeconds);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // The pages scanned so far stay; the next one is scanned when asked.
            Status = Session.HasPages ? Strings.Cancelled + " " + Session.Summary : Strings.Cancelled;
        }
        catch (ScannerException e)
        {
            Status = ErrorText(e);
            if (e.Error == ScannerError.InUse)
                SetInUseCard(device);
        }
        finally
        {
            Session.IsBusy = false;
            EndBusy();
        }
    }

    /// <summary>Writes the collected pages as one PDF into the day folder of the first page.</summary>
    public async Task<bool> SavePdfAsync()
    {
        if (!Session.HasPages)
            return true;
        Session.HideCard();
        BeginBusy(Strings.ProcessingBusy);
        Session.IsBusy = true;
        try
        {
            PdfPage[] pages = Session.Pages.Select(p => p.Page).ToArray();
            if (Deskew)
            {
                // Pages are read to tell which way up they are (usually done already, while the next
                // pages were scanned); one still upside down that was not turned in the strip yet is turned now.
                PageText?[] read = await Task.WhenAll(pages.Select(p => _texts.Get(p, TextLanguage)));
                for (int i = 0; i < pages.Length; i++)
                {
                    if (read[i] is { Turn: not 0 } r)
                    {
                        PdfPage source = pages[i];
                        pages[i] = await Task.Run(() => PdfPages.Rotate(source, r.Turn));
                    }
                }
            }

            string root = RootFolder;
            DateTime date = Session.Started;
            string? target = Session.TargetPath;
            string path = target ?? "";
            if (target is null)
                path = await Task.Run(() => PdfPages.Save(pages, root, date, _settings.JpegQuality));
            else
                await Task.Run(() => PdfPages.SaveTo(pages, target, _settings.JpegQuality));
            _lastSavedFile = path;
            _lastPdf = (path, pages, date);
            ForgetRestored();
            if (_settings.AssistKey is not null)
                _ = AfterPdfSavedAsync(path, pages, date);
            Session.Clear();
            OnPropertyChanged(nameof(CanAppendLastPdf));
            OnPropertyChanged(nameof(AppendLastPdfText));
            Status = string.Format(Strings.PdfSavedFormat, Path.GetFileName(path), pages.Length);
            NoteSaved();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Strings.SaveFailed + " " + e.Message;
            return false;
        }
        finally
        {
            Session.IsBusy = false;
            EndBusy();
        }
    }

    private void SetBlank(ScannedFrame? frame, SaveOptions? options, int rotation)
    {
        _blankFrame = frame;
        _blankOptions = options;
        _blankRotation = rotation;
        OnPropertyChanged(nameof(HasBlank));
        SaveAnywayCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Saves the last blank scan after all: as an image file, or as the next PDF page.</summary>
    private async Task SaveAnywayAsync()
    {
        if (_blankFrame is not { } frame)
            return;
        SaveOptions? options = _blankOptions;
        int rotation = _blankRotation;
        SetBlank(null, null, 0);
        BeginBusy(Strings.ProcessingBusy);
        try
        {
            if (options is null)
            {
                bool deskew = DoDeskew, orient = DoDeskew, white = DoWhitePaper, enhance = DoEnhance;
                (PdfPage page, BitmapSource thumb, BitmapSource full) = await Task.Run(() =>
                {
                    PdfPage p = PdfPages.Make(frame, rotation, deskew, orient, null, allowBlank: true, whitePaper: white, enhance: enhance).Page!;
                    return (p, LoadBitmap(p.ThumbnailBmp), LoadBitmap(PdfPages.PreviewBmp(p)));
                });
                Session.Put(page, thumb);
                ReadText(page);
                PreviewImage = full;
                Status = Session.Summary;
            }
            else
            {
                SaveResult result = await Task.Run(() => ScanSaver.Save(frame, options with { SaveBlank = true }));
                PreviewImage = await Task.Run(() => LoadBitmap(result.PreviewBmp));
                await ShowResultsAsync(result, options);
                _lastSavedFile = result.Files[^1];
                Status = string.Format(Strings.SavedFormat, string.Join(", ", result.Files.Select(Path.GetFileName)), _busyClock.Elapsed.TotalSeconds);
                NoteSaved();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Strings.SaveFailed + " " + e.Message;
        }
        finally
        {
            EndBusy();
        }
    }

    /// <summary>Puts the pages of the last saved PDF back into the strip; saving then overwrites that file.</summary>
    private async Task AppendLastPdfAsync()
    {
        if (_lastPdf is not { } last)
            return;
        List<(PdfPage, BitmapSource)> pages = await Task.Run(() =>
            last.Pages.Select(p => (p, LoadBitmap(p.ThumbnailBmp))).ToList());
        Session.Restore(pages, last.Path, last.Started);
        ForgetRestored();
        if (pages.Count > 0)
            PreviewImage = pages[^1].Item2;
        Status = Session.Summary;
        OnPropertyChanged(nameof(CanAppendLastPdf));
    }

    private void DiscardPdf()
    {
        Session.Clear();
        PreviewImage = null;
        Status = Strings.Ready;
    }

    /// <summary>Re-runs the processing of the cached preview frame with the current options.</summary>
    private async Task RedrawPreviewAsync()
    {
        if (_previewFrame is not { } frame || IsBusy)
            return;
        // The frames on screen were planned for the old options: a scan before the new ones are shown
        // plans its own, it does not cut along these.
        _framesEdited = false;
        await ShowPreviewAsync(frame, _previewRotation, EffectiveProcessing(), ++_previewVersion, ColorMode);
    }

    /// <summary>Shows the bed and the planned frames; a newer request wins over an older one.</summary>
    /// <param name="mode">The color mode to show the frame in (see <see cref="FrameCodec.AsMode"/>); null: as it came.</param>
    private async Task ShowPreviewAsync(ScannedFrame frame, int rotation, PipelineOptions processing, int version, ColorMode? mode = null,
        CancellationToken cancel = default)
    {
        bool guess = WantContentGuess, guessStickers = WantStickersGuess, guessPhotos = WantPhotosGuess;
        (BitmapSource image, PreviewResult result, bool photos) = await Task.Run(() =>
        {
            ScannedFrame shown = mode is { } m ? FrameCodec.AsMode(frame, m) : frame;
            PreviewResult r = ScanSaver.Preview(shown, rotation, processing, guess, guessStickers);
            return (LoadBitmap(r.PageBmp), r, guessPhotos && ScanSaver.LooksLikePhotos(shown, rotation));
        }).WaitAsync(cancel);
        if (version != _previewVersion || _previewFrame != frame)
            return;

        PreviewImage = image;
        OnPropertyChanged(nameof(CanEditFrames));
        PreviewFrames.Clear();
        foreach (CutFrame f in result.Frames)
            PreviewFrames.Add(new EditableFrame(f.Rect, f.Kind, outline: f.Outline));
        _framesEdited = false;
        if (result.Content == ContentKind.Document && WantContentGuess)
            ShowDocumentHint(null, rotation);
        else if (result.Stickers && WantStickersGuess)
            ShowStickersHint(null, rotation);
        else if (photos && WantPhotosGuess)
            ShowPhotosHint(null, rotation, null);
    }

    private async Task ShowResultsAsync(SaveResult result, SaveOptions options)
    {
        ClearResults();
        for (int i = 0; i < result.Files.Count; i++)
        {
            Leptonica.Pix image = result.Images[i];
            BitmapSource thumb = await Task.Run(() => LoadBitmap(ScanSaver.Thumbnail(image, ResultItem.ThumbnailSide)));
            ResultItem item = new(result.Files[i], image, thumb, options.Format, options.JpegQuality);
            item.Rotated += (it, full) =>
            {
                if (Results.Count == 1)
                    PreviewImage = full;
                Status = it.FileName + " ✓";
                Viewer.Changed(it);
            };
            item.ViewRequested += it => _ = Viewer.ShowAsync(it);
            item.Failed += (_, message) => Status = Strings.SaveFailed + " " + message;
            item.Deleted += it =>
            {
                int index = Results.IndexOf(it);
                Results.Remove(it);
                Viewer.Removed(it, index);
                OnPropertyChanged(nameof(HasResults));
                Status = it.FileName + " ✕";
            };
            Results.Add(item);
        }

        OnPropertyChanged(nameof(HasResults));
        // Stickers (cut out, with transparency) are kept as they came: no online service for them.
        // Receipts are read for their fields instead of being looked at as photos.
        int count = Math.Min(Results.Count, result.Images.Count);
        int[] receipts = WantReceiptFields ? Enumerable.Range(0, count).Where(result.IsReceipt).ToArray() : [];
        int[] photos = result.Kind is PageKind.Photo or PageKind.Photos && WantAssist
            ? Enumerable.Range(0, count).Where(i => result.Images[i].Spp != 4 && !result.IsReceipt(i)).ToArray()
            : [];
        int[] asked = [.. receipts, .. photos];
        if (asked.Length > 0)
        {
            Array.Sort(asked);
            _ = LookAtPhotosAsync(asked.Select(i => Results[i]).ToList(), asked.Select(i => result.Images[i]).ToList(),
                asked.Select(result.IsReceipt).ToList(), options.Date);
        }
    }

    /// <summary>A key is set and at least one use of it for photos is on.</summary>
    private bool WantAssist => _settings.AssistKey is not null && (_settings.AssistOrient || _settings.AssistDescribe);

    /// <summary>Receipts are found and a key is set: their fields are read, for descript.ion and receipts.csv.</summary>
    private bool WantReceiptFields => _settings.AssistKey is not null && _settings.DetectReceipts;

    /// <summary>
    /// After the photos are saved and shown, asks the online service about each one in turn and applies
    /// the answers as they come: the turn and the caption. A receipt is read instead: its fields make the
    /// caption and a row of receipts.csv next to it. A new scan stops what is left.
    /// </summary>
    private async Task LookAtPhotosAsync(IReadOnlyList<ResultItem> items, IReadOnlyList<Leptonica.Pix> images,
        IReadOnlyList<bool> receipts, DateTime scanned)
    {
        _assistRun?.Cancel();
        CancellationTokenSource run = new();
        _assistRun = run;
        bool orient = _settings.AssistOrient, describe = _settings.AssistDescribe;
        string language = Localization.Resolve(_settings.Language);
        foreach (ResultItem item in items)
            item.IsChecking = true;
        try
        {
            AssistClient client = await ConnectAssistAsync(run.Token);
            for (int i = 0; i < items.Count && i < images.Count; i++)
            {
                if (items[i].IsDeleted)
                    continue;
                Leptonica.Pix image = images[i];
                if (receipts[i])
                {
                    ReceiptFields? fields = await Task.Run(() => ReceiptAssist.ReadAsync(client, image, run.Token));
                    if (run.IsCancellationRequested)
                        return;
                    if (fields is not null)
                    {
                        await items[i].ApplyAssistAsync(null, fields.Caption());
                        string file = items[i].Path;
                        if (!await Task.Run(() => ReceiptLog.Append(file, fields, scanned)))
                            Status = Strings.ReceiptsCsvBusy;
                    }

                    items[i].IsChecking = false;
                    continue;
                }

                PhotoReport report = await Task.Run(() => PhotoAssist.LookAsync(client, image, orient, describe, language, run.Token));
                if (run.IsCancellationRequested)
                    return;
                await items[i].ApplyAssistAsync(report.Rotation, report.Description);
                items[i].IsChecking = false;
            }
        }
        catch (OperationCanceledException)
        {
            // A new scan started.
        }
        catch (AssistException e)
        {
            if (e.Failure is AssistFailure.BadKey or AssistFailure.UnknownKey or AssistFailure.NoModel)
                DropAssist();
            if (!run.IsCancellationRequested)
                Status = e.Failure switch
                {
                    AssistFailure.UnknownKey => Strings.AssistUnknownKey,
                    AssistFailure.BadKey => Strings.AssistBadKey,
                    AssistFailure.NoModel => Strings.AssistNoModel,
                    AssistFailure.Unavailable => Strings.AssistUnavailable,
                    _ => Strings.AssistBadAnswer,
                };
        }
        finally
        {
            foreach (ResultItem item in items)
                item.IsChecking = false;
            if (ReferenceEquals(_assistRun, run))
                _assistRun = null;
            run.Dispose();
        }
    }

    /// <summary>With an online service: pages with faint print redrawn sharp, then the description.</summary>
    private async Task AfterPdfSavedAsync(string path, PdfPage[] pages, DateTime started)
    {
        CancellationTokenSource run = new();
        _pdfAssistRun = run;
        try
        {
            if (pages.Any(p => p.HasFaintPrint))
                pages = await RestoreFaintAsync(path, pages, started, run.Token) ?? pages;
            if (_settings.AssistDescribe && !run.IsCancellationRequested)
                await DescribePdfAsync(path, pages, run.Token);
        }
        finally
        {
            if (ReferenceEquals(_pdfAssistRun, run))
                _pdfAssistRun = null;
            run.Dispose();
        }
    }

    /// <summary>The online service at work on the PDF just saved (faint pages, description); Esc stops it.</summary>
    private CancellationTokenSource? _pdfAssistRun;

    /// <summary>
    /// The last PDF with pages of faint print redrawn by the online service: its pages as made here and
    /// as redrawn (the same where nothing was), so that the choice can be switched without asking again.
    /// </summary>
    private (string Path, PdfPage[] Ours, PdfPage[] Restored, DateTime Started)? _restoredPdf;

    private bool _useRestored = true;

    /// <summary>The last PDF has pages redrawn by the online service: the choice between those and ours is shown.</summary>
    public bool HasRestored => _restoredPdf is { } r && _lastPdf is { } last && last.Path == r.Path && _settings.WhitePaper;

    /// <summary>The last PDF holds the pages redrawn by the online service (on) or the pages as made here (off).</summary>
    public bool UseRestored
    {
        get => _useRestored;
        set
        {
            if (Set(ref _useRestored, value))
                _ = WriteRestoredChoiceAsync();
        }
    }

    private bool _isRestoring;

    /// <summary>The online service is redrawing pages of the last PDF.</summary>
    public bool IsRestoring
    {
        get => _isRestoring;
        private set
        {
            if (Set(ref _isRestoring, value))
                OnPropertyChanged(nameof(ShowsRestoreBadge));
        }
    }

    public bool ShowsRestoreBadge => IsRestoring || HasRestored;

    private void ForgetRestored()
    {
        _restoredPdf = null;
        OnPropertyChanged(nameof(HasRestored));
        OnPropertyChanged(nameof(ShowsRestoreBadge));
    }

    private async Task WriteRestoredChoiceAsync()
    {
        if (_restoredPdf is not { } r || !HasRestored)
            return;
        PdfPage[] pages = _useRestored ? r.Restored : r.Ours;
        try
        {
            int quality = _settings.JpegQuality;
            await Task.Run(() => PdfPages.SaveTo(pages, r.Path, quality, null, Descriptions.Get(r.Path)));
            _lastPdf = (r.Path, pages, r.Started);
            if (_lastSavedFile == r.Path)
                PreviewImage = await Task.Run(() => LoadBitmap(PdfPages.PreviewBmp(pages[0])));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Strings.SaveFailed + " " + e.Message;
        }
    }

    /// <summary>
    /// Has the online service redraw the pages with faint print that the filters here did not make readable
    /// (see <see cref="FaintRestorer"/>), and writes the file again with them. The pages now in the file,
    /// or null when nothing was redrawn (no such service, an error, or the file was changed meanwhile).
    /// </summary>
    private async Task<PdfPage[]?> RestoreFaintAsync(string path, PdfPage[] pages, DateTime started, CancellationToken cancel)
    {
        string name = Path.GetFileName(path);
        try
        {
            AssistClient client = await ConnectAssistAsync(cancel);
            if (client.ImageModel is null)
                return null;
            Status = string.Format(Strings.FaintRestoringFormat, name);
            IsRestoring = true;
            string language = TextLanguage;
            PdfPage[] restored = [.. pages];
            int unsure = 0;
            bool any = false;
            try
            {
                for (int i = 0; i < pages.Length; i++)
                {
                    PdfPage page = pages[i];
                    if (page.HasFaintPrint
                        && await Task.Run(() => FaintRestorer.RestoreAsync(client, page, language, cancel)) is { } r)
                    {
                        restored[i] = r.Page;
                        unsure += r.Disputed;
                        any = true;
                    }
                }
            }
            finally
            {
                IsRestoring = false;
            }

            // Pages added or the file saved again meanwhile: that file is left as it is.
            if (!any || _lastPdf is not { } last || last.Path != path || !ReferenceEquals(last.Pages, pages))
            {
                if (Status == string.Format(Strings.FaintRestoringFormat, name))
                    Status = string.Format(Strings.PdfSavedFormat, name, pages.Length);
                return null;
            }

            _restoredPdf = (path, pages, restored, started);
            _useRestored = true;
            OnPropertyChanged(nameof(UseRestored));
            OnPropertyChanged(nameof(HasRestored));
            OnPropertyChanged(nameof(ShowsRestoreBadge));
            await WriteRestoredChoiceAsync();
            Status = string.Format(Strings.FaintRestoredFormat, name, unsure);
            return restored;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return null;   // the file stays as made here
        }
        catch (AssistException e)
        {
            AssistFailed(e);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            // A page the recognizer or the service could not take: the file stays as made here.
            Status = string.Format(Strings.PdfSavedFormat, name, pages.Length);
            return null;
        }
    }

    /// <summary>Shows why the online service did not answer; a key it does not take is dropped.</summary>
    private void AssistFailed(AssistException e)
    {
        if (e.Failure is AssistFailure.BadKey or AssistFailure.UnknownKey or AssistFailure.NoModel)
            DropAssist();
        Status = e.Failure switch
        {
            AssistFailure.UnknownKey => Strings.AssistUnknownKey,
            AssistFailure.BadKey => Strings.AssistBadKey,
            AssistFailure.NoModel => Strings.AssistNoModel,
            AssistFailure.Unavailable => Strings.AssistUnavailable,
            _ => Strings.AssistBadAnswer,
        };
    }

    /// <summary>
    /// After a PDF is saved, has the online service describe it from its first page, for finding it later:
    /// the line goes to descript.ion and becomes the document's title (re-written from the same pages,
    /// unless more pages were added to the file meanwhile).
    /// </summary>
    private async Task DescribePdfAsync(string path, PdfPage[] pages, CancellationToken cancel)
    {
        try
        {
            AssistClient client = await ConnectAssistAsync(cancel);
            string language = Localization.Resolve(_settings.Language);
            PdfPage first = pages[0];
            string? caption = await Task.Run(() => PhotoAssist.DescribeDocumentAsync(client, PdfPages.Decode(first), language, cancel));
            if (string.IsNullOrWhiteSpace(caption))
                return;
            await Task.Run(() => Descriptions.Set(path, caption));
            if (_lastPdf is { } last && last.Path == path && ReferenceEquals(last.Pages, pages))
            {
                int quality = _settings.JpegQuality;
                await Task.Run(() => PdfPages.SaveTo(pages, path, quality, null, caption));
            }

            Status = $"{Path.GetFileName(path)}: {caption}";
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // No description.
        }
        catch (AssistException e)
        {
            AssistFailed(e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The file is open elsewhere: the description is in descript.ion, the title stays empty.
        }
    }

    /// <summary>The connection for the current key, made once (it checks the key and picks the model).</summary>
    private async Task<AssistClient> ConnectAssistAsync(CancellationToken cancellationToken)
    {
        string key = _settings.AssistKey!, model = _settings.AssistModel ?? "";
        string target = key + "|" + model;
        if (_assist is not null && _assistFor == target)
            return _assist;
        DropAssist();
        AssistClient client = await AssistClient.ConnectAsync(key, _settings.AssistModel, cancellationToken);
        _assist = client;
        _assistFor = target;
        return client;
    }

    private void DropAssist()
    {
        _assist?.Dispose();
        _assist = null;
        _assistFor = null;
    }

    /// <summary>
    /// Starts reading a PDF page in the background, to tell which way up it is (with "Straighten" on).
    /// The text itself is not put into the PDF: viewers such as Chrome read scanned pages better.
    /// </summary>
    private void ReadText(PdfPage page)
    {
        if (Deskew)
            _ = TurnWhenReadAsync(page);
    }

    private string TextLanguage => Localization.Resolve(_settings.Language);

    /// <summary>
    /// For testing: with OMNISCAN_KEEP_FRAMES set to a folder, every frame from the scanner (previews too)
    /// is written there as it came, to look at what the processing was given.
    /// </summary>
    private static void KeepFrame(ScannedFrame frame, bool preview)
    {
        if (Environment.GetEnvironmentVariable("OMNISCAN_KEEP_FRAMES") is not { Length: > 0 } folder)
            return;
        try
        {
            Directory.CreateDirectory(folder);
            string ext = frame.MediaType switch { "image/png" => ".png", "image/jpeg" => ".jpg", _ => ".bmp" };
            string name = $"{DateTime.Now:yyyyMMdd_HHmmss}_{(preview ? "preview" : "scan")}_{frame.Dpi}{ext}";
            File.WriteAllBytes(Path.Combine(folder, name), frame.Data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Languages written in other scripts than Latin: which way up their pages are is told by reading them.</summary>
    private static bool NotLatin(string language) =>
        language.Split('-')[0].ToLowerInvariant() is "ru" or "uk" or "bg" or "el" or "ja" or "ko" or "zh";

    /// <summary>
    /// When reading shows that a page is still upside down or sideways (its letter shapes did not tell
    /// when it was straightened), the page turns itself in the strip, keeping the words read.
    /// </summary>
    private async Task TurnWhenReadAsync(PdfPage page)
    {
        if (await _texts.Get(page, TextLanguage) is not { Turn: not 0 } read)
            return;
        if (await Session.TurnQuietlyAsync(page, read.Turn) is { } turned)
            _texts.Known(turned, read.Words);
    }

    /// <summary>The built-in viewer of the files of the last scan.</summary>
    public PhotoViewer Viewer => _viewer ??= new PhotoViewer(Results);

    private PhotoViewer? _viewer;

    // ------------------------------------------------------------ a shared scanner in use at its computer

    private readonly DispatcherTimer _inUseTimer;
    private readonly DispatcherTimer _releaseTimer;
    private ScannerDevice? _inUseDevice;
    private string? _releaseFrom;
    private int _releaseSeconds;
    private volatile bool _scanningHere;

    /// <summary>A scan or preview of a scanner attached here is running (read on server threads).</summary>
    public bool ScanningHere => _scanningHere;

    /// <summary>A scanner attached here was used (scan or preview started or done).</summary>
    public event Action? LocalScan;

    /// <summary>The person here let the scanner go to the computer that asked: the window is to close.</summary>
    public event Action? ReleaseAccepted;

    public RelayCommand AskReleaseCommand { get; }
    public RelayCommand CloseInUseCardCommand { get; }
    public RelayCommand GiveScannerCommand { get; }
    public RelayCommand RefuseReleaseCommand { get; }

    /// <summary>The card "the scanner is in use at its computer" is shown.</summary>
    public bool HasInUseCard => _inUseDevice is not null;

    public string InUseCardText => _inUseDevice is null ? "" : string.Format(Strings.InUseTextFormat, RemoteBackend.HostOf(_inUseDevice.Id));

    /// <summary>The card "another computer asks for the scanner" is shown (on the scanner's computer).</summary>
    public bool HasReleaseRequest => _releaseFrom is not null;

    public string ReleaseTitle => _releaseFrom is null ? "" : string.Format(Strings.ReleaseTitleFormat, _releaseFrom);

    public string ReleaseCountdown => _releaseSeconds > 0 ? string.Format(Strings.ReleaseCountdownFormat, _releaseSeconds) : "";

    private bool IsHere(ScannerDevice device) => device.Backend != RemoteBackend.BackendName;

    private void BeginScanHere(ScannerDevice device)
    {
        if (!IsHere(device))
            return;
        _scanningHere = true;
        LocalScan?.Invoke();
    }

    private void EndScanHere(ScannerDevice device)
    {
        if (!IsHere(device))
            return;
        _scanningHere = false;
        LocalScan?.Invoke();
    }

    /// <summary>A scan was refused because someone uses the shared scanner at its computer: offer to ask them.</summary>
    private void SetInUseCard(ScannerDevice? device)
    {
        _inUseDevice = device;
        if (device is not null)
            device.State.InUse = true;
        OnPropertyChanged(nameof(HasInUseCard));
        OnPropertyChanged(nameof(InUseCardText));
    }

    /// <summary>
    /// Asks the scanner's computer to let it go, then looks every few seconds whether it is free, for
    /// about the time the person there has to answer.
    /// </summary>
    private async Task AskReleaseAsync()
    {
        ScannerDevice? device = _inUseDevice;
        SetInUseCard(null);
        if (device is null || BackendOf(device) is not RemoteBackend remote)
            return;
        string host = RemoteBackend.HostOf(device.Id);
        try
        {
            await remote.AskToReleaseAsync(device.Id);
        }
        catch (ScannerException e)
        {
            Status = ErrorText(e);
            return;
        }

        Status = string.Format(Strings.ReleaseSentFormat, host);
        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
            bool? inUse = await remote.IsInUseAsync(device.Id);
            device.State.InUse = inUse;
            if (inUse == false)
            {
                Status = string.Format(Strings.ScannerFreeFormat, host);
                return;
            }
        }

        Status = string.Format(Strings.StillInUseFormat, host);
    }

    private async Task RefreshInUseAsync()
    {
        foreach (ScannerDevice device in Devices.ToArray())
        {
            if (BackendOf(device) is RemoteBackend remote)
                device.State.InUse = await remote.IsInUseAsync(device.Id);
        }
    }

    /// <summary>
    /// Another computer asks for the scanner. With <paramref name="autoAccept"/> it is let go by itself
    /// after a few seconds without an answer (nobody is at this computer after all).
    /// </summary>
    public void ShowReleaseRequest(string from, bool autoAccept) => SetReleaseRequest(from, autoAccept ? 15 : 0);

    private void SetReleaseRequest(string? from, int seconds)
    {
        _releaseFrom = from;
        _releaseSeconds = from is null ? 0 : seconds;
        if (_releaseSeconds > 0)
            _releaseTimer.Start();
        else
            _releaseTimer.Stop();
        OnPropertyChanged(nameof(HasReleaseRequest));
        OnPropertyChanged(nameof(ReleaseTitle));
        OnPropertyChanged(nameof(ReleaseCountdown));
    }

    private void CountDownRelease()
    {
        if (--_releaseSeconds <= 0)
        {
            GiveScanner();
            return;
        }

        OnPropertyChanged(nameof(ReleaseCountdown));
    }

    private void GiveScanner()
    {
        SetReleaseRequest(null, 0);
        ReleaseAccepted?.Invoke();
    }

    private void ClearResults()
    {
        _assistRun?.Cancel();
        _viewer?.Close();
        Results.Clear();
        OnPropertyChanged(nameof(HasResults));
    }

    public bool HasResults => Results.Count > 0;

    private void BeginBusy(string text)
    {
        if (!IsBusy)
            _busyClock.Restart();
        _busyText = text;
        IsBusy = true;
        UpdateBusyStatus();
        _busyTimer.Start();
    }

    private void EndBusy()
    {
        _busyTimer.Stop();
        _busyClock.Stop();
        _busyRun?.Dispose();
        _busyRun = null;
        IsBusy = false;
    }

    /// <summary>The scan (and its processing) under way, which Esc stops; null when what is going on cannot be stopped.</summary>
    private CancellationTokenSource? _busyRun;

    /// <summary>Marks the busy work just begun as one Esc may stop.</summary>
    private CancellationToken BeginCancellable()
    {
        _busyRun?.Dispose();
        _busyRun = new CancellationTokenSource();
        UpdateBusyStatus();
        return _busyRun.Token;
    }

    /// <summary>
    /// Esc: stops the scan under way (a scanner already scanning finishes its pass, and what it sends is
    /// thrown away), or the online service at work on what was saved. False when nothing could be stopped.
    /// </summary>
    public bool Cancel()
    {
        if (IsBusy)
        {
            if (_busyRun is not { IsCancellationRequested: false } run)
                return false;
            run.Cancel();
            return true;
        }

        bool stopped = false;
        foreach (CancellationTokenSource? run in new[] { _assistRun, _pdfAssistRun })
        {
            if (run is { IsCancellationRequested: false })
            {
                run.Cancel();
                stopped = true;
            }
        }

        if (stopped)
            Status = Strings.Cancelled;
        return stopped;
    }

    private void UpdateBusyStatus()
    {
        TimeSpan t = _busyClock.Elapsed;
        string hint = _busyRun is { IsCancellationRequested: false } ? "    " + Strings.EscCancels : "";
        Status = $"{_busyText} {(int)t.TotalMinutes}:{t.Seconds:D2}{hint}";
    }

    private static string ErrorText(ScannerException e) => e.Error switch
    {
        ScannerError.Busy => Strings.ErrorBusy,
        ScannerError.InUse => Strings.InUseTitle,
        ScannerError.Offline => Strings.ErrorOffline,
        ScannerError.NotFound => Strings.ErrorNotFound,
        ScannerError.CoverOpen => Strings.ErrorCoverOpen,
        ScannerError.PaperEmpty => Strings.ErrorPaperEmpty,
        ScannerError.PaperJam => Strings.ErrorPaperJam,
        ScannerError.WarmingUp => Strings.ErrorWarmingUp,
        _ => Strings.ErrorOther + " " + e.Message,
    };

    private IScannerBackend BackendOf(ScannerDevice device) =>
        _backends.First(b => b.Name == device.Backend);

    private static int Nearest(IReadOnlyList<int> values, int target) =>
        values.Count == 0 ? target : values.MinBy(v => Math.Abs(v - target));

    private void RaiseCommands()
    {
        ScanCommand.RaiseCanExecuteChanged();
        PreviewCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        SettingsCommand.RaiseCanExecuteChanged();
        SavePdfCommand?.RaiseCanExecuteChanged();
        SaveAnywayCommand?.RaiseCanExecuteChanged();
        DocumentHintCommand?.RaiseCanExecuteChanged();
        AppendLastPdfCommand?.RaiseCanExecuteChanged();
        DiscardPdfCommand?.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(IsFormatSelectable));
    }

    private void BrowseFolder()
    {
        Microsoft.Win32.OpenFolderDialog dialog = new()
        {
            Title = Strings.ChooseFolder,
            InitialDirectory = Directory.Exists(RootFolder) ? RootFolder : null,
        };
        if (dialog.ShowDialog() == true)
            RootFolder = dialog.FolderName;
    }

    private void OpenTodayFolder()
    {
        try
        {
            string day = ScanOutput.DayFolder(RootFolder, DateTime.Today);
            string target = Directory.Exists(day) ? day : RootFolder;
            Directory.CreateDirectory(target);

            // Select the last saved file when it is in that folder.
            string args = _lastSavedFile is not null && File.Exists(_lastSavedFile)
                && string.Equals(Path.GetDirectoryName(_lastSavedFile), target, StringComparison.OrdinalIgnoreCase)
                ? $"/select,\"{_lastSavedFile}\""
                : $"\"{target}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Status = e.Message;
        }
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private bool SetSetting<T>(T current, T value, Action<T> assign, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value))
            return false;
        assign(value);
        OnPropertyChanged(name);
        ScheduleSave();
        return true;
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    public void Execute(object? parameter) => _execute();

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
