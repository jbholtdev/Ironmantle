using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;

namespace Ironmantle.Controls;

/// <summary>Shows or hides a side dock: a small window whose left or right part is filled while the dock is open.</summary>
public sealed class DockButton
{
    private readonly string _side;
    private readonly Rectangle _part;

    public DockButton(bool left, Action click)
    {
        _side = left ? "left" : "right";
        _part = new Rectangle
        {
            Width = 6,
            Stroke = HudTheme.Parchment,
            StrokeThickness = 1.3,
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right
        };
        Button = HudTheme.FlatButton(string.Empty, click);
        Button.Content = new Panel
        {
            Width = 17,
            Height = 13,
            Children = { new Rectangle { Stroke = HudTheme.Parchment, StrokeThickness = 1.3 }, _part }
        };
        AutomationProperties.SetName(Button, left ? "Left dock" : "Right dock");
    }

    public Button Button { get; }

    public void Show(bool open)
    {
        _part.Fill = open ? HudTheme.Gold : HudTheme.Clear;
        ToolTip.SetTip(Button, $"{(open ? "Hide" : "Show")} the {_side} dock");
    }
}
