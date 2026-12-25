using System;
using System.Collections.Generic;
using Avalonia.Threading;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Panels from Lich scripts.</summary>
public sealed partial class MainWindowViewModel
{
    private readonly ScriptDoor _scriptDoor = new();
    private readonly List<ScriptPanel> _scriptPanels = [];

    /// <summary>Raised on the UI thread, as is the next one.</summary>
    public event Action<ScriptPanel>? ScriptPanelOpened;

    public event Action<ScriptPanel>? ScriptPanelClosed;

    /// <summary>Those that are here now.</summary>
    public IReadOnlyList<ScriptPanel> ScriptPanels => _scriptPanels;

    private void StartScriptDoor()
    {
        _scriptDoor.PanelOpened += panel => Dispatcher.UIThread.Post(() =>
        {
            // A script that restarted can be back before its old connection is seen to be gone.
            if (_scriptPanels.Find(old => old.Id == panel.Id) is { } before)
            {
                CloseScriptPanel(before);
            }

            _scriptPanels.Add(panel);
            ScriptPanelOpened?.Invoke(panel);
        });
        _scriptDoor.PanelClosed += panel => Dispatcher.UIThread.Post(() => CloseScriptPanel(panel));
        _scriptDoor.Start();
    }

    private void CloseScriptPanel(ScriptPanel panel)
    {
        if (_scriptPanels.Remove(panel))
        {
            ScriptPanelClosed?.Invoke(panel);
        }
    }
}
