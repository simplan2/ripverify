using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RipVerify.App.ViewModels;
using IOPath = System.IO.Path;

namespace RipVerify.App.Views;

public partial class SpectrumView : UserControl
{
    private static readonly string[] SpectrumAudioPatterns = { "*.flac", "*.wav", "*.ape", "*.wv", "*.mp3", "*.m4a", "*.aac", "*.ogg", "*.opus", "*.webm", "*.weba" };
    private static readonly string[] AllFilesPatterns = { "*.*" };
    private static readonly string[] PngPatterns = { "*.png" };

    private SpectrumViewModel? _hookedVm;
    private bool _isUpdatingFreqLabels;
    private bool _freqLabelsUpdatePending;
    private bool _legendUpdatePending;
    private string _lastFreqState = string.Empty;
    private readonly List<(TextBlock Label, Rectangle Tick, double Frequency)> _dynamicFreqMarkers = new();

    public SpectrumView()
    {
        InitializeComponent();
        Focusable = true;
        AddHandler(DragDrop.DropEvent, DropHandler);
        AddHandler(DragDrop.DragOverEvent, DragOverHandler);
        AddHandler(KeyDownEvent, OnSpectrumKeyDown, RoutingStrategies.Tunnel);

        if (this.FindControl<MenuItem>("OpenFileMenuItem") is { } openMenu)
        {
            openMenu.Click += OpenFile_Click;
        }

        if (this.FindControl<MenuItem>("CopyImageMenuItem") is { } copyMenu)
        {
            copyMenu.Click += CopyImage_Click;
        }

        if (this.FindControl<MenuItem>("SaveImageMenuItem") is { } saveMenu)
        {
            saveMenu.Click += SaveImage_Click;
        }

        if (this.FindControl<Border>("EmptyDropPlaceholder") is { } empty)
        {
            empty.PointerPressed += DropArea_PointerPressed;
        }

        var freqAxisHost = this.FindControl<Grid>("FreqAxisHost");
        if (freqAxisHost != null)
        {
            freqAxisHost.SizeChanged += (_, _) => ScheduleFreqLabelUpdate();
        }

        var imageBorder = this.FindControl<Border>("SpectrogramImageBorder");
        if (imageBorder != null)
        {
            imageBorder.SizeChanged += (_, _) => ScheduleFreqLabelUpdate();
        }

        DataContextChanged += (_, _) => HookVm();
        HookVm();
    }

    private SpectrumViewModel? ViewModel => DataContext as SpectrumViewModel;

    private bool IsSpectrumActive => ViewModel?.IsActive ?? false;

    private void OnEffectiveVisibilityChanged()
    {
        if (!IsSpectrumActive) return;
        _lastFreqState = string.Empty;
        ScheduleFreqLabelUpdate();
        ScheduleLegendUpdate();
    }

