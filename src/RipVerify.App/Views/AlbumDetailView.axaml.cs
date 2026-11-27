using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using RipVerify.App.ViewModels;

namespace RipVerify.App.Views;

public partial class AlbumDetailView : UserControl
{
    public AlbumDetailView()
    {
        InitializeComponent();
    }

    private async void CopyLogButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AlbumDetailViewModel viewModel) return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;

        await clipboard.SetTextAsync(viewModel.RawLogText);
    }
}
