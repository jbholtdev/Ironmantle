using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        _place = new PlaceKeeper(this);
        DataContextChanged += (_, _) => AttachHud();
        AddHandler(KeyDownEvent, Window_OnKeyDown, RoutingStrategies.Tunnel);

        Activated += (_, _) =>
        {
            (DataContext as MainWindowViewModel)?.ReadChangedSettings();
            Dispatcher.UIThread.Post(() =>
            {
                if (IsActive && PlayingNow)
                {
                    Hud?.Dock.TypeAgain();
                }
            });
        };

        // Typing anywhere in the game goes to the command line.
        AddHandler(TextInputEvent, Window_OnTextInput, RoutingStrategies.Tunnel);
    }

    private readonly PlaceKeeper _place;
    private readonly List<ScriptEditorWindow> _editors = [];
    private HelpWindow? _help;

    /// <summary>Tests put something else here.</summary>
    internal Action<nint> Flash { get; set; } = TaskbarFlash.Start;

    public HudView? Hud { get; private set; }

    private void AttachHud()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        // Opened for a character, it can start in the right place instead of moving there at login.
        _place.Use(viewModel.RequestedQuickCharacter);
        viewModel.HudLoaded += () => _place.Use(viewModel.HudCharacter);
        Hud = new HudView(viewModel);
        Hud.CommandBox.AddHandler(KeyDownEvent, CommandBox_OnKeyDown, RoutingStrategies.Tunnel);

        // Typing while reading a detached Story still goes through the one command box,
        // including its history, hotkeys, selection and Enter handler.
        Hud.Dock.StoryWindowOpened = story =>
        {
            story.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (!PlayingNow || e.Source is not Visual source || GetTopLevel(source) != story || e.Key == Key.F4 && e.KeyModifiers == KeyModifiers.Alt)
                {
                    return;
                }

                if (e.Key is not (Key.PageUp or Key.PageDown or Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt))
                {
                    Activate();
                    Hud.CommandBox.Focus();
                }

                var key = new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = e.Key, KeyModifiers = e.KeyModifiers, PhysicalKey = e.PhysicalKey, KeySymbol = e.KeySymbol };
                Hud.CommandBox.RaiseEvent(key);
                e.Handled = key.Handled;
            }, RoutingStrategies.Tunnel);
            story.AddHandler(TextInputEvent, (_, e) =>
            {
                if (!PlayingNow || string.IsNullOrEmpty(e.Text)) return;
                Activate();
                Hud.CommandBox.Focus();
                Hud.CommandBox.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Text = e.Text });
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
        };
        HudHost.Content = Hud;
        Login.UpdateHost.Content = Hud.LoginUpdateNotice;
        viewModel.AlertRaised += _ =>
        {
            // A panel in its own window counts as being in front.
            if (!IsActive && !OwnedWindows.Any(window => window.IsActive))
            {
                Flash(TryGetPlatformHandle()?.Handle ?? 0);
            }
        };
        viewModel.EditorRequested += path => OpenEditor(viewModel, path);
        viewModel.HelpRequested += place => ShowHelp(viewModel, place);
        viewModel.InventoryRequested += () => ShowInventory(viewModel);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainWindowViewModel.IsLoginOverlayVisible) or nameof(MainWindowViewModel.IsProfileOverlayVisible) or nameof(MainWindowViewModel.IsImportOverlayVisible) && PlayingNow)
            {
                Hud.CommandBox.Focus();
            }
        };
    }

    private bool PlayingNow => DataContext is MainWindowViewModel { IsLoginOverlayVisible: false, IsProfileOverlayVisible: false, IsImportOverlayVisible: false };

    private void Window_OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (Hud is null || !PlayingNow || FocusManager?.GetFocusedElement() is TextBox or ComboBox || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        var box = Hud.CommandBox;
        box.Focus();
        box.Text = (box.Text ?? string.Empty) + e.Text;
        box.CaretIndex = box.Text.Length;
        e.Handled = true;
    }

    /// <summary>
    /// Sees keys before the command box does, so arrows, Home and keypad keys can be bound. Must mark
    /// the key handled before the first await, or the character it types lands in the box as well.
    /// </summary>
    private async void Window_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Hud is null || !PlayingNow || DataContext is not MainWindowViewModel viewModel || e.Source is not Visual source || GetTopLevel(source) != this)
        {
            return;
        }

        var box = Hud.CommandBox;
        if (FocusManager?.GetFocusedElement() is { } focused && focused != box && (focused is TextBox or MenuItem || (focused is Visual part && Hud.IsInForm(part))))
        {
            return;
        }

        var key = HotkeyFormatter.KeyOf(e);
        if (key == Key.C && e.KeyModifiers == KeyModifiers.Control && string.IsNullOrEmpty(box.SelectedText) && Hud.CopySelection())
        {
            e.Handled = true;
            return;
        }

        if (key == Key.Escape && viewModel.HasTypedScript && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            e.Handled = true;
            if (e.KeyModifiers == KeyModifiers.Shift)
            {
                viewModel.PauseTypedScript();
            }
            else
            {
                viewModel.StopTypedScript();
            }

            return;
        }

        // Keypad Enter often means "repeat", but not when you have just typed something.
        var sending = key == HotkeyFormatter.NumPadEnter && e.KeyModifiers == KeyModifiers.None && !string.IsNullOrWhiteSpace(box.Text);
        if (!sending && viewModel.HasHotkey(key, e.KeyModifiers))
        {
            e.Handled = true;
            if (await viewModel.TryHandleHotkeyAsync(key, e.KeyModifiers, box.Text ?? string.Empty, box.CaretIndex) is { } execution && PlayingNow)
            {
                box.Focus();
                box.CaretIndex = execution.CaretIndex;
            }

            return;
        }

        if (e.KeyModifiers == KeyModifiers.None && key is Key.Up or Key.Down && box.IsFocused)
        {
            viewModel.RecallCommand(key == Key.Up ? -1 : 1);
            box.CaretIndex = box.Text?.Length ?? 0;
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers == KeyModifiers.None && Hud.TryKey(key))
        {
            e.Handled = true;
        }
    }

    internal HelpWindow? Help => _help;

    private InventoryWindow? _inventory;

    private void ShowInventory(MainWindowViewModel viewModel)
    {
        // A key or another character can ask for it while it is open.
        if (_inventory is not null)
        {
            _inventory.Activate();
            return;
        }

        var inventory = new InventoryWindow(viewModel.Packs, viewModel.Game, viewModel.Shop) { WindowStartupLocation = WindowStartupLocation.CenterOwner };
        if (Screens.ScreenFromWindow(this) is { } screen)
        {
            inventory.Width = Math.Clamp((screen.WorkingArea.Width / screen.Scaling) - 60, inventory.MinWidth, inventory.Width);
            inventory.Height = Math.Clamp((screen.WorkingArea.Height / screen.Scaling) - 60, inventory.MinHeight, inventory.Height);
        }

        _inventory = inventory;
        inventory.Closed += (_, _) => _inventory = null;
        _ = inventory.ShowDialog(this);
    }

    private void ShowHelp(MainWindowViewModel viewModel, string place)
    {
        if (_help is null)
        {
            _help = new HelpWindow(viewModel.OpenPage);
            if (Screens.ScreenFromWindow(this) is { } screen)
            {
                _help.Height = Math.Clamp((screen.WorkingArea.Height / screen.Scaling) - 60, _help.MinHeight, _help.Height);
            }

            _help.Closed += (_, _) => _help = null;
            Closed += (_, _) => _help?.Close();
            _help.Show();
        }
        else
        {
            if (_help.WindowState == WindowState.Minimized)
            {
                _help.WindowState = WindowState.Normal;
            }

            _help.Activate();
        }

        _help.Show(place);
    }

    private void OpenEditor(MainWindowViewModel viewModel, string path)
    {
        if (_editors.Find(open => open.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            existing.Activate();
            return;
        }

        var editor = new ScriptEditorWindow(path);
        editor.Saved += viewModel.LoadScripts;
        editor.HelpAsked += () => ShowHelp(viewModel, "csharp-scripts.md");
        editor.Closed += (_, _) => _editors.Remove(editor);
        _editors.Add(editor);
        editor.Show();
    }

    private void CommandBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift) || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (viewModel.SendCommandCommand.CanExecute(null))
        {
            viewModel.SendCommandCommand.Execute(null);
            e.Handled = true;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // An editor with unsaved work stays open and asks; this window waits for the answer.
        foreach (var editor in _editors.ToArray())
        {
            editor.Close();
        }

        if (_editors.Count > 0)
        {
            e.Cancel = true;
            base.OnClosing(e);
            return;
        }

        Hud?.Dock.CloseWindows();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is IDisposable disposable)
        {
            disposable.Dispose();
        }

        base.OnClosed(e);
    }
}
