using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;

namespace AvaloniaFrontend.Controls;

internal static class Ui
{
    private static readonly Dictionary<string, Bitmap> Icons = [];
    public static readonly FilePickerFileType Images = new("图像文件") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp"] };

    public static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

    public static IBrush Brush(string key) => (IBrush)Application.Current!.Resources[key]!;

    public static Button Button(string text, Action action, bool tool = false, string? glyph = null)
    {
        var button = new Button { Content = text };
        if (tool) button.Classes.Add("tool");
        if (glyph is not null)
        {
            button.Content = new TextBlock { Text = glyph, FontSize = 16, FontFamily = new FontFamily("Segoe UI Symbol"), HorizontalAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(button, text);
            AutomationProperties.SetName(button, text);
        }
        button.Click += (_, _) => action();
        return button;
    }

    public static Bitmap IconBitmap(string image)
    {
        if (!Icons.TryGetValue(image, out var bitmap))
        {
            using var stream = AssetLoader.Open(new Uri($"avares://AvaloniaFrontend/Assets/{image}.png"));
            Icons.Add(image, bitmap = new Bitmap(stream));
        }
        return bitmap;
    }

    public static Button Icon(string text, string image, Action action, int size = 17)
    {
        var button = Button(text, action, tool: true);
        button.Content = new Image { Source = IconBitmap(image), Width = size, Height = size };
        Tip(button, text);
        return button;
    }

    public static void Tip(Control control, string text)
    {
        ToolTip.SetTip(control, text);
        AutomationProperties.SetName(control, text);
    }

    public static MenuItem Item(string header, Action? action = null)
    {
        var item = new MenuItem { Header = header };
        if (action is not null) item.Click += (_, _) => action();
        return item;
    }

    public static MenuItem Menu(string header, params object[] children) => new() { Header = header, ItemsSource = children };

    public static Separator Divider() => new() { Width = 1, Margin = new Thickness(5, 3), Background = Brush("DividerBrush"), Height = 18 };

    public static Border Bar(params Control[] controls) => new() { Classes = { "bar" }, Child = Row(controls) };

    public static WrapPanel Row(params Control[] controls)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 3 };
        foreach (var control in controls) panel.Children.Add(control);
        return panel;
    }

    public static Border Status(Control control) => new() { Classes = { "status" }, Child = control };

    public static Border Pane(string heading, Control body)
    {
        var title = Label(heading);
        title.Classes.Add("caption");
        var caption = new Border { Classes = { "caption" }, Child = title };
        return new Border { Classes = { "pane" }, Child = Frame(caption, body) };
    }

    public static DockPanel Frame(Control? top, Control body, Control? bottom = null)
    {
        var panel = new DockPanel();
        if (top is not null) { DockPanel.SetDock(top, Avalonia.Controls.Dock.Top); panel.Children.Add(top); }
        if (bottom is not null) { DockPanel.SetDock(bottom, Avalonia.Controls.Dock.Bottom); panel.Children.Add(bottom); }
        panel.Children.Add(body);
        return panel;
    }

    public static Grid Split(Control first, Control second, string firstSize, string secondSize, bool vertical = false)
    {
        var grid = new Grid();
        var splitter = new GridSplitter { ResizeDirection = vertical ? GridResizeDirection.Rows : GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        if (vertical)
        {
            grid.RowDefinitions = new RowDefinitions($"{firstSize},5,{secondSize}");
            Grid.SetRow(splitter, 1);
            Grid.SetRow(second, 2);
        }
        else
        {
            grid.ColumnDefinitions = new ColumnDefinitions($"{firstSize},5,{secondSize}");
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(second, 2);
        }
        grid.Children.Add(first);
        grid.Children.Add(splitter);
        grid.Children.Add(second);
        return grid;
    }

    public static Window Window(string title, Control? content, double width, double height) => new()
    {
        Title = title, Content = content, Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.CenterOwner
    };

    public static Window Owner(Control control) => (Window)TopLevel.GetTopLevel(control)!;

    public static Task<bool> Confirm(Window owner, string title, string message) =>
        Dialog(owner, title, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, () => true, 360);

    public static async Task Message(Window owner, string title, string message)
    {
        var dialog = Window(title, null, 370, 150);
        var ok = Button("确定", () => dialog.Close());
        ok.IsDefault = true;
        ok.IsCancel = true;
        var text = new TextBlock { Text = message, Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
        dialog.Content = Frame(null, text, new Border { Padding = new Thickness(12), Child = Row(ok), HorizontalAlignment = HorizontalAlignment.Right });
        await dialog.ShowDialog(owner);
    }

    public static Task<bool> Dialog(Window owner, string title, Control content, Func<bool> apply, double width = 380, double height = double.NaN)
    {
        var dialog = Window(title, null, width, height);
        if (double.IsNaN(height)) dialog.SizeToContent = SizeToContent.Height;
        dialog.CanResize = false;
        var ok = Button("确定", () => { if (apply()) dialog.Close(true); });
        ok.IsDefault = true;
        ok.Classes.Add("primary");
        var cancel = Button("取消", () => dialog.Close(false));
        cancel.IsCancel = true;
        var footer = new Border { Padding = new Thickness(12), Child = Row(ok, cancel), HorizontalAlignment = HorizontalAlignment.Right };
        dialog.Content = Frame(null, new Border { Padding = new Thickness(16), Child = content }, footer);
        return dialog.ShowDialog<bool>(owner);
    }

    public static Grid Form(params (string Label, Control Field)[] fields)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, RowSpacing = 7 };
        for (var i = 0; i < fields.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = Label(fields[i].Label);
            label.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(label, i);
            Grid.SetRow(fields[i].Field, i);
            Grid.SetColumn(fields[i].Field, 1);
            AutomationProperties.SetLabeledBy(fields[i].Field, label);
            grid.Children.Add(label);
            grid.Children.Add(fields[i].Field);
        }
        return grid;
    }

    public static ComboBox Combo(IEnumerable<string> values, int index = 0) => new()
        { ItemsSource = values.ToArray(), SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 100 };

    public static async Task<IStorageFile?> Open(Control control, string title, params FilePickerFileType[] types)
    {
        var result = await Owner(control).StorageProvider.OpenFilePickerAsync(new() { Title = title, FileTypeFilter = types });
        return result.FirstOrDefault();
    }

    public static Task<IStorageFile?> Save(Control control, string title, string name, string extension, params FilePickerFileType[] types) =>
        Owner(control).StorageProvider.SaveFilePickerAsync(new() { Title = title, SuggestedFileName = name, DefaultExtension = extension, FileTypeChoices = types });
}
