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
    private string _lastFreqState = string.Empty;

    private const double SpectrumHeaderTitleCollapseWidth = 870;

    public SpectrumView()
    {
        InitializeComponent();
        Focusable = true;
        AddHandler(DragDrop.DropEvent, DropHandler);
        AddHandler(DragDrop.DragOverEvent, DragOverHandler);
        AddHandler(KeyDownEvent, OnSpectrumKeyDown, RoutingStrategies.Tunnel);
        SizeChanged += (_, _) => UpdateHeaderTitleVisibility();
        UpdateHeaderTitleVisibility();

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
            freqAxisHost.LayoutUpdated += (_, _) => ScheduleFreqLabelUpdate();
        }

        var imageBorder = this.FindControl<Border>("SpectrogramImageBorder");
        if (imageBorder != null)
        {
            imageBorder.SizeChanged += (_, _) => ScheduleFreqLabelUpdate();
            imageBorder.LayoutUpdated += (_, _) => ScheduleFreqLabelUpdate();

        var legendBar = this.FindControl<Border>("LegendGradientBorder");
        if (legendBar != null)
        {
            legendBar.SizeChanged += (_, _) => ScheduleFreqLabelUpdate();
            legendBar.LayoutUpdated += (_, _) => ScheduleFreqLabelUpdate();
        }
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
    }

    private void ScheduleFreqLabelUpdate()
    {
        if (_freqLabelsUpdatePending) return;
        _freqLabelsUpdatePending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _freqLabelsUpdatePending = false;
            UpdateFreqLabelPositions();
        }, DispatcherPriority.Normal);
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
            or nameof(SpectrumViewModel.SpectrogramImage)
            or nameof(SpectrumViewModel.HasResult)
            or nameof(SpectrumViewModel.FreqTopLabel)
            or nameof(SpectrumViewModel.FreqBottomLabel))
        {
            ScheduleFreqLabelUpdate();
        }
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

    private void UpdateHeaderTitleVisibility()
    {
        if (this.FindControl<TextBlock>("SpectrumHeaderTitleText") is { } title)
        {
            title.IsVisible = Bounds.Width >= SpectrumHeaderTitleCollapseWidth;
        }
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

    private RenderTargetBitmap? RenderExportBitmap(double widthReduction = 0.0)
    {
        var vm = ViewModel;
        if (vm is null || !vm.HasResult || vm.SpectrogramImage is null) return null;

        var exportRoot = BuildExportVisual(vm, widthReduction);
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

    private static Border? BuildExportVisual(SpectrumViewModel vm, double widthReduction)
    {
        if (vm.SpectrogramImage is null) return null;

        var bg = Color.Parse("#11111B");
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

        var graph = BuildExportSpectrogramPanel(vm, vm.SpectrogramImage, widthReduction);

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(headerPanel);
        content.Children.Add(graph);

        return new Border
        {
            Background = new SolidColorBrush(bg),
            Padding = new Thickness(24),
            Child = content
        };
    }

    private static Grid BuildExportLevelLegend(SpectrumViewModel vm, IBrush textBrush, double borderH)
    {
        var legend = new Grid { Margin = new Thickness(10, 0, 0, 0), ColumnDefinitions = new ColumnDefinitions("16,Auto"), Height = borderH };
        var legendH = Math.Max(1, borderH - 14);
        var bar = new Border { Width = 14, Height = legendH, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 7, 0, 0), Background = vm.LevelLegendBrush };
        Grid.SetColumn(bar, 0); legend.Children.Add(bar);
        var labelsHost = new Grid { Margin = new Thickness(6, 0, 0, 0), MinWidth = 40, Height = borderH, VerticalAlignment = VerticalAlignment.Top };
        var tickCount = ComputeDbTickCount(vm.SelectedMinDb, legendH);
        const double labelH = 14.0;
        for (var i = 0; i < tickCount; i++)
        {
            var t = tickCount == 1 ? 0.0 : (double)i / (tickCount - 1);
            var db = vm.SelectedMinDb + (0.0 - vm.SelectedMinDb) * (1.0 - t);
            var y = 7 + t * legendH;
            var top = Math.Clamp(y - (labelH / 2.0), 0, Math.Max(0, borderH - labelH));
            labelsHost.Children.Add(new TextBlock { Text = FormatDbLabel(db) + " dB", Foreground = textBrush, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, top, 0, 0) });
        }
        Grid.SetColumn(labelsHost, 1); legend.Children.Add(labelsHost);
        return legend;
    }

    private static Grid BuildExportSpectrogramPanel(SpectrumViewModel vm, Bitmap spectrogram, double widthReduction)
    {
        var textSecondary = new SolidColorBrush(Color.Parse("#BAC2DE"));

        var pxW = Math.Max(1, spectrogram.PixelSize.Width);
        var pxH = Math.Max(1, spectrogram.PixelSize.Height);
        var displayH = 512.0;
        var naturalW = displayH * pxW / (double)pxH;
        var displayW = Math.Clamp(Math.Round(naturalW), 640.0, 1080.0) - widthReduction;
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

        var imageGrid = new Grid
        {
            Width = displayW,
            Height = displayH,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        imageGrid.Children.Add(image);
        imageGrid.Children.Add(new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#4D6C7086")),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false
        });
        Grid.SetRow(imageGrid, 1);
        Grid.SetColumn(imageGrid, 1);
        grid.Children.Add(imageGrid);
        var legend = BuildExportLevelLegend(vm, textSecondary, borderH);
        Grid.SetRow(legend, 1);
        Grid.SetColumn(legend, 2);
        grid.Children.Add(legend);

        var timeAxis = BuildExportTimeAxis(vm, textSecondary, displayW);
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

        var desired = ComputeDesiredFreqTicks(maxF, contentH);
        foreach (var f in desired)
        {
            var y = insetTop + (1.0 - (f / maxF)) * contentH;
            AddTick(y);
            AddLabel(FormatFrequencyLabel(f), y, true);
        }

        return host;
    }

    private static int ComputeDbTickCount(double minDb, double heightPx)
    {
        var range = Math.Abs(minDb);
        if (range <= 0.001) return 2;
        var small = heightPx < 360;
        var target = small ? 7 : (Math.Abs(minDb + 120) < 0.01 ? 13 : 11);
        int best = target; var bestScore = int.MaxValue; var bestStep = double.MaxValue;
        for (var n = 3; n <= 13; n++)
        {
            var step = range / (n - 1);
            if (Math.Abs(step - Math.Round(step)) > 0.001) continue; // integer dB only
            var score = Math.Abs(n - target);
            if (score < bestScore || (score == bestScore && Math.Abs(step - 10) < Math.Abs(bestStep - 10)) || (score == bestScore && Math.Abs(step - 10) == Math.Abs(bestStep - 10) && n > best))
            { best = n; bestScore = score; bestStep = step; }
        }
        if (bestScore == int.MaxValue) { best = target; }
        if (small && best > 9) best = 7; // keep small view compact when no nice fit
        return Math.Max(2, best);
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

    private static Grid BuildExportTimeAxis(SpectrumViewModel vm, IBrush textBrush, double widthPx)
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), Width = widthPx, HorizontalAlignment = HorizontalAlignment.Left };
        var ticks = new Canvas { Height = 6, Width = widthPx, Margin = new Thickness(0, 0, 0, 4) };
        var labels = new Canvas { Height = 16, Width = widthPx };
        void AddTick(double x, bool rightEdge = false)
        {
            var tickX = Math.Clamp(rightEdge ? x - 1 : x - 0.5, 0, Math.Max(0, widthPx - 1));
            var r = new Rectangle { Width = 1, Height = 5, Fill = textBrush, Opacity = 0.85 };
            Canvas.SetLeft(r, tickX);
            Canvas.SetTop(r, 1);
            ticks.Children.Add(r);
        }
        void AddLabel(string text, double x, HorizontalAlignment ha)
        {
            var tb = new TextBlock { Text = text ?? string.Empty, Foreground = textBrush, FontSize = 11 };
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var w = tb.DesiredSize.Width > 0 ? tb.DesiredSize.Width : (text?.Length ?? 0) * 7;
            double left = ha switch
            {
                HorizontalAlignment.Left => 0,
                HorizontalAlignment.Right => Math.Max(0, widthPx - w),
                _ => Math.Clamp(x - (w / 2.0), 0, Math.Max(0, widthPx - w))
            };
            Canvas.SetLeft(tb, left);
            Canvas.SetTop(tb, 0);
            labels.Children.Add(tb);
        }

        var dur = Math.Max(0, vm.SpectrogramDurationSeconds);
        AddTick(0); AddLabel(vm.TimeStartLabel, 0, HorizontalAlignment.Left);
        foreach (var sec in ComputeDesiredTimeTicks(dur, widthPx))
        {
            var x = dur <= 0 ? 0 : (sec / dur) * widthPx;
            AddTick(x);
            AddLabel(FormatTimeLabel(sec), x, HorizontalAlignment.Center);
        }
        AddTick(widthPx, true); AddLabel(vm.TimeEndLabel, widthPx, HorizontalAlignment.Right);
        Grid.SetRow(ticks, 0); Grid.SetRow(labels, 1); root.Children.Add(ticks); root.Children.Add(labels); return root;
    }

    private static List<double> ComputeDesiredTimeTicks(double durationSeconds, double widthPx)
    {
        var result = new List<double>(); if (durationSeconds <= 0 || widthPx <= 1) return result;
        if (durationSeconds <= 6.001)
        {
            var edgeGuardShort = Math.Min(18.0, widthPx * 0.08);
            var minSpacingShort = 24.0;
            double lastXShort = -9999;
            for (var sec = 1; sec < durationSeconds - 0.001; sec++)
            {
                var t = (double)sec;
                var x = t / durationSeconds * widthPx;
                if (x < edgeGuardShort || x > widthPx - edgeGuardShort) continue;
                if (x - lastXShort < minSpacingShort) continue;
                result.Add(t); lastXShort = x;
            }
            return result;
        }

        var targetCount = widthPx < 420 ? 4 : (widthPx < 700 ? 8 : 10); var minSpacingPx = 52.0; var edgeGuardPx = 34.0;
        var nice = new double[] { 1,2,5,10,15,20,30,60,120,180,300,600,900,1200,1800,3600 };
        var chosenStep = 0.0; var chosenCount = -1;
        foreach (var step in nice) { var spacingPx = step / durationSeconds * widthPx; if (spacingPx < minSpacingPx) continue; var count=0; for (var t=step; t<durationSeconds-0.001; t+=step){ var x=t/durationSeconds*widthPx; if (x<edgeGuardPx || x>widthPx-edgeGuardPx) continue; count++; } if (count<=0 || count>targetCount+2) continue; if (chosenStep<=0 || Math.Abs(count-targetCount) < Math.Abs(chosenCount-targetCount) || (count==chosenCount && step<chosenStep)) { chosenStep=step; chosenCount=count; } }
        if (chosenStep<=0) { foreach (var step in nice){ if (step/durationSeconds*widthPx < 36.0) continue; chosenStep=step; break; } }
        if (chosenStep<=0) return result;
        double lastX=-9999; for (var t=chosenStep; t<durationSeconds-0.001; t+=chosenStep){ var x=t/durationSeconds*widthPx; if (x<edgeGuardPx || x>widthPx-edgeGuardPx) continue; if (x-lastX < minSpacingPx) continue; result.Add(t); lastX=x; }
        return result;
    }

    private static string FormatTimeLabel(double seconds)
    { if (seconds < 0) seconds = 0; var ts = TimeSpan.FromSeconds(seconds); return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : ts.ToString(@"m\:ss", CultureInfo.InvariantCulture); }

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

            var data = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.Bitmap, rtb);
            data.Add(item);
            await clipboard.SetDataAsync(data);
            await clipboard.FlushAsync();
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
            using var rtb = RenderExportBitmap(100.0);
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
            rtb.Save(stream, PngBitmapEncoderOptions.Default);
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
        else if (e.Key == Key.R)
        {
            e.Handled = true;
            _ = vm.CycleMinDbCommand.ExecuteAsync(null);
        }
        else if (e.Key == Key.Y)
        {
            e.Handled = true;
            _ = vm.CycleGammaCommand.ExecuteAsync(null);
        }
        else if (e.Key == Key.P)
        {
            e.Handled = true;
            _ = vm.CyclePaletteCommand.ExecuteAsync(null);
        }
        else if (e.Key == Key.M)
        {
            e.Handled = true;
            _ = vm.CycleModeCommand.ExecuteAsync(null);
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
        if (_isUpdatingFreqLabels) return;
        if (DataContext is not SpectrumViewModel vm) return;
        var host = this.FindControl<Grid>("FreqAxisHost");
        var imageBorder = this.FindControl<Border>("SpectrogramImageBorder");
        if (host is null || imageBorder is null) return;
        var hostH = host.Bounds.Height; var borderH = imageBorder.Bounds.Height; var maxF = vm.SpectrogramMaxFrequency;
        if (hostH <= 1 || borderH <= 1 || maxF <= 1) return;
        var contentInsetTop = 1.0; var contentHeight = Math.Max(1.0, borderH - 2.0);
        var desiredFreqs = ComputeDesiredFreqTicks(maxF, contentHeight);
        var timeW = imageBorder.Bounds.Width;
        var legendBarH = this.FindControl<Border>("LegendGradientBorder")?.Bounds.Height ?? 0;
        if (legendBarH <= 1) legendBarH = Math.Max(1, borderH - 14);
        var timeTicksKey = vm.SpectrogramDurationSeconds > 0 && timeW > 1 ? string.Join(",", ComputeDesiredTimeTicks(vm.SpectrogramDurationSeconds, timeW).Select(t => t.ToString("0.###", CultureInfo.InvariantCulture))) : "-";
        var freqKey = desiredFreqs.Count == 0 ? "-" : string.Join(",", desiredFreqs.Select(f => f.ToString("0", CultureInfo.InvariantCulture)));
        var state = FormattableString.Invariant($"{hostH:F2}|{borderH:F2}|{legendBarH:F2}|{maxF:F3}|{timeW:F2}|{vm.SpectrogramDurationSeconds:F3}|{vm.SelectedMinDb:F2}|{vm.HasResult}|{freqKey}|{timeTicksKey}");
        if (state == _lastFreqState) return; _lastFreqState = state;
        static double FreqToY(double f, double max, double contentHeightValue, double insetTop) => insetTop + (1.0 - (Math.Clamp(f, 0, max) / max)) * contentHeightValue;
        static void SetLabel(TextBlock? label, double y, bool visible, double hostHeight) { if (label is null) return; label.IsVisible = visible; if (!visible) return; var h = label.Bounds.Height > 1 ? label.Bounds.Height : 14.0; var top = Math.Clamp(y - (h / 2.0), 0, Math.Max(0, hostHeight - h)); label.Margin = new Thickness(label.Margin.Left, top, label.Margin.Right, label.Margin.Bottom); }
        static void SetTick(Rectangle? tick, double y, bool visible, double hostHeight) { if (tick is null) return; tick.IsVisible = visible; if (!visible) return; var top = Math.Clamp(y - 0.5, 0, Math.Max(0, hostHeight - 1)); tick.Margin = new Thickness(tick.Margin.Left, top, tick.Margin.Right, tick.Margin.Bottom); }
        _isUpdatingFreqLabels = true;
        try {
            var topLabel = this.FindControl<TextBlock>("FreqLabelTop");
            var bottomLabel = this.FindControl<TextBlock>("FreqLabelBottom");
            var tTop = this.FindControl<Rectangle>("FreqTickTop");
            var tBottom = this.FindControl<Rectangle>("FreqTickBottom");
            if (topLabel != null && !topLabel.IsVisible) topLabel.IsVisible = true;
            if (bottomLabel != null && !bottomLabel.IsVisible) bottomLabel.IsVisible = true;
            SetTick(tTop, contentInsetTop, true, hostH);
            SetTick(tBottom, contentInsetTop + contentHeight, true, hostH);
            for (var i = host.Children.Count - 1; i >= 0; i--) if (host.Children[i] is Control c && Equals(c.Tag, "FreqDynMarker")) host.Children.RemoveAt(i);
            var markerBrush = (IBrush?)this.FindResource("RvTextSecondaryBrush") ?? Brushes.Gray;
            foreach (var freq in desiredFreqs) { var y = FreqToY(freq, maxF, contentHeight, contentInsetTop); var tick = new Rectangle { Width = 6, Height = 1, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Fill = markerBrush, Opacity = 0.55, IsHitTestVisible = false, Tag = "FreqDynMarker" }; Grid.SetColumn(tick, 1); host.Children.Add(tick); SetTick(tick, y, true, hostH); var label = new TextBlock { Text = FormatFrequencyLabel(freq), Margin = new Thickness(0, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, FontSize = 11, Foreground = markerBrush, IsHitTestVisible = false, Tag = "FreqDynMarker" }; host.Children.Add(label); SetLabel(label, y, true, hostH); }

            var legendHost = this.FindControl<Grid>("LegendLabelsHost");
            var legendBar = this.FindControl<Border>("LegendGradientBorder");
            if (legendHost is not null && legendBar is not null) {
                for (var i = legendHost.Children.Count - 1; i >= 0; i--) if (legendHost.Children[i] is Control lc && Equals(lc.Tag, "DbDynMarker")) legendHost.Children.RemoveAt(i);
                var legendH = legendBar.Bounds.Height; if (legendH <= 1) legendH = Math.Max(1, borderH - 14);
                var dbTickCount = ComputeDbTickCount(vm.SelectedMinDb, legendH);
                for (var i = 0; i < dbTickCount; i++) {
                    var t = dbTickCount == 1 ? 0.0 : (double)i / (dbTickCount - 1);
                    var db = vm.SelectedMinDb + (0.0 - vm.SelectedMinDb) * (1.0 - t);
                    var y = 7 + t * legendH;
                    var tb = new TextBlock { Text = FormatDbLabel(db) + " dB", FontSize = 11, Foreground = markerBrush, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Tag = "DbDynMarker" };
                    legendHost.Children.Add(tb); SetLabel(tb, y, true, legendH + 14);
                }
            }

            var timeTicksHost = this.FindControl<Grid>("TimeTicksHost");
            var timeLabelsHost = this.FindControl<Grid>("TimeLabelsHost");
            if (timeTicksHost is not null && timeLabelsHost is not null) {
                for (var i = timeTicksHost.Children.Count - 1; i >= 0; i--) if (timeTicksHost.Children[i] is Control tc && Equals(tc.Tag, "TimeDynMarker")) timeTicksHost.Children.RemoveAt(i);
                for (var i = timeLabelsHost.Children.Count - 1; i >= 0; i--) if (timeLabelsHost.Children[i] is Control lc && Equals(lc.Tag, "TimeDynMarker")) timeLabelsHost.Children.RemoveAt(i);
                var timeW2 = imageBorder.Bounds.Width;
                if (timeW2 > 1 && vm.SpectrogramDurationSeconds > 0) {
                    var tBrush = (IBrush?)this.FindResource("RvTextSecondaryBrush") ?? Brushes.Gray;
                    foreach (var sec in ComputeDesiredTimeTicks(vm.SpectrogramDurationSeconds, timeW2)) {
                        var x = sec / vm.SpectrogramDurationSeconds * timeW2;
                        timeTicksHost.Children.Add(new Rectangle { Width = 1, Height = 5, Fill = tBrush, Opacity = 0.85, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Math.Max(0, x - 0.5), 0, 0, 0), Tag = "TimeDynMarker", IsHitTestVisible = false });
                        timeLabelsHost.Children.Add(new TextBlock { Text = FormatTimeLabel(sec), FontSize = 11, Foreground = tBrush, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Math.Max(0, x - 16), 0, 0, 0), Tag = "TimeDynMarker", IsHitTestVisible = false });
                    }
                }
            }
        } finally { _isUpdatingFreqLabels = false; }
    }

    private static List<double> ComputeDesiredFreqTicks(double maxF, double contentHeightPx)
    {
        var result = new List<double>();
        if (maxF <= 1000 || contentHeightPx <= 1) return result;
        var maxLabels = contentHeightPx < 360 ? 5 : 11;
        var targetLabels = contentHeightPx < 360 ? 5 : 10;
        var minSpacingPx = 22.0; var edgeGuardPx = 14.0;
        var candidates = new double[] { 1000, 2000, 4000, 5000, 10000, 20000 };
        var chosenStep = 0.0; var chosenCount = -1; var chosenScore = int.MaxValue;
        foreach (var step in candidates)
        {
            if (step >= maxF) continue;
            var spacingPx = step / maxF * contentHeightPx;
            if (spacingPx < minSpacingPx) continue;
            var count = 0;
            for (var f = step; f < maxF - 1; f += step)
            {
                var y = (1.0 - (f / maxF)) * contentHeightPx;
                if (y < edgeGuardPx || y > contentHeightPx - edgeGuardPx) continue;
                count++;
            }
            if (count <= 0 || count > maxLabels) continue;
            var score = Math.Abs(count - targetLabels);
            if (chosenStep <= 0 || score < chosenScore || (score == chosenScore && count > chosenCount) || (score == chosenScore && count == chosenCount && step < chosenStep))
            { chosenStep = step; chosenCount = count; chosenScore = score; }
        }
        if (chosenStep <= 0)
        {
            foreach (var step in candidates.Reverse()) { if (step >= maxF) continue; if (step / maxF * contentHeightPx < 18.0) continue; chosenStep = step; break; }
        }
        if (chosenStep <= 0) chosenStep = maxF <= 30000 ? 5000 : 10000;
        for (var f = chosenStep; f < maxF - 1; f += chosenStep)
        {
            var y = (1.0 - (f / maxF)) * contentHeightPx;
            if (y < edgeGuardPx || y > contentHeightPx - edgeGuardPx) continue;
            result.Add(f);
        }
        result.Sort((a, b) => b.CompareTo(a));
        if (result.Count > maxLabels) result = result.Take(maxLabels).ToList();
        return result;
    }

    private static string FormatFrequencyLabel(double hz)
    {
        var khz = Math.Round(hz / 1000.0);
        return string.Format(CultureInfo.InvariantCulture, "{0:0} kHz", khz);
    }
}







