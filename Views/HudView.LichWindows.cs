using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Ironmantle.Controls;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>Windows that Lich scripts open themselves, each in a panel of its own.</summary>
public sealed partial class HudView
{
    private void WatchLichWindows()
    {
        var all = _vm.LichWindows;
        all.Wanted = id => _vm.Hud.WrapWindows && !_vm.Hud.LooseWindows.Contains(id);
        all.Opened += window =>
        {
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var panel = new HudPanel(window.Id, window.Title, ScriptShelf, "A Lich script's window", PanelShape.Grow, () => new WindowPane(window, all))
            {
                HeaderTools = () => LetGoButton(window),

                // The strip with the buttons is on top of it.
                PopUpSize = new Size(window.Size.Width / scale, (window.Size.Height / scale) + 24)
            };
            var asked = _finder is not null && window.Title.StartsWith(_finder, System.StringComparison.Ordinal);
            _finder = asked ? null : _finder;
            _dock.AddPanel(panel, asked || _vm.Hud.PopUpPanels);
            RefreshPicker();
        };
        all.Closed += window =>
        {
            _dock.RemovePanel(window.Id);
            RefreshPicker();
        };
        all.Renamed += window => _dock.Retitle(window.Id, window.Title);
    }

    // The only thing there is to do with one, so it needs no menu.
    private Button LetGoButton(LichWindow window) =>
        HudTheme.LetGoButton($"Let go of {window.Title}", "Let go: make this an ordinary window again. Panels, From scripts puts it back.", () =>
        {
            _vm.Hud.LooseWindows.Add(window.Id);
            _vm.LichWindows.LetGo(window);
            _vm.QueueHudSave();
        });

    private Button LooseRow(string id)
    {
        var button = HudTheme.FlatButton($"Put \"{id["window:".Length..]}\" in a panel again", () =>
        {
            _vm.Hud.LooseWindows.Remove(id);
            _vm.QueueHudSave();
            _vm.LichWindows.TakeBack();
            FillPicker();
        }, "hud-choice");
        button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        return button;
    }

    private void SetPopUp(bool on)
    {
        _vm.Hud.PopUpPanels = on;
        _vm.QueueHudSave();
    }

    private void SetWrap(bool on)
    {
        _vm.Hud.WrapWindows = on;
        _vm.QueueHudSave();
        if (!on)
        {
            _vm.LichWindows.Here.ToList().ForEach(_vm.LichWindows.LetGo);
        }

        _vm.LichWindows.TakeBack();
    }

    private void PlaceLichWindows()
    {
        foreach (var window in _vm.LichWindows.Here.Where(window => !_dock.IsOpen(window.Id)).ToList())
        {
            _dock.Open(window.Id);
        }
    }

    /// <summary>Closing the panel closes the window, as its own X would.</summary>
    private void CloseLichWindows()
    {
        foreach (var window in _vm.LichWindows.Here.Where(window => _panels.ContainsKey(window.Id) && !_dock.IsOpen(window.Id)).ToList())
        {
            window.AskToClose();

            // A script can refuse. Then it is an ordinary window, not one nobody can find.
            DispatcherTimer.RunOnce(() =>
            {
                if (_vm.LichWindows.Here.Contains(window) && !_dock.IsOpen(window.Id))
                {
                    _vm.LichWindows.LetGo(window);
                }
            }, System.TimeSpan.FromSeconds(3));
        }
    }
}
