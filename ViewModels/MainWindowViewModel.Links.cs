using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Right-click menus on links. The game decides what each one offers, so we ask it every time.</summary>
public sealed partial class MainWindowViewModel
{
    private static readonly TimeSpan MenuWait = TimeSpan.FromSeconds(4);

    private int _menuNumber;
    private (int Number, string ObjectId, string Noun, Action<IReadOnlyList<LinkMenuItem>> Show)? _menuAsked;

    /// <summary>Calls back with what can be done to an object: an empty list if nothing can, or no answer came.</summary>
    public void AskForMenu(string objectId, string noun, Action<IReadOnlyList<LinkMenuItem>> show)
    {
        if (_client?.IsConnected != true)
        {
            _menuAsked = null;
            show([]);
            return;
        }

        var number = ++_menuNumber;
        _menuAsked = (number, objectId, noun, show);
        _ = SendRawCommandAsync($"_menu #{objectId} {number}", appendLocalEcho: false);
        DispatcherTimer.RunOnce(() => AnswerMenu(number, []), MenuWait);
    }

    public void RunMenuItem(LinkMenuItem item)
    {
        if (item.Command.StartsWith("_dialog", StringComparison.Ordinal))
        {
            var asked = _formAskedAt = DateTime.UtcNow;
            DispatcherTimer.RunOnce(() =>
            {
                if (_formAskedAt == asked)
                {
                    AppendLines(FeedLines, WarningBrush, "The game has not sent a form. It may be your Dialogs flag, if that is off: see Menu > Game menu > Flags.");
                }
            }, MenuWait);
        }

        _ = SendRawCommandAsync(item.Command, appendLocalEcho: false);
    }

    private void InitializeLinks()
    {
        _reader.MenuRead += (number, offers) => AnswerMenu(number, offers);
        _reader.CommandListWanted += name =>
        {
            if (name == LinkCommands.ListName && _client?.IsConnected == true)
            {
                _ = SendRawCommandAsync($"_menu update {LinkCommands.Serial}", appendLocalEcho: false);
            }
        };
    }

    private void AnswerMenu(int number, IReadOnlyList<MenuOffer> offers)
    {
        // Only the newest question matters: you may have clicked something else since.
        if (_menuAsked is not { } asked || asked.Number != number)
        {
            return;
        }

        _menuAsked = null;
        asked.Show(LinkCommands.WithRecall(offers
            .Select(offer => offer.Command is { Length: > 0 } command
                ? new LinkMenuItem(offer.Text ?? command, command, int.MaxValue, [])
                : LinkCommands.ForMenu(offer.Code, asked.ObjectId, asked.Noun, offer.Noun))
            .OfType<LinkMenuItem>()
            .ToList(), asked.ObjectId, asked.Noun));
    }
}
