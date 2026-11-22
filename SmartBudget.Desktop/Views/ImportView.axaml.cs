using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using SmartBudget.Desktop.ViewModels;

namespace SmartBudget.Desktop.Views;

public partial class ImportView : UserControl
{
    public ImportView()
    {
        InitializeComponent();

        DropZone.AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        DropZone.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        DropZone.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        DropZone.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private static string? GetDroppedPath(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath();

    private void OnDragEnter(object? sender, DragEventArgs e) => DropZone.Classes.Add("dragOver");

    private void OnDragLeave(object? sender, DragEventArgs e) => DropZone.Classes.Remove("dragOver");

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var path = GetDroppedPath(e);
        e.DragEffects = path is not null && ImportViewModel.IsAllowedFile(path)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropZone.Classes.Remove("dragOver");
        if (GetDroppedPath(e) is { } path && DataContext is ImportViewModel vm)
            await vm.LoadFileAsync(path);
    }
}
