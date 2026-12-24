using System;
using System.Collections.Generic;
using Avalonia.Input;
using Ironmantle.ViewModels;

namespace Ironmantle.Services;

/// <summary>Turns Wrayth's key names and macro actions into Ironmantle's.</summary>
public static class WraythKeys
{
    private static readonly Dictionary<string, Key> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["`"] = Key.Oem3,
        ["\\"] = Key.Oem5,
        ["-"] = Key.OemMinus,
        ["="] = Key.OemPlus,
        ["["] = Key.OemOpenBrackets,
        ["]"] = Key.OemCloseBrackets,
        [";"] = Key.OemSemicolon,
        ["'"] = Key.OemQuotes,
        [","] = Key.OemComma,
        ["."] = Key.OemPeriod,
        ["/"] = Key.OemQuestion,
        ["Esc"] = Key.Escape,
        ["Page Up"] = Key.PageUp,
        ["Page Down"] = Key.PageDown,
        ["Backspace"] = Key.Back,
        ["Keypad ."] = Key.Decimal,
        ["Keypad /"] = Key.Divide,
        ["Keypad *"] = Key.Multiply,
        ["Keypad -"] = Key.Subtract,
        ["Keypad +"] = Key.Add,
        ["Keypad Enter"] = HotkeyFormatter.NumPadEnter
    };

    /// <summary>Wrayth's built-in actions that Ironmantle can do too.</summary>
    private static readonly HashSet<string> BuiltIns = new(StringComparer.OrdinalIgnoreCase)
    {
        "{HistoryPrev}", "{HistoryNext}", "{RepeatLast}", "{RepeatSecondToLast}", "{PauseScript}",
        "{BufferTop}", "{BufferBottom}", "{LineUp}", "{LineDown}",
        "{HighlightsDialog}", "{MacrosDialog}", "{ImportDialog}"
    };

    public static bool IsBuiltIn(string action) => BuiltIns.Contains(action);

    public static bool TryParseKey(string text, out Key key, out KeyModifiers modifiers)
    {
        modifiers = KeyModifiers.None;
        var rest = text.Trim();

        // Peel modifiers off the front only: "Ctrl-Keypad -" ends in a dash of its own.
        while (true)
        {
            if (Peel("Ctrl-"))
            {
                modifiers |= KeyModifiers.Control;
            }
            else if (Peel("Alt-"))
            {
                modifiers |= KeyModifiers.Alt;
            }
            else if (Peel("Shift-"))
            {
                modifiers |= KeyModifiers.Shift;
            }
            else
            {
                break;
            }
        }

        if (Named.TryGetValue(rest, out key))
        {
            return true;
        }

        var name = rest.Length == 1 && char.IsDigit(rest[0]) ? "D" + rest
            : rest.StartsWith("Keypad ", StringComparison.OrdinalIgnoreCase) ? "NumPad" + rest[7..]
            : rest.Replace(" ", string.Empty, StringComparison.Ordinal);

        // Enum.TryParse would also take a bare number as a key code.
        return !char.IsDigit(name.Length > 0 ? name[0] : '0') && Enum.TryParse(name, ignoreCase: true, out key);

        bool Peel(string prefix)
        {
            if (rest.Length <= prefix.Length || !rest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            rest = rest[prefix.Length..];
            return true;
        }
    }

    public static bool TryConvertAction(string action, out string converted)
    {
        converted = action;
        if (string.IsNullOrWhiteSpace(action))
        {
            return false;
        }

        if (action.Trim() is ['{', ..] builtIn)
        {
            converted = builtIn.Equals("{Rest}", StringComparison.OrdinalIgnoreCase) ? "\\xrest\\r" : builtIn;
            return converted[0] == '\\' || IsBuiltIn(builtIn);
        }

        // Without this, a half-typed command would be glued to the front of the macro. Macros that
        // only insert text keep what you typed, which is their point.
        if (action.Contains("\\r", StringComparison.OrdinalIgnoreCase) && !action.StartsWith("\\x", StringComparison.OrdinalIgnoreCase))
        {
            converted = "\\x" + action;
        }

        return true;
    }
}
