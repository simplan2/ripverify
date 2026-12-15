using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;
using RipVerify.App.ViewModels;

namespace RipVerify.App.Views;

public partial class MainWindow : Window
{
    //private const double SpectrumModeLabelCollapseWidth = 880;
    private static readonly string[] SpectrumAudioPatterns = { "*.flac", "*.wav", "*.ape", "*.wv", "*.mp3" };
    private static readonly string[] AllFilesPatterns = { "*.*" };
    private MainWindowViewModel? _subscribedViewModel;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DropEvent, DropHandler);
        AddHandler(DragDrop.DragOverEvent, DragOverHandler);
        //SizeChanged += (_, _) => UpdateModeSpectrumLabelVisibility();
        //UpdateModeSpectrumLabelVisibility();

        if (this.FindControl<Button>("AddItemsButton") is { } addItems)
        {
            addItems.Click += OpenFolder_Click;
        }
        if (this.FindControl<MenuItem>("OpenSettingsMenuItem") is { } openSettings)
        {
            openSettings.Click += OpenSettings_Click;
        }

        if (this.FindControl<MenuItem>("OpenAboutMenuItem") is { } openAbout)
        {
            openAbout.Click += OpenAbout_Click;
        }


        if (this.FindControl<Border>("EmptyDropPlaceholder") is { } empty)
        {
            empty.PointerPressed += DropArea_PointerPressed;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.OpenSettingsRequested -= OnOpenSettingsRequested;
            _subscribedViewModel = null;
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            _subscribedViewModel = viewModel;
            viewModel.OpenSettingsRequested += OnOpenSettingsRequested;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (e.Key == Key.O && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            _ = OpenActionAsync(vm);
        }
        else if (e.Key == Key.OemComma && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            _ = OpenSettingsAsync();
        }
        else if (e.Key == Key.F5)
        {
            e.Handled = true;
            if (vm.IsVerificationMode)
            {
                vm.ReverifySelectedCommand.Execute(null);
            }
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (vm.IsDetailVisible)
            {
                vm.BackToDashboardCommand.Execute(null);
            }
        }
    }

    private bool IsDropInQueueArea(object? source)
    {
        var area = this.FindControl<Border>("DropArea");
        if (area is null) return true;
        if (source is not Control control) return false;

        var current = control;
        while (current is not null)
        {
            if (ReferenceEquals(current, area)) return true;
            if (ReferenceEquals(current, this)) break;
            current = current.Parent as Control;
        }
        return false;
    }

    //private void UpdateModeSpectrumLabelVisibility()
    //{
    //    if (this.FindControl<TextBlock>("ModeSpectrumLabelText") is { } label)
    //    {
    //        label.IsVisible = Bounds.Width >= SpectrumModeLabelCollapseWidth;
    //    }
    //}

    private void DragOverHandler(object? sender, DragEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.IsVerificationMode && !IsDropInQueueArea(e.Source))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        e.DragEffects = DragDropEffects.Copy;
    }

    private async void DropHandler(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (vm.IsSpectrumMode)
        {
            return;
        }

        if (!IsDropInQueueArea(e.Source))
        {
            return;
        }

        var paths = new List<string>();
        var files = e.DataTransfer.TryGetFiles();
        if (files is not null)
        {
            foreach (var file in files)
            {
                var path = file.TryGetLocalPath();
                if (!string.IsNullOrEmpty(path))
                {
                    paths.Add(path);
                }
            }
        }

        await vm.AddDroppedPathsAsync(paths);
    }

    private async void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            await OpenActionAsync(vm);
        }
    }

    private async void DropArea_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            await OpenActionAsync(vm);
        }
    }

    private async void OpenSettings_Click(object? sender, RoutedEventArgs e)
    {
        await OpenSettingsAsync();
    }

    private async void OpenAbout_Click(object? sender, RoutedEventArgs e)
    {
        await OpenAboutAsync();
    }

    private void BatchList_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainWindowViewModel vm && vm.SelectedItem is not null)
        {
            vm.OpenDetailCommand.Execute(vm.SelectedItem);
            e.Handled = true;
        }
    }

    private async Task OpenActionAsync(MainWindowViewModel vm)
    {
        if (vm.IsSpectrumMode)
        {
            await OpenSpectrumFileAsync(vm);
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = vm.OpenFolderText,
            AllowMultiple = true
        });

        var paths = folders
            .Select(folder => folder.TryGetLocalPath())
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => path!)
            .ToList();

        await vm.AddDroppedPathsAsync(paths);
    }

    private async Task OpenSpectrumFileAsync(MainWindowViewModel vm)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = vm.Spectrum.OpenFileText,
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
            await vm.Spectrum.AnalyzeFileAsync(path);
        }
    }

    private static string? FindFirstSupportedAudioPath(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (File.Exists(path) && SpectrumViewModel.IsSupportedAudioFile(path))
            {
                return path;
            }
        }

        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) continue;
            try
            {
                var first = Directory.EnumerateFiles(path)
                    .FirstOrDefault(p => SpectrumViewModel.IsSupportedAudioFile(p));
                if (first is not null) return first;
            }
            catch
            {
            }
        }

        return null;
    }

    private async void OnOpenSettingsRequested(object? sender, EventArgs e)
    {
        await OpenSettingsAsync();
    }

    private async Task OpenSettingsAsync()
    {
        if (Application.Current is not global::RipVerify.App.App app || app.ServiceProvider is null)
        {
            return;
        }

        var viewModel = app.ServiceProvider.GetRequiredService<SettingsViewModel>();
        var window = new SettingsView { DataContext = viewModel };
        await window.ShowDialog(this);

        if (DataContext is MainWindowViewModel mainViewModel)
        {
            await mainViewModel.RefreshPreflightAsync();
        }
    }

    private async Task OpenAboutAsync()
    {
        if (Application.Current is not global::RipVerify.App.App app || app.ServiceProvider is null)
        {
            return;
        }

        var viewModel = app.ServiceProvider.GetRequiredService<AboutViewModel>();
        var window = new AboutView { DataContext = viewModel };
        await window.ShowDialog(this);
    }
}