    private void ScheduleLegendUpdate()
    {
        if (!IsSpectrumActive || _legendUpdatePending) return;
        _legendUpdatePending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _legendUpdatePending = false;
            UpdateLegendLabels();
        }, DispatcherPriority.Background);
    }

    private void HookVm()
    {
        if (_hookedVm != null)
        {
            _hookedVm.PropertyChanged -= Vm_PropertyChanged;
        }

        _hookedVm = DataContext as SpectrumViewModel;
        if (_hookedVm != null)
        {
            _hookedVm.PropertyChanged += Vm_PropertyChanged;
        }

        _lastFreqState = string.Empty;
        OnEffectiveVisibilityChanged();
    }

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SpectrumViewModel.IsActive))
        {
            OnEffectiveVisibilityChanged();
        }

        if (!IsSpectrumActive) return;

        if (e.PropertyName is nameof(SpectrumViewModel.SpectrogramMaxFrequency)
            or nameof(SpectrumViewModel.HasResult)
            or nameof(SpectrumViewModel.FreqTopLabel)
            or nameof(SpectrumViewModel.FreqBottomLabel))
        {
            ScheduleFreqLabelUpdate();
        }

        if (e.PropertyName is nameof(SpectrumViewModel.SelectedMinDb)
            or nameof(SpectrumViewModel.HasResult))
        {
            ScheduleLegendUpdate();
        }
    }

    private void ScheduleFreqLabelUpdate()
    {
        if (!IsSpectrumActive || _freqLabelsUpdatePending) return;
        _freqLabelsUpdatePending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _freqLabelsUpdatePending = false;
            if (!IsSpectrumActive) return;
            UpdateFreqLabelPositions();
        }, DispatcherPriority.Background);
    }

    private bool IsDropInSpectrogramArea(object? source)
    {
        var spectrogramArea = this.FindControl<Border>("SpectrogramArea");
        if (spectrogramArea is null) return false;
        if (source is not Control control) return false;

        var current = control;
        while (current is not null)
        {
            if (ReferenceEquals(current, spectrogramArea))
            {
                return true;
            }

            if (ReferenceEquals(current, this))
            {
                break;
            }

            current = current.Parent as Control;
        }

        return false;
    }

    private void DragOverHandler(object? sender, DragEventArgs e)
    {
        if (!IsDropInSpectrogramArea(e.Source))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void DropHandler(object? sender, DragEventArgs e)
    {
        if (!IsDropInSpectrogramArea(e.Source))
        {
            return;
        }

        var vm = ViewModel;
        if (vm is null) return;

        var files = e.DataTransfer.TryGetFiles();
        if (files is null) return;

        foreach (var file in files)
        {
            var path = file.TryGetLocalPath();
            if (!string.IsNullOrEmpty(path) && SpectrumViewModel.IsSupportedAudioFile(path))
            {
                e.Handled = true;
                await vm.AnalyzeFileAsync(path);
                return;
            }
        }

        foreach (var file in files)
        {
            var path = file.TryGetLocalPath();
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
            {
                try
                {
                    var first = Directory.EnumerateFiles(path)
                        .FirstOrDefault(p => SpectrumViewModel.IsSupportedAudioFile(p));
                    if (first is not null)
                    {
                        e.Handled = true;
                        await vm.AnalyzeFileAsync(first);
                        return;
                    }
                }
                catch { }
            }
        }
    }

    private async void DropArea_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Focus();
        await OpenFileAsync();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
    }

    private async void OpenFile_Click(object? sender, RoutedEventArgs e)
    {
        await OpenFileAsync();
    }

    public async Task OpenFileAsync()
    {
        var vm = ViewModel;
        if (vm is null) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = vm.OpenFileText,
            AllowMultiple = false,
            FileTypeFilter = new List<FilePickerFileType>
            {
                new("Audio") { Patterns = SpectrumAudioPatterns },
                new("All files") { Patterns = AllFilesPatterns }
            }
        });

        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (!string.IsNullOrEmpty(path))
        {
            await vm.AnalyzeFileAsync(path);
        }
    }

    private RenderTargetBitmap? RenderExportBitmap()
    {
        var vm = ViewModel;
        if (vm is null || !vm.HasResult || vm.SpectrogramImage is null) return null;

        var exportRoot = BuildExportVisual(vm);
        if (exportRoot is null) return null;

        exportRoot.Measure(Size.Infinity);
        exportRoot.Arrange(new Rect(exportRoot.DesiredSize));
        exportRoot.UpdateLayout();

        var finalSize = exportRoot.Bounds.Size;
        if (finalSize.Width <= 0 || finalSize.Height <= 0)
        {
            finalSize = exportRoot.DesiredSize;
        }

        if (finalSize.Width <= 0 || finalSize.Height <= 0) return null;

        const double exportScale = 2.0;
        return RenderVisualToBitmap(exportRoot, finalSize, exportScale);
    }

    private static RenderTargetBitmap? RenderVisualToBitmap(Control visual, Size size, double scale)
    {
        if (size.Width <= 0 || size.Height <= 0) return null;

        var pixelWidth = Math.Max(1, (int)Math.Ceiling(size.Width * scale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(size.Height * scale));
        var dpi = 96.0 * scale;
        var rtb = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), new Vector(dpi, dpi));
        rtb.Render(visual);
        return rtb;
    }

    private static Border? BuildExportVisual(SpectrumViewModel vm)
    {
        if (vm.SpectrogramImage is null) return null;

        var bg = Color.Parse("#11111B");
        var card = Color.Parse("#181825");
        var border = Color.Parse("#313244");
        var textPrimary = Color.Parse("#CDD6F4");
        var textSecondary = Color.Parse("#BAC2DE");

        var headerPanel = new StackPanel { Spacing = 4 };

        if (!string.IsNullOrWhiteSpace(vm.FilePathText))
        {
            headerPanel.Children.Add(new TextBlock
            {
                Text = vm.FilePathText,
                Foreground = new SolidColorBrush(textPrimary),
                FontSize = 14,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
        }

        var metaParts = new List<string>();
        void AddMeta(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || value == "-") return;
            metaParts.Add(value);
        }

        AddMeta(vm.CodecText);
        AddMeta(vm.SampleRateText);
        AddMeta(vm.BitDepthText);
        AddMeta(vm.BitrateText);
        AddMeta(vm.ChannelsText);
        AddMeta(vm.DurationText);

        if (metaParts.Count > 0)
        {
            headerPanel.Children.Add(new TextBlock
            {
                Text = string.Join("  \u00B7  ", metaParts),
                Foreground = new SolidColorBrush(textSecondary),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }

        var paramsText = !string.IsNullOrWhiteSpace(vm.FftParamsText) ? vm.FftParamsText : vm.AnalysisParamsText;
        if (string.IsNullOrWhiteSpace(paramsText))
        {
            paramsText = $"W:{vm.SelectedFftSize}  F:Hann  C:{vm.SelectedChannelDisplayText}";
        }

        var rangeText = FormatDbLabel(vm.SelectedMinDb) + "..0 dBFS";
        headerPanel.Children.Add(new TextBlock
        {
            Text = paramsText + "  \u00B7  " + rangeText,
            Foreground = new SolidColorBrush(textSecondary),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        });

        var graph = BuildExportSpectrogramPanel(vm, vm.SpectrogramImage);

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(headerPanel);
        content.Children.Add(new Border
        {
            Background = new SolidColorBrush(card),
            BorderBrush = new SolidColorBrush(border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Child = graph
        });

        return new Border
        {
            Background = new SolidColorBrush(bg),
            Padding = new Thickness(24),
            Child = content
        };
    }

    private static Grid BuildExportSpectrogramPanel(SpectrumViewModel vm, Bitmap spectrogram)
    {
        var textSecondary = new SolidColorBrush(Color.Parse("#BAC2DE"));
        var inputBg = new SolidColorBrush(Color.Parse("#11111B"));
        var borderBrush = new SolidColorBrush(Color.Parse("#313244"));

        var pxW = Math.Max(1, spectrogram.PixelSize.Width);
        var pxH = Math.Max(1, spectrogram.PixelSize.Height);
        var displayH = 512.0;
        var naturalW = displayH * pxW / (double)pxH;
        var displayW = Math.Clamp(Math.Round(naturalW), 640.0, 1080.0);
        var borderH = displayH + 2.0;

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto")
        };

        var levelLabel = new TextBlock
        {
            Text = vm.LevelAxisLabel,
            Foreground = textSecondary,
            FontSize = 11,
            Margin = new Thickness(8, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetRow(levelLabel, 0);
        Grid.SetColumn(levelLabel, 2);
        grid.Children.Add(levelLabel);

        var freqAxis = BuildExportFreqAxis(vm, borderH, displayH, textSecondary);
        Grid.SetRow(freqAxis, 1);
        Grid.SetColumn(freqAxis, 0);
        grid.Children.Add(freqAxis);

        var image = new Avalonia.Controls.Image
        {
            Source = spectrogram,
            Width = displayW,
            Height = displayH,
            Stretch = Stretch.Fill
        };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);

        var imageGrid = new Grid { Width = displayW, Height = displayH };
        imageGrid.Children.Add(image);

        var imageBorder = new Border
        {
            Background = inputBg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = imageGrid,
            Width = displayW + 2,
            Height = borderH
        };
        Grid.SetRow(imageBorder, 1);
        Grid.SetColumn(imageBorder, 1);
        grid.Children.Add(imageBorder);

        var legend = BuildExportLevelLegend(vm.SelectedMinDb, textSecondary);
        Grid.SetRow(legend, 1);
        Grid.SetColumn(legend, 2);
        grid.Children.Add(legend);

        var timeAxis = BuildExportTimeAxis(vm, textSecondary);
        timeAxis.Margin = new Thickness(0, 4, 0, 0);
        Grid.SetRow(timeAxis, 2);
        Grid.SetColumn(timeAxis, 1);
        grid.Children.Add(timeAxis);

        return grid;
    }

    private static Grid BuildExportFreqAxis(SpectrumViewModel vm, double hostH, double contentH, IBrush textBrush)
    {
        var host = new Grid
        {
            Width = 52,
            Height = hostH,
            Margin = new Thickness(0, 0, 4, 0),
            ColumnDefinitions = new ColumnDefinitions("*,6")
        };

        const double labelH = 14.0;
        const double insetTop = 1.0;
        var maxF = vm.SpectrogramMaxFrequency;
        if (maxF <= 1) maxF = 22050;

        void AddTick(double y)
        {
            var tick = new Rectangle
            {
                Width = 6,
                Height = 1,
                Fill = textBrush,
                Opacity = 0.85,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, Math.Max(0, y - 0.5), 0, 0)
            };
            Grid.SetColumn(tick, 1);
            host.Children.Add(tick);
        }

        void AddLabel(string text, double y, bool centerOnY)
        {
            var top = centerOnY ? Math.Clamp(y - (labelH / 2.0), 0, Math.Max(0, hostH - labelH)) : y;
            var tb = new TextBlock
            {
                Text = text,
                Foreground = textBrush,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, top, 4, 0)
            };
            host.Children.Add(tb);
        }

        AddTick(insetTop);
        AddTick(insetTop + contentH);
        AddLabel(string.IsNullOrWhiteSpace(vm.FreqTopLabel) ? FormatFrequencyLabel(maxF) : vm.FreqTopLabel, 0, false);
        AddLabel(string.IsNullOrWhiteSpace(vm.FreqBottomLabel) ? "0 Hz" : vm.FreqBottomLabel, Math.Max(0, hostH - labelH), false);

        var desired = ComputeDesiredFreqTicks(maxF, hostH, insetTop, contentH);
        foreach (var f in desired)
        {
            var y = insetTop + (1.0 - (f / maxF)) * contentH;
            AddTick(y);
            AddLabel(FormatFrequencyLabel(f), y, true);
        }

        return host;
    }

    private static Grid BuildExportLevelLegend(double minDb, IBrush textBrush)
    {
        var legend = new Grid
        {
            Margin = new Thickness(10, 0, 0, 0),
            ColumnDefinitions = new ColumnDefinitions("16,Auto")
        };

        var gradient = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative)
        };
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#FFFFFFF5"), 0.000));
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#FFD8E86A"), 0.167));
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#FF55D69A"), 0.333));
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#FF16BFC2"), 0.500));
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#FF2585C7"), 0.667));
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#FF1F66CC"), 0.833));
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#FF060A14"), 1.000));

        var bar = new Border
        {
            Width = 14,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(0, 7, 0, 7),
            Background = gradient
        };
        Grid.SetColumn(bar, 0);
        legend.Children.Add(bar);

        var labels = new Grid
        {
            Margin = new Thickness(6, 0, 0, 0),
            MinWidth = 40,
            RowDefinitions = new RowDefinitions("*,*,*,*,*,*")
        };
        var values = GetLegendDbValues(minDb, 0.0);
        void AddDb(string text, int row, VerticalAlignment va)
        {
            var tb = new TextBlock { Text = text, Foreground = textBrush, FontSize = 11, VerticalAlignment = va };
            Grid.SetRow(tb, row);
            labels.Children.Add(tb);
        }
        AddDb(FormatDbLabel(values[0]) + " dB", 0, VerticalAlignment.Top);
        AddDb(FormatDbLabel(values[1]) + " dB", 1, VerticalAlignment.Top);
        AddDb(FormatDbLabel(values[2]) + " dB", 2, VerticalAlignment.Top);
        AddDb(FormatDbLabel(values[3]) + " dB", 3, VerticalAlignment.Top);
        AddDb(FormatDbLabel(values[4]) + " dB", 4, VerticalAlignment.Top);
        AddDb(FormatDbLabel(values[5]) + " dB", 5, VerticalAlignment.Top);
        AddDb(FormatDbLabel(values[6]) + " dB", 5, VerticalAlignment.Bottom);
        Grid.SetColumn(labels, 1);
        legend.Children.Add(labels);

        return legend;
    }

    private void UpdateLegendLabels()
    {
        if (!IsSpectrumActive || DataContext is not SpectrumViewModel vm) return;
        var values = GetLegendDbValues(vm.SelectedMinDb, 0.0);
        void Set(string name, string text)
        {
            if (this.FindControl<TextBlock>(name) is { } tb) tb.Text = text;
        }
        Set("LegendDb0", FormatDbLabel(values[0]) + " dB");
        Set("LegendDb1", FormatDbLabel(values[1]) + " dB");
        Set("LegendDb2", FormatDbLabel(values[2]) + " dB");
        Set("LegendDb3", FormatDbLabel(values[3]) + " dB");
        Set("LegendDb4", FormatDbLabel(values[4]) + " dB");
        Set("LegendDb5", FormatDbLabel(values[5]) + " dB");
        Set("LegendDb6", FormatDbLabel(values[6]) + " dB");
    }

    private static double[] GetLegendDbValues(double minDb, double maxDb)
    {
        var range = maxDb - minDb;
        var step = range / 6.0;
        var values = new double[7];
        for (var i = 0; i < 7; i++)
        {
            values[i] = maxDb - step * i;
        }
        values[0] = maxDb;
        values[6] = minDb;
        return values;
    }

    private static string FormatDbLabel(double db)
    {
        var rounded = Math.Round(db, 1);
        if (Math.Abs(rounded - Math.Round(rounded)) < 0.01)
        {
            return ((int)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture);
        }
        return rounded.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private static Grid BuildExportTimeAxis(SpectrumViewModel vm, IBrush textBrush)
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto") };

        var ticks = new Grid
        {
            Height = 6,
            Margin = new Thickness(0, 0, 0, 4),
            ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*,*")
        };
        void AddTick(int col, HorizontalAlignment ha)
        {
            var r = new Rectangle
            {
                Width = 1,
                Height = 5,
                Fill = textBrush,
                Opacity = 0.85,
                HorizontalAlignment = ha,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            Grid.SetColumn(r, col);
            ticks.Children.Add(r);
        }
        AddTick(0, HorizontalAlignment.Left);
        AddTick(0, HorizontalAlignment.Right);
        AddTick(1, HorizontalAlignment.Right);
        AddTick(2, HorizontalAlignment.Right);
        AddTick(3, HorizontalAlignment.Right);
        AddTick(4, HorizontalAlignment.Right);
        AddTick(5, HorizontalAlignment.Right);
        AddTick(6, HorizontalAlignment.Right);
        AddTick(7, HorizontalAlignment.Right);
        Grid.SetRow(ticks, 0);
        root.Children.Add(ticks);

        var labels = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*,*") };
        void AddTime(string text, int col, int span, HorizontalAlignment ha)
        {
            var tb = new TextBlock
            {
                Text = text ?? string.Empty,
                Foreground = textBrush,
                FontSize = 11,
                HorizontalAlignment = ha
            };
            Grid.SetColumn(tb, col);
            if (span > 1) Grid.SetColumnSpan(tb, span);
            labels.Children.Add(tb);
        }
        AddTime(vm.TimeStartLabel, 0, 1, HorizontalAlignment.Left);
        AddTime(vm.TimeTick1Label, 0, 2, HorizontalAlignment.Center);
        AddTime(vm.TimeTick2Label, 1, 2, HorizontalAlignment.Center);
        AddTime(vm.TimeTick3Label, 2, 2, HorizontalAlignment.Center);
        AddTime(vm.TimeTick4Label, 3, 2, HorizontalAlignment.Center);
        AddTime(vm.TimeTick5Label, 4, 2, HorizontalAlignment.Center);
        AddTime(vm.TimeTick6Label, 5, 2, HorizontalAlignment.Center);
        AddTime(vm.TimeTick7Label, 6, 2, HorizontalAlignment.Center);
        AddTime(vm.TimeEndLabel, 7, 1, HorizontalAlignment.Right);
        Grid.SetRow(labels, 1);
        root.Children.Add(labels);

        return root;
    }

    private async void CopyImage_Click(object? sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || !vm.HasResult) return;

        try
        {
            using var rtb = RenderExportBitmap();
            if (rtb is null)
            {
                vm.SetExportNotice(vm.CopyImageFailedText, isError: true);
                return;
            }

            var topLevel = TopLevel.GetTopLevel(this);
            var clipboard = topLevel?.Clipboard;
            if (clipboard is null)
            {
                vm.SetExportNotice(vm.CopyImageFailedText, isError: true);
                return;
            }

            await clipboard.SetBitmapAsync(rtb);
            vm.SetExportNotice(vm.ImageCopiedText, isError: false);
        }
        catch
        {
            vm.SetExportNotice(vm.CopyImageFailedText, isError: true);
        }
    }

    private async void SaveImage_Click(object? sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || !vm.HasResult) return;

        try
        {
            using var rtb = RenderExportBitmap();
            if (rtb is null)
            {
                vm.SetExportNotice(vm.SaveImageFailedText, isError: true);
                return;
            }

            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null)
            {
                vm.SetExportNotice(vm.SaveImageFailedText, isError: true);
                return;
            }

            var baseName = SanitizeFileName(string.IsNullOrWhiteSpace(vm.FileNameText) ? "spectrum" : vm.FileNameText);
            var suggested = baseName + "_spectrum.png";

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = vm.SaveImageText,
                SuggestedFileName = suggested,
                DefaultExtension = "png",
                FileTypeChoices = new List<FilePickerFileType>
                {
                    new("PNG") { Patterns = PngPatterns }
                }
            });

            var path = file?.TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) return;

            await using var stream = File.Open(path, FileMode.Create, FileAccess.Write, FileShare.None);
            rtb.Save(stream);
            vm.SetExportNotice(vm.ImageSavedText, isError: false);
        }
        catch
        {
            vm.SetExportNotice(vm.SaveImageFailedText, isError: true);
        }
    }

    private void OnSpectrumKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || ViewModel is not SpectrumViewModel vm) return;
        if (!vm.HasFileLoaded) return;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            return;
        }

        if (e.Key == Key.W)
        {
            e.Handled = true;
            _ = vm.CycleFftSizeCommand.ExecuteAsync(null);
        }
        else if (e.Key == Key.C)
        {
            e.Handled = true;
            _ = vm.CycleChannelCommand.ExecuteAsync(null);
        }
    }

    private static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "spectrum";
        var invalid = IOPath.GetInvalidFileNameChars();
        var chars = name.Select(ch => Array.IndexOf(invalid, ch) >= 0 ? '_' : ch).ToArray();
        var cleaned = new string(chars).Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(cleaned) ? "spectrum" : cleaned;
    }

    private void UpdateFreqLabelPositions()
    {
        if (!IsSpectrumActive || _isUpdatingFreqLabels) return;
        if (DataContext is not SpectrumViewModel vm) return;

        var host = this.FindControl<Grid>("FreqAxisHost");
        var imageBorder = this.FindControl<Border>("SpectrogramImageBorder");
        if (host is null || imageBorder is null) return;

        var hostH = host.Bounds.Height;
        var borderH = imageBorder.Bounds.Height;
        var maxF = vm.SpectrogramMaxFrequency;
        if (hostH <= 1 || borderH <= 1 || maxF <= 1) return;

        // Align labels/ticks to the spectrogram image content inside the 1px border.
        var contentInsetTop = 1.0;
        var contentHeight = Math.Max(1.0, borderH - 2.0);
        var desiredFreqs = ComputeDesiredFreqTicks(maxF, hostH, contentInsetTop, contentHeight);
        var freqKey = desiredFreqs.Count == 0 ? "-" : string.Join(",", desiredFreqs.Select(f => f.ToString("0", CultureInfo.InvariantCulture)));
        var state = FormattableString.Invariant($"{hostH:F2}|{borderH:F2}|{maxF:F3}|{vm.HasResult}|{vm.FreqTopLabel}|{vm.FreqBottomLabel}|{freqKey}");
        if (state == _lastFreqState) return;
        _lastFreqState = state;

        static double FreqToY(double f, double max, double contentHeight, double insetTop)
        {
            return insetTop + (1.0 - (f / max)) * contentHeight;
        }

        static void SetLabel(TextBlock? lbl, double y, bool visible, double hostHeight)
        {
            if (lbl == null) return;
            if (lbl.IsVisible != visible) lbl.IsVisible = visible;
            if (!visible) return;

            const double labelH = 14.0;
            var top = Math.Clamp(y - (labelH / 2.0), 0, Math.Max(0, hostHeight - labelH));
            var margin = new Thickness(lbl.Margin.Left, top, lbl.Margin.Right, lbl.Margin.Bottom);
            if (lbl.Margin != margin) lbl.Margin = margin;
        }

        static void SetTick(Rectangle? tick, double y, bool visible)
        {
            if (tick == null) return;
            if (tick.IsVisible != visible) tick.IsVisible = visible;
            if (!visible) return;

            var margin = new Thickness(tick.Margin.Left, Math.Max(0, y - 0.5), tick.Margin.Right, tick.Margin.Bottom);
            if (tick.Margin != margin) tick.Margin = margin;
        }

        _isUpdatingFreqLabels = true;
        try
        {
            var topLabel = this.FindControl<TextBlock>("FreqLabelTop");
            var bottomLabel = this.FindControl<TextBlock>("FreqLabelBottom");
            var tTop = this.FindControl<Rectangle>("FreqTickTop");
            var tBottom = this.FindControl<Rectangle>("FreqTickBottom");

            var yTop = contentInsetTop;
            var yBottom = contentInsetTop + contentHeight;

            if (topLabel != null)
            {
                if (!topLabel.IsVisible) topLabel.IsVisible = true;
                var m = topLabel.Margin;
                if (m.Top != 0) topLabel.Margin = new Thickness(m.Left, 0, m.Right, m.Bottom);
            }
            if (bottomLabel != null && !bottomLabel.IsVisible)
            {
                bottomLabel.IsVisible = true;
            }
            SetTick(tTop, yTop, true);
            SetTick(tBottom, yBottom, true);

            EnsureDynamicFreqMarkerCount(host, desiredFreqs.Count, topLabel, bottomLabel, tTop, tBottom);

            for (var i = 0; i < _dynamicFreqMarkers.Count; i++)
            {
                var marker = _dynamicFreqMarkers[i];
                if (i >= desiredFreqs.Count)
                {
                    SetLabel(marker.Label, 0, false, hostH);
                    SetTick(marker.Tick, 0, false);
                    continue;
                }

                var freq = desiredFreqs[i];
                var y = FreqToY(freq, maxF, contentHeight, contentInsetTop);
                marker.Label.Text = FormatFrequencyLabel(freq);
                _dynamicFreqMarkers[i] = (marker.Label, marker.Tick, freq);
                SetLabel(marker.Label, y, true, hostH);
                SetTick(marker.Tick, y, true);
            }
        }
        finally
        {
            _isUpdatingFreqLabels = false;
        }
    }

    private void EnsureDynamicFreqMarkerCount(Grid host, int count, TextBlock? topLabel, TextBlock? bottomLabel, Rectangle? topTick, Rectangle? bottomTick)
    {
        while (_dynamicFreqMarkers.Count < count)
        {
            var labelTemplate = topLabel ?? bottomLabel;
            var tickTemplate = topTick ?? bottomTick;

            var label = new TextBlock
            {
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                FontSize = 11,
                Foreground = labelTemplate?.Foreground ?? Brushes.Gray,
                IsVisible = false
            };

            var tick = new Rectangle
            {
                Width = 6,
                Height = 1,
                Fill = tickTemplate?.Fill ?? Brushes.Gray,
                Opacity = 0.55,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                IsVisible = false
            };
            Grid.SetColumn(tick, 1);

            host.Children.Add(label);
            host.Children.Add(tick);
            _dynamicFreqMarkers.Add((label, tick, 0));
        }
    }

    private static List<double> ComputeDesiredFreqTicks(double maxF, double hostH, double contentInsetTop, double contentHeight)
    {
        var result = new List<double>();
        if (maxF <= 1000) return result;

        double step = maxF switch
        {
            <= 30000 => 5000,
            <= 60000 => 10000,
            <= 120000 => 20000,
            _ => 25000
        };

        var candidates = new List<double>();
        for (var f = step; f < maxF - 1; f += step)
        {
            candidates.Add(f);
        }
        candidates.Sort((a, b) => b.CompareTo(a)); // high freq first (near top)

        const double labelH = 14.0;
        const double minGap = 16.0;
        var topBoundary = 14.0 + 2.0;
        var bottomBoundary = hostH - labelH - 2.0;
        var nextAllowedY = topBoundary;

        foreach (var f in candidates)
        {
            var y = contentInsetTop + (1.0 - (f / maxF)) * contentHeight;
            if (y < nextAllowedY) continue;
            if (y > bottomBoundary) continue;

            var top = y - (labelH / 2.0);
            if (top < 0 || top + labelH > hostH) continue;

            result.Add(f);
            nextAllowedY = y + minGap;
        }

        return result;
    }

    private static string FormatFrequencyLabel(double hz)
    {
        var khz = hz / 1000.0;
        if (Math.Abs(khz - Math.Round(khz)) < 0.01)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0} kHz", khz);
        }

        return khz >= 10
            ? string.Format(CultureInfo.InvariantCulture, "{0:0.#} kHz", khz)
            : string.Format(CultureInfo.InvariantCulture, "{0:0.##} kHz", khz);
    }
}
