using System.Linq;
using Ironmantle.Controls;
using Ironmantle.Models;

namespace Ironmantle.Views;

/// <summary>Panels that running Lich scripts put here.</summary>
public sealed partial class HudView
{
    private const string ScriptShelf = "From scripts";

    private void WatchScriptPanels()
    {
        _vm.ScriptPanelOpened += OnScriptPanelOpened;
        _vm.ScriptPanelClosed += OnScriptPanelClosed;
        foreach (var panel in _vm.ScriptPanels)
        {
            OnScriptPanelOpened(panel);
        }
    }

    private void OnScriptPanelOpened(ScriptPanel panel)
    {
        _dock.AddPanel(new HudPanel(panel.Id, panel.Title, ScriptShelf, panel.Script.Length > 0 ? $"From ;{panel.Script}" : "From a script", PanelShape.Fit, () => new ScriptPanelView(panel)));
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
    }

    private void RefreshPicker()
    {
        if (_picker.IsVisible)
        {
            FillPicker();
        }
    }
}
