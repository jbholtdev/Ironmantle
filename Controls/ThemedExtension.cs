using System;
using Avalonia.Media;

namespace Ironmantle.Controls;

/// <summary>
/// A colour of the theme, for XAML: {hud:Themed #54482D}, or {hud:Themed #2A3038-#191D23} from top to bottom. It is written
/// as it is in Iron and brass.
/// </summary>
public sealed class ThemedExtension(string color)
{
    public IBrush ProvideValue()
    {
        var ends = color.Split('-');
        return (ends.Length == 2 ? Services.Themes.Find(ends[0], ends[1], across: false) : Services.Themes.Find(color))
            ?? throw new ArgumentException($"{color} is not a colour of the theme.");
    }
}
