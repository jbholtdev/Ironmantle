using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>
/// Where key bindings are kept: one file for every character and one for each. Every open window uses the same
/// files, so a change is always made to what is in the file now, and a file another window wrote is read again.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string GlobalSet = "Global";
    private const string CharacterSet = "Character";

    private readonly record struct FileMark(string? Path, DateTime Time, long Length);

    // What each set's file looked like when it was last read.
    private readonly Dictionary<string, FileMark> _bindingMarks = [];

    /// <summary>Takes the picked rows of the list.</summary>
    public IRelayCommand<IList?> MoveKeyBindingsCommand { get; private set; } = null!;

    public IRelayCommand<IList?> CopyKeyBindingsCommand { get; private set; } = null!;

    public bool CanMoveKeyBindings => GetCharacterHotkeyProfilePath() is not null;

    public string OtherKeyBindingSet => IsGlobalShown ? GetHotkeyCharacterScope() ?? CharacterSet : GlobalSet;

    private bool IsGlobalShown => SelectedKeyBindingSet == GlobalSet;

    private void InitializeKeyBindingSets()
    {
        MoveKeyBindingsCommand = new RelayCommand<IList?>(picked => SendKeysToOtherSet(picked, move: true));
        CopyKeyBindingsCommand = new RelayCommand<IList?>(picked => SendKeysToOtherSet(picked, move: false));
    }

    private string? PathOfSet(string bindingSet) => bindingSet == GlobalSet ? GetGlobalHotkeyProfilePath() : GetCharacterHotkeyProfilePath();

    private static FileMark MarkOf(string? path)
    {
        var file = path is null ? null : new FileInfo(path);
        return file?.Exists == true ? new FileMark(path, file.LastWriteTimeUtc, file.Length) : new FileMark(path, default, -1);
    }

    /// <summary>Reads again whatever another window, or a change of character, has made out of date.</summary>
    public void RefreshKeyBindings()
    {
        var changed = false;
        foreach (var bindingSet in new[] { GlobalSet, CharacterSet })
        {
            if (!_bindingMarks.TryGetValue(bindingSet, out var known) || known != MarkOf(PathOfSet(bindingSet)))
            {
                changed |= LoadBindingSet(bindingSet);
            }
        }

        if (changed)
        {
            RefreshVisibleKeyBindings();
        }
    }

    /// <summary>False if the file is there but could not be read; the keys already loaded then stay as they are.</summary>
    private bool LoadBindingSet(string bindingSet)
    {
        var path = PathOfSet(bindingSet);
        if (_bindingMarks.TryGetValue(bindingSet, out var known) && known.Path != path)
        {
            // Another character's keys must not follow you.
            _allKeyBindings.RemoveAll(binding => binding.BindingSet == bindingSet);
        }

        var mark = MarkOf(path);
        try
        {
            var bindings = ReadBindingSet(bindingSet, path);
            _allKeyBindings.RemoveAll(binding => binding.BindingSet == bindingSet);
            _allKeyBindings.AddRange(bindings);
            _bindingMarks[bindingSet] = mark;
            return true;
        }
        catch (JsonException ex)
        {
            // Remembered, or it would be read and complained about at every key press.
            _bindingMarks[bindingSet] = mark;
            if (bindingSet == GlobalSet && !_allKeyBindings.Exists(binding => binding.BindingSet == GlobalSet))
            {
                _allKeyBindings.AddRange(DefaultKeyBindings());
            }

            AppendLines(StatusLines, WarningBrush, $"Unable to load {bindingSet.ToLowerInvariant()} hotkeys: {ex.Message}");
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Most likely another window is writing it: the next look will do.
            return false;
        }
    }

    private static List<HotkeyBindingViewModel> ReadBindingSet(string bindingSet, string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return bindingSet == GlobalSet ? DefaultKeyBindings() : [];
        }

        var bindings = new List<HotkeyBindingViewModel>();
        foreach (var saved in JsonSerializer.Deserialize<List<PersistedHotkeyBinding>>(File.ReadAllText(path), HotkeyJsonOptions) ?? [])
        {
            if (Enum.TryParse<Key>(saved.Key, ignoreCase: true, out var key))
            {
                Enum.TryParse<KeyModifiers>(saved.Modifiers, ignoreCase: true, out var modifiers);
                bindings.Add(new HotkeyBindingViewModel(bindingSet, key, modifiers, saved.ActionText, saved.IsBuiltIn));
            }
        }

        return bindings;
    }

    /// <summary>
    /// Changes one set: reads its file, makes the change and writes it back. Throws rather than writing over a file
    /// it cannot read.
    /// </summary>
    private void ChangeBindingSet(string bindingSet, Action<List<HotkeyBindingViewModel>> change)
    {
        var path = PathOfSet(bindingSet) ?? throw new IOException("log a character in first");
        List<HotkeyBindingViewModel> bindings;
        try
        {
            bindings = ReadBindingSet(bindingSet, path);
        }
        catch (JsonException ex)
        {
            throw new IOException($"{path} is damaged ({ex.Message})", ex);
        }

        change(bindings);
        if (bindings.Count == 0)
        {
            // With no file, Global goes back to the standard keypad directions.
            File.Delete(path);
        }
        else
        {
            var saved = bindings
                .OrderBy(binding => binding.GestureDisplay, StringComparer.OrdinalIgnoreCase)
                .Select(binding => new PersistedHotkeyBinding(binding.Key.ToString(), binding.Modifiers.ToString(), binding.ActionText, binding.IsBuiltIn));
            AppPaths.WriteWhole(path, JsonSerializer.Serialize(saved.ToList(), HotkeyJsonOptions));
        }

        LoadBindingSet(bindingSet);
    }

    /// <summary>The same for the page: says what went wrong instead of throwing.</summary>
    private bool TryChangeBindings(Action change)
    {
        try
        {
            change();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SayKeys(WarningBrush, $"The key bindings were not saved: {ex.Message}");
            return false;
        }
        finally
        {
            RefreshVisibleKeyBindings();
        }
    }

    private static List<HotkeyBindingViewModel> Picked(IList? rows, HotkeyBindingViewModel? otherwise)
    {
        var picked = rows?.OfType<HotkeyBindingViewModel>().ToList() ?? [];
        return picked.Count == 0 && otherwise is not null ? [otherwise] : picked;
    }

    /// <summary>
    /// Moves or copies keys between Global and the character. A key the other set uses for something else is left
    /// alone in both, so nobody loses a key they set up on purpose.
    /// </summary>
    private void SendKeysToOtherSet(IList? rows, bool move)
    {
        var picked = Picked(rows, SelectedHotkeyBinding);
        if (picked.Count == 0)
        {
            SayKeys(WarningBrush, "Pick the keys first. Ctrl or Shift and a click picks more than one, Ctrl+A picks all.");
            return;
        }

        var from = SelectedKeyBindingSet;
        var to = IsGlobalShown ? CharacterSet : GlobalSet;
        var toName = OtherKeyBindingSet;
        var arrived = new List<HotkeyBindingViewModel>();
        var kept = new List<HotkeyBindingViewModel>();
        if (!TryChangeBindings(() =>
            {
                // Added there before it is taken from here: a failure in between leaves two, not none.
                ChangeBindingSet(to, bindings =>
                {
                    foreach (var binding in picked)
                    {
                        var there = bindings.Find(other => other.Matches(binding.Key, binding.Modifiers));
                        // The standard keypad directions are nobody's choice, so they give way.
                        if (there is not null && there.ActionText != binding.ActionText && !there.IsBuiltIn)
                        {
                            kept.Add(binding);
                            continue;
                        }

                        bindings.RemoveAll(other => other.Matches(binding.Key, binding.Modifiers));
                        bindings.Add(new HotkeyBindingViewModel(to, binding.Key, binding.Modifiers, binding.ActionText, binding.IsBuiltIn));
                        arrived.Add(binding);
                    }
                });
                if (move && arrived.Count > 0)
                {
                    ChangeBindingSet(from, bindings => bindings.RemoveAll(binding => arrived.Exists(gone => gone.Matches(binding.Key, binding.Modifiers))));
                }
            }))
        {
            return;
        }

        var message = $"{(move ? "Moved" : "Copied")} {Keys(arrived.Count)} to {toName}.";
        if (kept.Count > 0)
        {
            message += $" Left alone because {toName} uses them for something else: {string.Join(", ", kept.Take(6).Select(binding => binding.GestureDisplay))}{(kept.Count > 6 ? $" and {kept.Count - 6} more" : string.Empty)}.";
        }

        SayKeys(kept.Count > 0 ? WarningBrush : PositiveBrush, message);
    }

    private static string Keys(int count) => count == 1 ? "1 key" : $"{count} keys";

    private string _keyBindingNote = string.Empty;

    public string KeyBindingNote
    {
        get => _keyBindingNote;
        private set => SetProperty(ref _keyBindingNote, value);
    }

    private void SayKeys(Avalonia.Media.IBrush brush, string message)
    {
        KeyBindingNote = message;
        StatusLine = message;
        AppendLines(StatusLines, brush, message);
    }

    /// <summary>What the list says beside a key that the other set has too.</summary>
    private string NoteFor(HotkeyBindingViewModel binding)
    {
        var other = _allKeyBindings.Find(item => item.BindingSet != binding.BindingSet && item.Matches(binding.Key, binding.Modifiers));
        return other is null ? string.Empty
            : binding.BindingSet == GlobalSet ? $"{GetHotkeyCharacterScope()} uses their own: {other.ActionText}"
            : $"used instead of Global: {other.ActionText}";
    }
}
