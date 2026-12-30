using System;
using Avalonia.Controls;
using Avalonia.Media;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>Shows what the game says about an item when you point at it, and asks for more from a right-click menu.</summary>
public static class ItemAbout
{
    private const string Hint = "Right-click for Recall, Inspect, Analyze and Read";

    /// <param name="first">What pointing at it asks.</param>
    /// <param name="free">False while nothing may be asked.</param>
    /// <param name="asked">Called when something was picked from the menu.</param>
    /// <param name="show">Opens the tip once the answer is there, for where the story is out of reach.</param>
    public static void Attach(Control part, ShopKeeper shop, ShopItem item, string? bagId, string first = "Recall", Func<bool>? free = null, Action? asked = null, bool show = false)
    {
        // A scroll's spells are what matters about it.
        first = ShopKeeper.IsScroll(item.Name) ? "Read" : first;
        var tip = new TextBlock { Text = shop.Told(item) ?? Hint, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
        ToolTip.SetTip(part, tip);
        ToolTip.SetShowDelay(part, 600);
        ToolTip.AddToolTipOpeningHandler(part, async (_, _) => tip.Text = (free?.Invoke() == false ? shop.Told(item) : await shop.PeekAsync(item, first)) ?? Hint);
        var menu = new MenuFlyout { Placement = PlacementMode.Pointer };
        foreach (var verb in new[] { "Recall", "Inspect", "Analyze", "Read" })
        {
            var entry = new MenuItem { Header = verb };
            entry.Click += async (_, _) =>
            {
                if (free?.Invoke() == false)
                {
                    return;
                }

                asked?.Invoke();
                await shop.AskAboutAsync(item, verb, bagId);
                if (show && shop.Told(item) is { } told && TopLevel.GetTopLevel(part) is not null)
                {
                    tip.Text = told;
                    ToolTip.SetIsOpen(part, true);
                }
            };
            menu.Items.Add(entry);
        }

        part.ContextFlyout = menu;
    }
}
