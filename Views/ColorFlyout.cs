using System;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Ironmantle.Views;

/// <summary>Any colour at all: a field to point in, red, green and blue sliders, and a box for the code.</summary>
internal static class ColorFlyout
{
    /// <summary>The colour is handed on as #RRGGBB as soon as the mouse rests, so what it is for can be seen changing.</summary>
    public static void Show(Control at, Color start, Action<string> pick)
    {
        var view = new ColorView
        {
            Color = start,
            IsAlphaEnabled = false,
            IsAlphaVisible = false,
            IsColorPaletteVisible = false,
            IsAccentColorsVisible = false,
            Width = 330
        };
        var picked = start;
        var given = start;
        void Give()
        {
            if (given != picked)
            {
                given = picked;
                pick($"#{picked.R:X2}{picked.G:X2}{picked.B:X2}");
            }
        }

        var rest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        rest.Tick += (_, _) =>
        {
            rest.Stop();
            Give();
        };
        view.ColorChanged += (_, e) =>
        {
            picked = e.NewColor;
            rest.Stop();
            rest.Start();
        };
        var flyout = new Flyout { Content = view, Placement = PlacementMode.Top };
        flyout.FlyoutPresenterClasses.Add("iron");
        flyout.Closed += (_, _) =>
        {
            rest.Stop();
            Give();
        };
        flyout.ShowAt(at);
    }
}
