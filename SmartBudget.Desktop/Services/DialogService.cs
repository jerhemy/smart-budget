using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using SmartBudget.Desktop.ViewModels;
using SmartBudget.Desktop.Views;

namespace SmartBudget.Desktop.Services;

public interface IDialogService
{
    Task<bool> ShowTransactionEditorAsync(TransactionEditorViewModel editor);
    Task<bool> ShowCategorizeAsync(CategorizeViewModel categorize);
    Task<bool> ConfirmAsync(string title, string message);

    /// <summary>For actions that can't be undone: Enter and Esc both cancel.</summary>
    Task<bool> ConfirmDestructiveAsync(string title, string message, string actionText);
    Task ShowErrorAsync(string title, string message);

    /// <summary>Asks for a line of text. Returns null when cancelled.</summary>
    Task<string?> PromptAsync(string title, string message, string initialValue);
    Task<string?> PickFolderAsync(string title, string? startPath);
    Task<string?> PickFileAsync(string title, string fileTypeName, IReadOnlyList<string> patterns);

    /// <summary>Asks where to save a new file. Returns null when cancelled.</summary>
    Task<string?> SaveFileAsync(string title, string suggestedName, string fileTypeName, IReadOnlyList<string> patterns);
}

public sealed class DialogService(IClassicDesktopStyleApplicationLifetime desktop) : IDialogService
{
    private Window? Owner =>
        desktop.Windows.FirstOrDefault(w => w.IsActive) ?? desktop.MainWindow;

    public async Task<bool> ShowTransactionEditorAsync(TransactionEditorViewModel editor)
    {
        if (Owner is not { } owner) return false;
        var window = new TransactionEditorWindow { DataContext = editor };
        editor.CloseRequested += saved => window.Close(saved);
        return await window.ShowDialog<bool>(owner);
    }

    public async Task<bool> ShowCategorizeAsync(CategorizeViewModel categorize)
    {
        if (Owner is not { } owner) return false;
        var window = new CategorizeWindow { DataContext = categorize };
        categorize.CloseRequested += saved => window.Close(saved);
        return await window.ShowDialog<bool>(owner);
    }

    public async Task<bool> ConfirmAsync(string title, string message)
    {
        if (Owner is not { } owner) return false;
        return await new MessageWindow(title, message, "Yes", "No").ShowDialog<bool>(owner);
    }

    public async Task<bool> ConfirmDestructiveAsync(string title, string message, string actionText)
    {
        if (Owner is not { } owner) return false;
        return await new MessageWindow(title, message, actionText, "Cancel", cancelIsDefault: true).ShowDialog<bool>(owner);
    }

    public async Task ShowErrorAsync(string title, string message)
    {
        AppLog.Warn("Dialog", $"Error shown: {title}: {message}");
        if (Owner is not { } owner)
        {
            AppLog.Warn("Dialog", "No owner window; error dialog could not be displayed");
            return;
        }
        await new MessageWindow(title, message, "OK", null).ShowDialog<bool>(owner);
    }

    public async Task<string?> PromptAsync(string title, string message, string initialValue)
    {
        if (Owner is not { } owner) return null;
        return await new PromptWindow(title, message, initialValue).ShowDialog<string?>(owner);
    }

    /// <summary>Dialog title in the content area, in sentence case to match the designed dialogs.</summary>
    private static TextBlock Heading(string title)
    {
        var heading = new TextBlock { Text = title, FontSize = 18 };
        heading.Classes.Add("h1");
        return heading;
    }

    private sealed class PromptWindow : Window
    {
        public PromptWindow(string title, string message, string initialValue)
        {
            Title = title;
            Width = 440;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Classes.Add("dialog");

            var input = new TextBox { Text = initialValue, MaxLength = 80 };
            var ok = new Button { Content = "Save", IsDefault = true, MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center };
            ok.Classes.Add("primary");
            ok.Click += (_, _) => Close(input.Text);
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancel.Click += (_, _) => Close(null);

            Opened += (_, _) =>
            {
                input.Focus();
                input.SelectAll();
            };

            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(28, 24),
                Spacing = 12,
                Children =
                {
                    Heading(title),
                    new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    input,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Margin = new Avalonia.Thickness(0, 8, 0, 0),
                        Children = { ok, cancel },
                    },
                },
            };
        }
    }

    public async Task<string?> PickFolderAsync(string title, string? startPath)
    {
        if (Owner?.StorageProvider is not { } storage) return null;

        var options = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
        if (!string.IsNullOrWhiteSpace(startPath) && Directory.Exists(startPath))
            options.SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(startPath);

        var result = await storage.OpenFolderPickerAsync(options);
        return result.Count > 0 ? result[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFileAsync(string title, string fileTypeName, IReadOnlyList<string> patterns)
    {
        if (Owner?.StorageProvider is not { } storage) return null;

        var result = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(fileTypeName) { Patterns = patterns }],
        });
        return result.Count > 0 ? result[0].TryGetLocalPath() : null;
    }

    public async Task<string?> SaveFileAsync(string title, string suggestedName, string fileTypeName, IReadOnlyList<string> patterns)
    {
        if (Owner?.StorageProvider is not { } storage) return null;

        var result = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = Path.GetExtension(suggestedName).TrimStart('.'),
            FileTypeChoices = [new FilePickerFileType(fileTypeName) { Patterns = patterns }],
            ShowOverwritePrompt = true,
        });
        return result?.TryGetLocalPath();
    }

    /// <summary>Minimal cross-platform replacement for WinForms' MessageBox.</summary>
    private sealed class MessageWindow : Window
    {
        public MessageWindow(string title, string message, string okText, string? cancelText, bool cancelIsDefault = false)
        {
            Title = title;
            Width = 440;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Classes.Add("dialog");

            var ok = new Button { Content = okText, IsDefault = !cancelIsDefault, MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center };
            ok.Classes.Add(cancelIsDefault ? "danger" : "primary");
            ok.Click += (_, _) => Close(true);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { ok },
            };

            if (cancelText is not null)
            {
                var cancel = new Button { Content = cancelText, IsCancel = true, MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center };
                cancel.Click += (_, _) => Close(false);
                if (cancelIsDefault)
                {
                    cancel.IsDefault = true;
                    cancel.Classes.Add("primary");
                    Opened += (_, _) => cancel.Focus();
                }
                buttons.Children.Add(cancel);
            }

            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(28, 24),
                Spacing = 16,
                Children =
                {
                    Heading(title),
                    new SelectableTextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxHeight = 400 },
                    buttons,
                },
            };
        }
    }
}
