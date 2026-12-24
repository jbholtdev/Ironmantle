using System;
using System.Collections.Generic;
using System.Linq;
using Ironmantle.Controls;
using Ironmantle.Models;

namespace Ironmantle.ViewModels;

/// <summary>Dialogs from the game and from scripts: windows that stay in the docks, and forms you fill in and send.</summary>
public sealed partial class MainWindowViewModel
{
    private enum DialogPlace
    {
        Undecided,
        Panel,
        Form
    }

    private sealed class GameDialog(string id)
    {
        public string Id { get; } = id;

        public string Title { get; set; } = id;

        public FormView View { get; set; } = new();

        public DialogPlace Place { get; set; }

        public bool Asked { get; set; }

        /// <summary>You closed it. Later updates do not bring it back; the game opening it again does.</summary>
        public bool Shut { get; set; }
    }

    private static readonly TimeSpan FormWait = TimeSpan.FromSeconds(10);

    private readonly Dictionary<string, GameDialog> _dialogsById = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _formAskedAt;

    /// <summary>Show a form over the game: id, title, contents, and whether you asked for it just now.</summary>
    public event Action<string, string, FormView, bool>? FormShown;

    public event Action<string>? FormClosed;

    /// <summary>You closed a form without sending it.</summary>
    public void CloseForm(string id)
    {
        if (_dialogsById.TryGetValue(id, out var dialog))
        {
            dialog.Shut = true;
        }

        FormClosed?.Invoke(id);
    }

    private void InitializeForms()
    {
        _reader.DialogOpened += OnDialogOpened;
        _reader.DialogUpdated += OnDialogData;
        _reader.DialogRaised += id =>
        {
            if (_dialogsById.TryGetValue(id, out var dialog) && dialog.Shut)
            {
                dialog.Shut = false;
                ShowDialog(dialog, true);
            }
        };
        _reader.DialogClosed += id =>
        {
            if (_dialogsById.Remove(id))
            {
                FormClosed?.Invoke(id);
                ScriptWindowClosed?.Invoke(id);
            }
        };
        _reader.DialogText += (id, text) =>
        {
            var owners = _dialogsById.Values.Where(dialog => dialog.View.HasText(id)).ToList();
            owners.ForEach(dialog => dialog.View.AddText(id, text));
            if (owners.Count == 0 && text is not null)
            {
                AppendLines(FeedLines, PanelTextBrush, text);
            }
        };
    }

    private void ForgetForms()
    {
        foreach (var id in _dialogsById.Where(pair => pair.Value.Place == DialogPlace.Form).Select(pair => pair.Key).ToList())
        {
            FormClosed?.Invoke(id);
        }

        _dialogsById.Clear();
        _formAskedAt = default;
    }

    private bool TakeAsked()
    {
        var asked = DateTime.UtcNow - _formAskedAt < FormWait;
        _formAskedAt = default;
        return asked;
    }

    private void OnDialogOpened(LichTag tag)
    {
        var id = GetAttr(tag, "id");
        if (id.Length == 0)
        {
            return;
        }

        // Windows that belong to a side stay in a dock, unless you just picked one from a menu.
        var stays = GetAttr(tag, "resident") is "true" or "t";
        var asked = !stays && TakeAsked();
        var docked = !asked && (stays || GetAttr(tag, "location") is "left" or "right");
        if (!_dialogsById.TryGetValue(id, out var dialog) || dialog.Place != DialogPlace.Panel || asked)
        {
            if (dialog?.Place == DialogPlace.Panel)
            {
                ScriptWindowClosed?.Invoke(id);
            }

            dialog = _dialogsById[id] = NewDialog(id);
            dialog.Asked = asked;
            dialog.Place = docked ? DialogPlace.Panel : DialogPlace.Undecided;
        }

        dialog.Title = GetAttr(tag, "title") is { Length: > 0 } title ? DecodeEntities(title) : dialog.Title;
        dialog.Shut = false;
        dialog.View.Ask(ParseDoubleAttr(tag, "width", 0), ParseDoubleAttr(tag, "height", 0));
        if (dialog.Place == DialogPlace.Panel)
        {
            ShowDialog(dialog, true);
        }
    }

    private void OnDialogData(LichTag tag)
    {
        var id = GetAttr(tag, "id");
        if (id.Length == 0)
        {
            return;
        }

        var isNew = !_dialogsById.TryGetValue(id, out var dialog);
        if (dialog is null)
        {
            dialog = _dialogsById[id] = NewDialog(id);
            dialog.Asked = TakeAsked();
            dialog.Place = dialog.Asked ? DialogPlace.Undecided : DialogPlace.Panel;
        }

        dialog.View.Update(tag.Children, GetAttr(tag, "clear") is "t" or "true");
        if (dialog.Place == DialogPlace.Undecided && !dialog.View.IsEmpty)
        {
            dialog.Place = dialog.Asked || dialog.View.IsForm ? DialogPlace.Form : DialogPlace.Panel;
            ShowDialog(dialog, true);
        }
        else if (dialog.Place == DialogPlace.Panel && !dialog.Shut)
        {
            ShowDialog(dialog, isNew);
        }
    }

    private GameDialog NewDialog(string id)
    {
        var dialog = new GameDialog(id);
        dialog.View.Send += (command, echo) =>
        {
            if (echo.Length > 0)
            {
                AppendLines(FeedLines, LinkBrush, $"> {echo}");
            }

            _ = SendRawCommandAsync(command, appendLocalEcho: false);
        };
        dialog.View.CloseWanted += () =>
        {
            CloseForm(id);
            ScriptWindowClosed?.Invoke(id);
        };
        return dialog;
    }

    private void ShowDialog(GameDialog dialog, bool bringUp)
    {
        if (dialog.Place == DialogPlace.Form)
        {
            FormShown?.Invoke(dialog.Id, dialog.Title, dialog.View, dialog.Asked);
        }
        else if (dialog.Place == DialogPlace.Panel)
        {
            ScriptWindowChanged?.Invoke(dialog.Id, dialog.Title, dialog.View, bringUp);
        }
    }
}
