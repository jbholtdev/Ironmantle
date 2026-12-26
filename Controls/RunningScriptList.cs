using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>Scripts that are running now, each with Restart and Kill. Asks Lich only while it is on screen.</summary>
public sealed class RunningScriptList : UserControl
{
    private readonly MainWindowViewModel _vm;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _empty = new() { Foreground = HudTheme.Dim, FontSize = 13, Margin = new Thickness(6, 2), TextWrapping = TextWrapping.Wrap };

    public RunningScriptList(MainWindowViewModel vm)
    {
        _vm = vm;
        var hidden = new CheckBox { Content = "Show hidden", IsChecked = vm.ShowHiddenScripts, Focusable = false, FontSize = 13, MinHeight = 0, Margin = new Thickness(6, 0) };
        ToolTip.SetTip(hidden, "Scripts that hide themselves from Lich's own list");
        hidden.IsCheckedChanged += (_, _) => vm.ShowHiddenScripts = hidden.IsChecked == true;
        DockPanel.SetDock(hidden, Dock.Bottom);
        var body = new StackPanel();
        body.Children.Add(_empty);
        body.Children.Add(_rows);
        var root = new DockPanel();
        root.Children.Add(hidden);
        root.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = root;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _vm.RunningScriptsChanged += Fill;
        Fill();
        _vm.WatchRunningScripts(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _vm.WatchRunningScripts(false);
        _vm.RunningScriptsChanged -= Fill;
        base.OnDetachedFromVisualTree(e);
    }

    private string? _shown;

    private void Fill()
    {
        _empty.IsVisible = _vm.RunningScripts.Count == 0;
        _empty.Text = _vm.IsThroughLich || !_vm.HasLich ? "No scripts running." : "Log in through Lich to see its scripts here.";

        // Rebuilding under the pointer would swallow a click on Kill.
        var now = string.Join('|', _vm.RunningScripts);
        if (now == _shown)
        {
            return;
        }

        _shown = now;
        _rows.Children.Clear();
        foreach (var script in _vm.RunningScripts)
        {
            _rows.Children.Add(Row(script));
        }
    }

    private Control Row(RunningScript script)
    {
        var name = new TextBlock
        {
            Text = script.Paused ? $"{script.Display} (paused)" : script.Display,
            Foreground = script.Paused ? HudTheme.Dim : HudTheme.White,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(6, 0)
        };
        var restart = HudTheme.FlatButton("Restart", () => _vm.RestartScript(script), "hud-choice");
        restart.IsEnabled = script.CanRestart;
        ToolTip.SetTip(restart, "Stops it and starts it again with the same options");
        var kill = HudTheme.FlatButton("Kill", () => _vm.KillScript(script), "hud-choice");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 4, Height = 26, Margin = new Thickness(0, 0, 4, 0) };
        Grid.SetColumn(restart, 1);
        Grid.SetColumn(kill, 2);
        row.Children.AddRange([name, restart, kill]);
        return row;
    }
}
