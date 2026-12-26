using System;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Ironmantle.Controls;

/// <summary>
/// Taking a control out of a window takes the keyboard away from it, even when it is put right back. While
/// panels are rebuilt this remembers what you were typing in, and gives it the keyboard again when disposed.
/// </summary>
internal sealed class KeptFocus : IDisposable
{
    private static int _moving;

    private readonly TopLevel? _window;
    private readonly Control? _control;
    private readonly (int Start, int End, int Caret) _selection;

    public KeptFocus(Control within)
    {
        _moving++;
        _window = TopLevel.GetTopLevel(within);
        if (_window?.FocusManager?.GetFocusedElement() is Control control && within.IsVisualAncestorOf(control))
        {
            _control = control;
            if (control is TextBox box)
            {
                _selection = (box.SelectionStart, box.SelectionEnd, box.CaretIndex);
            }
        }
    }

    /// <summary>The keyboard is only gone for a moment, so nobody has finished typing.</summary>
    public static bool IsMoving => _moving > 0;

    public void Dispose()
    {
        try
        {
            if (_control is null || _control.IsFocused || !ReferenceEquals(TopLevel.GetTopLevel(_control), _window))
            {
                return;
            }

            _control.Focus();
            if (_control is TextBox box)
            {
                box.CaretIndex = _selection.Caret;
                (box.SelectionStart, box.SelectionEnd) = (_selection.Start, _selection.End);
            }
        }
        finally
        {
            _moving--;
        }
    }
}
