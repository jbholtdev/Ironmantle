using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Ironmantle.Models;

namespace Ironmantle.Controls;

/// <summary>
/// The launch groups of one Quick play character: a tick for each group there is, and a box to add another. Changes
/// go to the character at once; the login screen saves them when the pop-up closes.
/// </summary>
public sealed class GroupPicker : StackPanel
{
    public static readonly StyledProperty<IReadOnlyList<LaunchGroup>?> GroupsProperty =
        AvaloniaProperty.Register<GroupPicker, IReadOnlyList<LaunchGroup>?>(nameof(Groups));

    private readonly StackPanel _ticks = new();
    private readonly TextBox _name = new() { Watermark = "New group", MinWidth = 0 };
    private readonly Button _add = new() { Content = "Add group", Margin = new Thickness(6, 0, 0, 0), IsEnabled = false };
    private bool _filling;

    public GroupPicker()
    {
        Spacing = 6;
        _add.Classes.Add("iron-primary");
        _add.Click += (_, _) => AddTyped();
        // Not TextChanged, which comes a moment later: too late if the next click saves.
        _name.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty)
            {
                return;
            }

            _add.IsEnabled = QuickLogin.ReadGroups(_name.Text).Count > 0;
            Store();
        };
        _name.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            e.Handled = true;
            if (_add.IsEnabled)
            {
                AddTyped();
            }
            else
            {
                this.FindLogicalAncestorOfType<Popup>()?.Close();
            }
        };
        DockPanel.SetDock(_add, Dock.Right);
        Children.Add(new ScrollViewer { MaxHeight = 200, Content = _ticks });
        Children.Add(new DockPanel { Children = { _add, _name } });
    }

    public IReadOnlyList<LaunchGroup>? Groups
    {
        get => GetValue(GroupsProperty);
        set => SetValue(GroupsProperty, value);
    }

    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        Fill();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GroupsProperty || change.Property == DataContextProperty)
        {
            Fill();
        }
    }

    private void Fill()
    {
        if (DataContext is not QuickLogin quick)
        {
            return;
        }

        _filling = true;
        _ticks.Children.Clear();
        _name.Text = string.Empty;
        foreach (var name in (Groups ?? []).Select(group => group.Name).Union(quick.Groups, StringComparer.OrdinalIgnoreCase))
        {
            AddTick(name, quick.Groups.Contains(name, StringComparer.OrdinalIgnoreCase));
        }

        _filling = false;
    }

    private void AddTick(string name, bool on)
    {
        var tick = new CheckBox { Tag = name, Content = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis }, IsChecked = on, MinHeight = 28 };
        ToolTip.SetTip(tick, name);
        tick.IsCheckedChanged += (_, _) => Store();
        _ticks.Children.Add(tick);
    }

    private void AddTyped()
    {
        var names = QuickLogin.ReadGroups(_name.Text);
        _filling = true;
        foreach (var name in names)
        {
            if (_ticks.Children.OfType<CheckBox>().FirstOrDefault(tick => name.Equals(tick.Tag as string, StringComparison.OrdinalIgnoreCase)) is { } there)
            {
                there.IsChecked = true;
            }
            else
            {
                AddTick(name, on: true);
            }
        }

        _name.Text = string.Empty;
        _filling = false;
        Store();
        _name.Focus();
        (_ticks.Children.LastOrDefault() as Control)?.BringIntoView();
    }

    /// <summary>A name still in the box counts too, so clicking away without pressing Add does not lose it.</summary>
    private void Store()
    {
        if (!_filling && DataContext is QuickLogin quick)
        {
            var ticked = _ticks.Children.OfType<CheckBox>().Where(tick => tick.IsChecked == true).Select(tick => (string)tick.Tag!);
            quick.GroupText = string.Join(", ", ticked.Concat(QuickLogin.ReadGroups(_name.Text)));
        }
    }
}
