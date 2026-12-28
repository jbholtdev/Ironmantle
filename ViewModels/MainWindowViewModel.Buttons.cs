using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input;
using Ironmantle.Models;

namespace Ironmantle.ViewModels;

/// <summary>The two bars of action buttons, and the keys that press them.</summary>
public sealed partial class MainWindowViewModel
{
    public const string FirstBar = "actions";
    public const string SecondBar = "actions2";

    /// <summary>A button, a key or the look of a bar changed.</summary>
    public event Action? ButtonsChanged;

    public void ButtonsWereChanged()
    {
        QueueHudSave();
        RefreshVisibleKeyBindings();
        ButtonsChanged?.Invoke();
    }

    /// <summary>Gives a button its key, and takes that key from any other button.</summary>
    public void SetButtonKey(HotButton button, Key key, KeyModifiers modifiers)
    {
        modifiers = HotkeyFormatter.Normalize(modifiers);
        if (key != Key.None)
        {
            foreach (var other in Hud.Bar.Buttons.Concat(Hud.SecondBar.Buttons).Where(other => other.Key == key && other.Modifiers == modifiers))
            {
                other.SetKey(Key.None, KeyModifiers.None);
            }
        }

        button.SetKey(key, modifiers);
        ButtonsWereChanged();
    }

    /// <summary>What a key already does, for whoever is about to give it to a button. Null if nothing.</summary>
    public string? KeyUse(Key key, KeyModifiers modifiers, HotButton button)
    {
        modifiers = HotkeyFormatter.Normalize(modifiers);
        if (Hud.Bar.Buttons.Concat(Hud.SecondBar.Buttons).FirstOrDefault(other => other != button && other.Key == key && other.Modifiers == modifiers) is { } taken)
        {
            return $"The button \"{taken.Label}\" has this key now. Saving moves it here.";
        }

        return ResolveBinding(key, modifiers) is { } binding ? $"Key bindings has this key too: {binding.ActionText.Trim()}. The button goes first while its bar is open." : null;
    }

    /// <summary>
    /// The commands in a button, in order. As in a key binding, \r ends one and \x drops what is before it,
    /// but the last one needs no \r.
    /// </summary>
    public static IReadOnlyList<string> CommandsIn(string text) =>
        text.Replace(@"\r", "\n", StringComparison.OrdinalIgnoreCase)
            .Split('\n', '\r')
            .Select(line => line[(line.LastIndexOf(@"\x", StringComparison.OrdinalIgnoreCase) is var at and >= 0 ? at + 2 : 0)..].Trim())
            .Where(line => line.Length > 0)
            .ToList();

    /// <summary>Sends everything in a button, one after the other.</summary>
    public async Task PressAsync(string text)
    {
        foreach (var command in CommandsIn(text))
        {
            await SubmitAsync(command);
        }
    }

    /// <summary>A click on a button, or its key.</summary>
    public Task PressAsync(HotButton button) => button.IsScript ? ToggleScriptAsync(button.Command) : PressAsync(button.Command);

    /// <summary>The bars that are open, each with the buttons it shows.</summary>
    private IEnumerable<HotButton> OpenButtons() =>
        new[] { (Id: FirstBar, Hud.Bar), (Id: SecondBar, Bar: Hud.SecondBar) }.Where(bar => Hud.Layout.Contains(bar.Id)).SelectMany(bar => bar.Bar.Shown);

    /// <summary>The button this key presses. Those of a bar that is not open do nothing.</summary>
    private HotButton? ButtonFor(Key key, KeyModifiers modifiers)
    {
        modifiers = HotkeyFormatter.Normalize(modifiers);
        return OpenButtons()
            .FirstOrDefault(button => key != Key.None && button.Key == key && button.Modifiers == modifiers && !string.IsNullOrWhiteSpace(button.Command));
    }
}
