using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Ironmantle.Controls;
using Ironmantle.Models;

namespace Ironmantle.Views;

/// <summary>Panels that running scripts put here.</summary>
public sealed partial class HudView
{
    private const string ScriptShelf = "From scripts";

    private void WatchScriptPanels()
    {
        _vm.PanelsAsked = AnswerScript;
        _vm.ScriptPanelOpened += OnScriptPanelOpened;
        _vm.ScriptPanelClosed += OnScriptPanelClosed;
        foreach (var panel in _vm.ScriptPanels)
        {
            OnScriptPanelOpened(panel);
        }
    }

    /// <summary>Any panel, by its id, its title, or for a script's panel the id the script gave it.</summary>
    private HudPanel? FindPanel(string name)
    {
        bool Is(string text) => text.Equals(name, StringComparison.OrdinalIgnoreCase);
        return _panels.Values.FirstOrDefault(panel => Is(panel.Id))
               ?? _panels.Values.FirstOrDefault(panel => Is(panel.Title))
               ?? _panels.Values.FirstOrDefault(panel => panel.Id.StartsWith("script:", StringComparison.Ordinal) && (Is(panel.Id["script:".Length..]) || Is(panel.Id[(panel.Id.IndexOf('/') + 1)..])))
               ?? _panels.Values.FirstOrDefault(panel => panel.Id.StartsWith("window:", StringComparison.Ordinal) && name.Length > 2 && panel.Title.StartsWith(name, StringComparison.OrdinalIgnoreCase));
    }

    private IReadOnlyList<PanelInfo> AnswerScript(string? name, string? act)
    {
        PanelInfo About(HudPanel panel) => new(panel.Id, panel.Title, panel.Shelf, _dock.IsOpen(panel.Id), _dock.IsShowing(panel.Id), _vm.Hud.Layout.Floating.ContainsKey(panel.Id));
        if (name is null)
        {
            return _panels.Values.Select(About).ToList();
        }

        if (FindPanel(name) is not { } panel)
        {
            return [];
        }

        switch (act)
        {
            case "open":
                _dock.Open(panel.Id);
                break;
            case "close":
                _dock.Close(panel.Id);
                break;
            case "dock":
                _dock.DockAgain(panel.Id);
                break;
            case "popup" when panel.Id != "story":
                _dock.PopUp(panel.Id);
                break;
        }

        RefreshPicker();
        return [About(panel)];
    }

    private void OnScriptPanelOpened(ScriptPanel panel)
    {
        _dock.AddPanel(new HudPanel(panel.Id, panel.Title, ScriptShelf, panel.Script.Length == 0 ? "From a script" : panel.Script[0] == '#' ? $"From {panel.Script}" : $"From ;{panel.Script}", PanelShape.Fit, () => new ScriptPanelView(panel)) { PopUpSize = new Size(panel.Width, 0), Closed = panel.ClosedByPlayer }, panel.PopUp || _vm.Hud.PopUpPanels);
        RefreshPicker();
    }

    private void OnScriptPanelClosed(ScriptPanel panel)
    {
        // Its place in the layout stays for the next time the script runs.
        _dock.RemovePanel(panel.Id);
        RefreshPicker();
    }

    /// <summary>Another character's layout may not have a place yet for a panel that is already here.</summary>
    private void PlaceScriptPanels()
    {
        foreach (var panel in _vm.ScriptPanels.Where(panel => !_dock.IsOpen(panel.Id)))
        {
            _dock.Open(panel.Id);
        }

        PlaceLichWindows();
    }

    private void RefreshPicker()
    {
        if (_picker.IsVisible)
        {
            FillPicker();
        }
    }
}
