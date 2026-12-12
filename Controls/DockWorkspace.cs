using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;
using Dock.Settings;

namespace AvaloniaFrontend.Controls;

internal sealed class DockWorkspace : DockControl
{
    private readonly Factory _factory = new() { HideToolsOnClose = true, HideDocumentsOnClose = true };
    private readonly RootDock _root;
    private readonly IDockable[] _panes;
    private readonly Dictionary<IDockable, MenuItem> _viewItems = [];
    private TopLevel? _previewOwner;

    protected override Type StyleKeyOverride => typeof(DockControl);

    public DockWorkspace(string group, IDock layout, params IDockable[] panes)
        : this(group, layout, fixedPanels: false, panes)
    {
    }

    public DockWorkspace(string group, IDock layout, bool fixedPanels, params IDockable[] panes)
    {
        _panes = panes;
        _root = new RootDock
        {
            Id = group, DockGroup = group, EnableGlobalDocking = !fixedPanels,
            VisibleDockables = [layout], DefaultDockable = layout, ActiveDockable = layout
        };
        if (fixedPanels)
        {
            Classes.Add("inspection-panels");
            foreach (var dock in Descendants(_root))
            {
                dock.EnableGlobalDocking = false;
                dock.CanDrag = false;
                dock.CanDrop = false;
                dock.CanFloat = false;
            }
        }
        foreach (var pane in panes) pane.DockGroup = group;
        DockProperties.SetDockGroup(this, group);
        Factory = _factory;
        InitializeFactory = true;
        _factory.InitLayout(_root);
        Layout = _root;

        _factory.DockableHidden += (_, e) =>
        {
            UpdateViewItems();
            if (e.Dockable?.Owner is IRootDock { Window: { Owner: not null } window } floating)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (window.Owner is not null && !Descendants(floating).Any(item => item is IDocument or ITool) &&
                        !_panes.Any(item => _factory.IsDockablePinned(item, floating)))
                        _factory.RemoveWindow(window);
                });
            }
        };
        _factory.DockableRestored += (_, _) => UpdateViewItems();
        _factory.WindowRemoved += (_, _) => UpdateViewItems();
    }

    public static Document Document(string id, string title, Control content) => new()
        { Id = id, Title = title, Context = content, CanPin = false };

    public static Tool Tool(string id, string title, Control content) => new()
        { Id = id, Title = title, Context = content };

    public static Tool FixedPanel(string id, string title, Control content) => new()
    {
        Id = id, Title = title, Context = content,
        CanClose = false, CanFloat = false, CanDrag = false, CanDrop = false
    };

    public static DocumentDock Documents(IDockable active, params IDockable[] panes) => new()
    {
        VisibleDockables = [.. panes], ActiveDockable = active, DefaultDockable = active,
        CloseButtonShowMode = DocumentCloseButtonShowMode.Always, EnableGlobalDocking = true
    };

    public static ToolDock Tools(IDockable pane, Alignment alignment, double proportion = double.NaN) => new()
    {
        Alignment = alignment, Proportion = proportion, VisibleDockables = [pane],
        ActiveDockable = pane, DefaultDockable = pane, EnableGlobalDocking = true
    };

    public static ProportionalDock Split(Orientation orientation, params IDock[] groups)
    {
        var split = new ProportionalDock { Orientation = orientation, VisibleDockables = [], EnableGlobalDocking = true };
        foreach (var group in groups)
        {
            if (split.VisibleDockables.Count > 0) split.VisibleDockables.Add(new ProportionalDockSplitter());
            split.VisibleDockables.Add(group);
        }
        return split;
    }

    public void SetViewMenu(MenuItem menu)
    {
        foreach (var pane in _panes)
        {
            var item = new MenuItem { Header = pane.Title, ToggleType = MenuItemToggleType.CheckBox, IsChecked = IsShown(pane) };
            item.Click += (_, _) => SetVisible(pane, item.IsChecked);
            _viewItems.Add(pane, item);
        }
        menu.ItemsSource = _viewItems.Values.ToArray();
    }

    public void ShowPane(IDockable pane) => SetVisible(pane, true);

    public void ObservePaneClosed(IDockable pane, Action closed)
    {
        void CheckAfterLayoutChange() => Dispatcher.UIThread.Post(() =>
        {
            if (!IsShown(pane)) closed();
        });

        _factory.DockableHidden += (_, args) =>
        {
            if (args.Dockable == pane) CheckAfterLayoutChange();
        };
        _factory.WindowRemoved += (_, _) => CheckAfterLayoutChange();
    }

    private void SetVisible(IDockable pane, bool visible)
    {
        if (visible)
        {
            if (!IsShown(pane)) RestorePane(pane);
            _factory.SetActiveDockable(pane);
            if (_factory.IsDockablePinned(pane)) _factory.PreviewPinnedDockable(pane);
            if (_factory.FindRoot(pane)?.Window?.Host is Window host) host.Activate();
        }
        else if (IsShown(pane))
        {
            _factory.CloseDockable(pane);
        }
        UpdateViewItems();
    }

    private void RestorePane(IDockable pane)
    {
        if (pane.Owner is RootDock hidden && hidden.HiddenDockables?.Contains(pane) == true)
        {
            if (pane.OriginalOwner is IDock previous && IsAttached(previous))
            {
                _factory.RestoreDockable(pane);
                return;
            }
            hidden.HiddenDockables.Remove(pane);
        }
        else if (pane.Owner is IDock oldDock)
        {
            oldDock.VisibleDockables?.Remove(pane);
        }

        // A native floating window destroys its host when closed. Put its panels back in a live group.
        pane.OriginalOwner = null;
        var group = Descendants(_root).FirstOrDefault(dock => pane is Document ? dock is DocumentDock : dock is ToolDock);
        if (group is null)
        {
            group = pane is Document ? new DocumentDock() : new ToolDock { Alignment = Alignment.Right };
            group.EnableGlobalDocking = true;
            var primary = _root.VisibleDockables?.OfType<IDock>().FirstOrDefault();
            if (primary is null) _factory.AddDockable(_root, group);
            else _factory.SplitToDock(primary, group, DockOperation.Right);
        }
        _factory.AddDockable(group, pane);
    }

    private static IEnumerable<IDock> Descendants(IDock dock) =>
        (dock.VisibleDockables ?? []).OfType<IDock>().SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private bool IsShown(IDockable pane) => _factory.IsDockablePinned(pane, _root) ||
        pane.Owner is IDock owner && owner.VisibleDockables?.Contains(pane) == true && IsAttached(owner);

    private bool IsAttached(IDock dock)
    {
        while (dock is not IRootDock && dock.Owner is IDock parent && parent.VisibleDockables?.Contains(dock) == true)
            dock = parent;
        return dock == _root || dock is IRootDock root && root.Window?.Owner is IDock owner && owner != dock && IsAttached(owner);
    }

    private void UpdateViewItems()
    {
        foreach (var (pane, item) in _viewItems) item.IsChecked = IsShown(pane);
    }

    public void CloseFloatingWindows() => _root.ExitWindows.Execute(null);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!Classes.Contains("inspection-panels")) return;
        _previewOwner = TopLevel.GetTopLevel(this);
        _previewOwner?.AddHandler(PointerPressedEvent, DismissPreviewOnOutsideClick, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _previewOwner?.RemoveHandler(PointerPressedEvent, DismissPreviewOnOutsideClick);
        _previewOwner = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void DismissPreviewOnOutsideClick(object? sender, PointerPressedEventArgs e)
    {
        if (_root.PinnedDock?.ActiveDockable is null || e.Source is not Visual source) return;
        if (source.GetSelfAndVisualAncestors().Any(visual => visual switch
            {
                PinnedDockControl preview => ReferenceEquals(preview.DataContext, _root),
                ToolPinItemControl tab => tab.DataContext is IDockable pane && _panes.Contains(pane),
                _ => false
            })) return;
        _factory.HidePreviewingDockables(_root);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _root.PinnedDock is not null)
        {
            _factory.HidePreviewingDockables(_root);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}

// Dock templates can be recreated when moving between native windows. The pane owns the actual view.
internal sealed class DockPanePresenter(Control view) : ContentControl
{
    protected override Type StyleKeyOverride => typeof(ContentControl);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (view.Parent is DockPanePresenter previous && previous != this) previous.Content = null;
        Content = view;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Content = null;
    }
}

public sealed class VerticalDockTitleConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string title ? string.Join("\n", title.EnumerateRunes().Select(character => character.ToString())) : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
