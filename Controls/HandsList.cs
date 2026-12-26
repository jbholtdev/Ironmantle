using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ironmantle.Models;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>
/// What you hold, the spell you have ready and your RESERVE slots. Click a hand's icon to put away what it
/// holds, or to ready something when it is empty; right-click it to change the two commands. Right-click anywhere else
/// to choose the rows. A panel made too small cuts the last rows off.
/// </summary>
public sealed class HandsList(GameState game, Func<HudSettings> settings, Action<string> send, Action save) : HudWidget(game, HudTopic.Hands)
{
    private const double Row = 21;
    private const double IconWidth = 28;

    private static readonly IBrush Lit = HudTheme.Solid("#2B333D");

    // A small pouch.
    private static readonly ArtShape[] Pouch =
    [
        new("M6 7 C2 10 1 18 10 18 C19 18 18 10 14 7 Z", "#8A5A2B", "#4F3114", 1.2, true, false, 0, false),
        new("M6.5 6.5 L4.5 2.5 L8 3.8 L10 2 L12 3.8 L15.5 2.5 L13.5 6.5 Z", "#A8743C", "#4F3114", 1.1, true, false, 0, false),
        new("M5.8 7 L14.2 7", null, "#F0D48A", 1.8, true, false, 0, false)
    ];

    private Hand? _hover;

    private enum Hand
    {
        Left,
        Right
    }

    protected override Size MeasureOverride(Size available) => new(Finite(available.Width, 240), (Row * Rows().Count) + 4);

    /// <summary>The hands always come first: their place decides which one a click means.</summary>
    private List<(string Tag, string Value, ArtShape[] Art)> Rows()
    {
        var hidden = settings().HiddenHandRows;
        List<(string, string, ArtShape[])> rows = [("Left", Game.LeftHand, HudArt.Left), ("Right", Game.RightHand, HudArt.Right)];
        if (!hidden.Contains("spell"))
        {
            rows.Add(("Prep", Game.PreparedSpell, HudArt.Prep));
        }

        for (var i = 0; i < Game.Reserve.Count; i++)
        {
            if (!hidden.Contains(ReserveRow(i)))
            {
                rows.Add(($"Res {i + 1}", Game.Reserve[i], Pouch));
            }
        }

        return rows;
    }

    private static string ReserveRow(int index) => $"reserve{index + 1}";

    public override void Render(DrawingContext context)
    {
        // Empty space must take the pointer too.
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        if (_hover is { } hand)
        {
            context.DrawRectangle(Lit, new Pen(HudTheme.Brass), new Rect(2.5, 2.5 + (Row * (int)hand), IconWidth - 3, Row - 1), 3, 3);
        }

        var rows = Rows();
        for (var i = 0; i < rows.Count; i++)
        {
            var mid = 2 + (Row * (i + 0.5));
            HudTheme.Art(context, rows[i].Art, 6, mid - 9.5, 0.95);
            HudTheme.Text(context, rows[i].Tag, HudTheme.Regular, 13, HudTheme.Dim, 32, mid);
            var empty = rows[i].Value.Length == 0;
            HudTheme.Text(context, empty ? "none" : rows[i].Value, HudTheme.Semi, 15, empty ? HudTheme.Dim : HudTheme.White, 71, mid, Bounds.Width - 77);
        }
    }

    private static Hand? At(Point at) =>
        at.X is < 0 or >= IconWidth ? null
        : (int)Math.Floor((at.Y - 2) / Row) switch { 0 => Hand.Left, 1 => Hand.Right, _ => null };

    private bool IsEmpty(Hand hand) => (hand == Hand.Left ? Game.LeftHand : Game.RightHand).Length == 0;

    private string CommandOf(Hand hand) => (hand, IsEmpty(hand)) switch
    {
        (Hand.Left, false) => settings().LeftHandCommand,
        (Hand.Left, true) => settings().LeftEquipCommand ?? HudSettings.ReadyLeft,
        (_, false) => settings().RightHandCommand,
        _ => settings().RightEquipCommand ?? HudSettings.ReadyRight
    };

