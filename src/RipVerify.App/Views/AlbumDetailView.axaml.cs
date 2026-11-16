using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using RipVerify.App.ViewModels;

namespace RipVerify.App.Views;

public partial class AlbumDetailView : UserControl
{
    public AlbumDetailView()
    {
        InitializeComponent();
        TrackList.AddHandler(InputElement.PointerPressedEvent, OnTrackListPointerPressed, RoutingStrategies.Tunnel);
    }

    private void OnTrackListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ListBox listBox ||
            listBox.SelectedItem is not TrackRowViewModel selected ||
            e.Source is not Control source)
        {
            return;
        }

        var item = source.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (item?.DataContext is TrackRowViewModel row && ReferenceEquals(row, selected))
        {
            listBox.SelectedItem = null;
            e.Handled = true;
        }
    }
}
