using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using AvaloniaFrontend.Controls;
using AvaloniaFrontend.Views;
using Dock.Avalonia.Controls;
using Dock.Model.Core;
using Dock.Settings;

namespace AvaloniaFrontend;

public sealed partial class App : Application
{
    public override void Initialize()
    {
        DockSettings.CloseFloatingWindowsOnMainWindowClose = true;
        AvaloniaXamlLoader.Load(this);
        DataTemplates.Insert(0, new FuncDataTemplate<IDockable>(
            pane => pane is { Context: Control }, (pane, _) => new DockPanePresenter((Control)pane.Context!)));
        InputElement.PointerEnteredEvent.AddClassHandler<ToolPinItemControl>((tab, _) =>
            DispatcherTimer.RunOnce(() =>
            {
                if (tab.IsPointerOver && tab.DataContext is IDockable { Factory: { } factory } pane &&
                    pane.DockGroup != DetectionWorkspace.DockGroup && pane.DockGroup != PlanWorkspace.DockGroup &&
                    factory.FindRoot(pane)?.PinnedDock?.ActiveDockable != pane)
                    factory.PreviewPinnedDockable(pane);
            }, TimeSpan.FromMilliseconds(230)));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