    private void Hover(Hand? hand)
    {
        if (hand != _hover)
        {
            _hover = hand;
            Cursor = hand is null ? Cursor.Default : HudTheme.Hand;
            InvalidateVisual();
        }

        // What the hand holds can change under the pointer.
        var tip = hand is { } over ? $"{(IsEmpty(over) ? "Equip" : "Unequip")}: {CommandOf(over)}\nRight-click to change" : "Right-click to choose rows";
        if (!Equals(ToolTip.GetTip(this), tip))
        {
            ToolTip.SetTip(this, tip);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Hover(At(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var button = e.GetCurrentPoint(this).Properties;
        if (At(e.GetPosition(this)) is not { } hand)
        {
            if (button.IsRightButtonPressed)
            {
                ChooseRows();
                e.Handled = true;
            }

            return;
        }

        if (button.IsLeftButtonPressed)
        {
            send(CommandOf(hand));
            e.Handled = true;
        }
        else if (button.IsRightButtonPressed)
        {
            Edit(hand);
            e.Handled = true;
        }
    }

    /// <summary>Ticks for the spell and each reserve slot this character has.</summary>
    private void ChooseRows()
    {
        var mine = settings();
        var menu = new MenuFlyout();
        void Add(string title, string row)
        {
            var item = new MenuItem { Header = title, ToggleType = MenuItemToggleType.CheckBox, IsChecked = !mine.HiddenHandRows.Contains(row) };
            item.Click += (_, _) =>
            {
                if (!mine.HiddenHandRows.Remove(row))
                {
                    mine.HiddenHandRows.Add(row);
                }

                if (mine == settings())
                {
                    save();
                    Redraw();
                }
            };
            menu.Items.Add(item);
        }

        Add("Prepared spell", "spell");
        for (var i = 0; i < Game.Reserve.Count; i++)
        {
            Add($"Reserve {i + 1}", ReserveRow(i));
        }

        menu.ShowAt(this, showAtPointer: true);
    }

    private void Edit(Hand hand)
    {
        // The settings of the character it was opened for, should another log in meanwhile.
        var mine = settings();
        var left = hand == Hand.Left;
        var (usualUnequip, usualEquip) = left ? (HudSettings.StowLeft, HudSettings.ReadyLeft) : (HudSettings.StowRight, HudSettings.ReadyRight);
        var unequip = new TextBox { Text = left ? mine.LeftHandCommand : mine.RightHandCommand, Watermark = usualUnequip, MaxLength = 400 };
        var equip = new TextBox { Text = left ? mine.LeftEquipCommand : mine.RightEquipCommand, Watermark = usualEquip, MaxLength = 400 };
        ToolTip.SetTip(unequip, "Sent when this hand is holding something");
        ToolTip.SetTip(equip, "Sent when this hand is empty");
        var ok = new Button { Content = "Save", Classes = { "iron-primary" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var reset = new Button { Content = "Reset", Classes = { "iron" } };
        ToolTip.SetTip(reset, $"Back to {usualUnequip} and {usualEquip}");
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        Grid.SetColumn(reset, 1);
        actions.Children.AddRange([ok, reset]);

        TextBlock Label(string text) => new() { Text = text, Classes = { "field-label" } };
        var form = new StackPanel { Width = 270, Spacing = 4 };
        form.Children.AddRange([Label("Unequip"), unequip, Label("Equip"), equip, actions]);
        var flyout = new Flyout { Content = form, Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.FlyoutPresenterClasses.Add("iron");

        void Commit(string? unequipText, string? equipText)
        {
            unequipText = string.IsNullOrWhiteSpace(unequipText) ? usualUnequip : unequipText.Trim();
            equipText = string.IsNullOrWhiteSpace(equipText) ? usualEquip : equipText.Trim();
            if (left)
            {
                (mine.LeftHandCommand, mine.LeftEquipCommand) = (unequipText, equipText);
            }
            else
            {
                (mine.RightHandCommand, mine.RightEquipCommand) = (unequipText, equipText);
            }

            if (mine == settings())
            {
                save();
            }

            flyout.Hide();
        }

        ok.Click += (_, _) => Commit(unequip.Text, equip.Text);
        reset.Click += (_, _) => Commit(null, null);
        form.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.Source is TextBox)
            {
                Commit(unequip.Text, equip.Text);
                e.Handled = true;
            }
        };
        flyout.Opened += (_, _) =>
        {
            // The one a click would send now. The flyout picks the top one itself, so go after it.
            var first = IsEmpty(hand) ? equip : unequip;
            Dispatcher.UIThread.Post(() =>
            {
                first.Focus();
                first.SelectAll();
            });
        };
        flyout.ShowAt(this);
    }
}
