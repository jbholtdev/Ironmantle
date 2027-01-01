using System;
using Avalonia.Input;

namespace Ironmantle.ViewModels;

public enum ProfileSection
{
    Scripts,
    Highlights,
    KeyBindings,
    Aliases,
    Variables,
    Game,
    Themes,
    Logging,
    Backups,
    Flags,
    Advanced
}

public sealed class HotkeyBindingViewModel : ViewModelBase
{
    private string _actionText;

    public HotkeyBindingViewModel(string bindingSet, Key key, KeyModifiers modifiers, string actionText, bool isBuiltIn = false)
    {
        BindingSet = bindingSet;
        Key = key;
        Modifiers = HotkeyFormatter.Normalize(modifiers);
        _actionText = actionText;
        IsBuiltIn = isBuiltIn;
    }

    public string BindingSet { get; }

    public Key Key { get; }

    public KeyModifiers Modifiers { get; }

    public bool IsBuiltIn { get; }

    public string GestureDisplay => HotkeyFormatter.Format(Key, Modifiers);

    public string ActionText
    {
        get => _actionText;
        set => SetProperty(ref _actionText, value);
    }

    /// <summary>Set when the list is drawn: what the other set does with this key, if anything.</summary>
    public string Note { get; set; } = string.Empty;

    public bool HasNote => Note.Length > 0;

    public bool Matches(Key key, KeyModifiers modifiers)
    {
        return Key == key &&
               Modifiers == HotkeyFormatter.Normalize(modifiers);
    }
}

public sealed record HotkeyExecutionResult(string RemainingText, int CaretIndex);

internal static class HotkeyFormatter
{
    /// <summary>Avalonia reports both Enter keys as Enter. No real keyboard has a Separator key, so it stands in.</summary>
    public const Key NumPadEnter = Key.Separator;

    /// <summary>
    /// The key that was pressed, by its place on the keyboard for the number pad. With Num Lock off
    /// Windows calls keypad 8 "Up", which must not be mistaken for the arrow key.
    /// </summary>
    public static Key KeyOf(KeyEventArgs e) => e.PhysicalKey switch
    {
        >= PhysicalKey.NumPad0 and <= PhysicalKey.NumPad9 => Key.NumPad0 + (e.PhysicalKey - PhysicalKey.NumPad0),
        PhysicalKey.NumPadDecimal => Key.Decimal,
        PhysicalKey.NumPadEnter => NumPadEnter,
        _ => e.Key
    };

    public static KeyModifiers Normalize(KeyModifiers modifiers)
    {
        var normalized = KeyModifiers.None;
        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            normalized |= KeyModifiers.Control;
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            normalized |= KeyModifiers.Shift;
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            normalized |= KeyModifiers.Alt;
        }

        if (modifiers.HasFlag(KeyModifiers.Meta))
        {
            normalized |= KeyModifiers.Meta;
        }

        return normalized;
    }

    public static string Format(Key key, KeyModifiers modifiers)
    {
        var parts = new System.Collections.Generic.List<string>(4);
        var normalized = Normalize(modifiers);
        if (normalized.HasFlag(KeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (normalized.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (normalized.HasFlag(KeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (normalized.HasFlag(KeyModifiers.Meta))
        {
            parts.Add("Meta");
        }

        parts.Add(FormatKey(key));
        return string.Join(" + ", parts);
    }

    /// <summary>A key you type or edit with, so it cannot also press a button.</summary>
    public static bool IsTyping(Key key, KeyModifiers modifiers) =>
        (modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0 &&
        (key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or Key.Space or Key.Back or Key.Delete or Key.Enter or Key.Left or Key.Right or Key.Home or Key.End ||
         key.ToString().StartsWith("Oem", StringComparison.Ordinal));

    public static bool IsModifierOnly(Key key)
    {
        var keyName = key.ToString();
        return keyName.Contains("Shift", StringComparison.OrdinalIgnoreCase) ||
               keyName.Contains("Ctrl", StringComparison.OrdinalIgnoreCase) ||
               keyName.Contains("Control", StringComparison.OrdinalIgnoreCase) ||
               keyName.Contains("Alt", StringComparison.OrdinalIgnoreCase) ||
               keyName.Contains("Meta", StringComparison.OrdinalIgnoreCase) ||
               keyName.Contains("Win", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatKey(Key key)
    {
        return key switch
        {
            Key.NumPad0 => "Numpad 0",
            Key.NumPad1 => "Numpad 1",
            Key.NumPad2 => "Numpad 2",
            Key.NumPad3 => "Numpad 3",
            Key.NumPad4 => "Numpad 4",
            Key.NumPad5 => "Numpad 5",
            Key.NumPad6 => "Numpad 6",
            Key.NumPad7 => "Numpad 7",
            Key.NumPad8 => "Numpad 8",
            Key.NumPad9 => "Numpad 9",
            Key.Decimal => "Numpad .",
            Key.Divide => "Numpad /",
            Key.Multiply => "Numpad *",
            Key.Subtract => "Numpad -",
            Key.Add => "Numpad +",
            Key.Enter => "Enter",
            NumPadEnter => "Numpad Enter",
            Key.OemMinus => "-",
            Key.OemPlus => "=",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.OemSemicolon => ";",
            Key.OemQuotes => "'",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemTilde => "`",
            Key.OemPipe or Key.OemBackslash => "\\",
            Key.PageUp => "Page Up",
            Key.PageDown => "Page Down",
            _ => key.ToString().Replace("D0", "0", StringComparison.Ordinal)
                               .Replace("D1", "1", StringComparison.Ordinal)
                               .Replace("D2", "2", StringComparison.Ordinal)
                               .Replace("D3", "3", StringComparison.Ordinal)
                               .Replace("D4", "4", StringComparison.Ordinal)
                               .Replace("D5", "5", StringComparison.Ordinal)
                               .Replace("D6", "6", StringComparison.Ordinal)
                               .Replace("D7", "7", StringComparison.Ordinal)
                               .Replace("D8", "8", StringComparison.Ordinal)
                               .Replace("D9", "9", StringComparison.Ordinal)
        };
    }
}
