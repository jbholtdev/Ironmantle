using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>A highlight as the Highlights page lists it.</summary>
public sealed class HighlightRowViewModel(HighlightRule rule)
{
    public HighlightRule Rule { get; } = rule;

    public string Text => Rule.Text;

    public IBrush Foreground { get; } = HighlightEngine.Brush(rule.Color) ?? HudTheme.Ink;

    public IBrush Background { get; } = HighlightEngine.Brush(rule.Background) ?? HudTheme.Clear;

    public string Details => Describe(Rule);

    public static string Describe(HighlightRule rule)
    {
        var parts = new List<string>();
        if (rule.MatchesAsName)
        {
            parts.Add("name");
        }

        if (rule.WholeLine)
        {
            parts.Add("whole line");
        }

        if (rule.IgnoreCase && !rule.MatchesAsName)
        {
            parts.Add("any case");
        }

        if (!rule.WholeWord && !rule.MatchesAsName)
        {
            parts.Add("inside words");
        }

        if (rule.Sound is not null)
        {
            parts.Add(File.Exists(rule.Sound) ? "sound" : "sound missing");
        }

        return string.Join(", ", parts);
    }
}

/// <summary>Highlight rules: one list for every character and one for this character.</summary>
public sealed partial class MainWindowViewModel
{
    public const string AllCharacters = "All characters";

    private readonly HighlightEngine _highlighter = new();

    public HighlightEngine Highlighter => _highlighter;

    private string _highlightScope = AllCharacters;
    private HighlightRowViewModel? _selectedHighlight;
    private string _highlightText = string.Empty;
    private string _highlightColor = "#FFFF90";
    private string _highlightBackground = string.Empty;
    private string _highlightSound = string.Empty;
    private string _highlightFilter = string.Empty;
    private string _highlightNote = string.Empty;
    private bool _highlightPicksBackground;
    private bool _highlightWholeLine;
    private bool _highlightIsName;
    private bool _highlightIgnoreCase = true;
    private bool _highlightWholeWord = true;

    public ObservableCollection<string> HighlightScopes { get; } = [AllCharacters];

    public ObservableCollection<HighlightRowViewModel> HighlightRows { get; } = [];

    public IRelayCommand SaveHighlightCommand { get; private set; } = null!;

    public IRelayCommand RemoveHighlightCommand { get; private set; } = null!;

    public IRelayCommand PlayHighlightSoundCommand { get; private set; } = null!;

    public IRelayCommand NewHighlightCommand { get; private set; } = null!;

    public IRelayCommand<string?> PickHighlightColorCommand { get; private set; } = null!;

    public string[] HighlightSwatches { get; } =
    [
        "#FFFF90", "#FFCF66", "#FF6600", "#FF5050", "#FF66CC", "#BFAAFF", "#7DB4FF", "#66FFFF", "#7FE3CD", "#7FD694", "#FFFFFF", "#95A0AF"
    ];

    public string HighlightScope
    {
        get => _highlightScope;
        set
        {
            if (value is not null && SetProperty(ref _highlightScope, value))
            {
                ShowHighlights();
            }
        }
    }

    public HighlightRowViewModel? SelectedHighlight
    {
        get => _selectedHighlight;
        set
        {
            if (!SetProperty(ref _selectedHighlight, value))
            {
                return;
            }

            OnPropertyChanged(nameof(HasSelectedHighlight));
            if (value?.Rule is { } rule)
            {
                Fill(rule);
            }
        }
    }

    public bool HasSelectedHighlight => SelectedHighlight is not null;

    public string HighlightFilter
    {
        get => _highlightFilter;
        set
        {
            if (SetProperty(ref _highlightFilter, value ?? string.Empty))
            {
                ShowHighlights();
            }
        }
    }

    public string HighlightText
    {
        get => _highlightText;
        set
        {
            if (SetProperty(ref _highlightText, value))
            {
                OnPropertyChanged(nameof(HighlightSample));
            }
        }
    }

    public string HighlightColor
    {
        get => _highlightColor;
        set
        {
            if (SetProperty(ref _highlightColor, value))
            {
                OnPropertyChanged(nameof(HighlightSampleBrush));
            }
        }
    }

    public string HighlightBackground
    {
        get => _highlightBackground;
        set
        {
            if (SetProperty(ref _highlightBackground, value))
            {
                OnPropertyChanged(nameof(HighlightSampleBack));
            }
        }
    }

    /// <summary>The colour squares fill in the background rather than the text colour.</summary>
    public bool HighlightPicksBackground
    {
        get => _highlightPicksBackground;
        set => SetProperty(ref _highlightPicksBackground, value);
    }

    public string HighlightSound
    {
        get => _highlightSound;
        set => SetProperty(ref _highlightSound, value);
    }

    /// <summary>For every open window, so it is read afresh each time.</summary>
    public bool MuteSounds
    {
        get => Sounds.Muted;
        set
        {
            try
            {
                Sounds.Muted = value;
                HighlightNote = value ? "Highlight sounds are off in every window." : "Highlight sounds are on.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                HighlightNote = $"Could not save: {ex.Message}";
            }

            OnPropertyChanged();
        }
    }

    public void CheckMute() => OnPropertyChanged(nameof(MuteSounds));

    public bool HighlightWholeLine
    {
        get => _highlightWholeLine;
        set => SetProperty(ref _highlightWholeLine, value);
    }

    /// <summary>Matches a character's name only, never the same letters in ordinary words.</summary>
    public bool HighlightIsName
    {
        get => _highlightIsName;
        set => SetProperty(ref _highlightIsName, value);
    }

    public bool HighlightIgnoreCase
    {
        get => _highlightIgnoreCase;
        set => SetProperty(ref _highlightIgnoreCase, value);
    }

    public bool HighlightWholeWord
    {
        get => _highlightWholeWord;
        set => SetProperty(ref _highlightWholeWord, value);
    }

    public string HighlightNote
    {
        get => _highlightNote;
        private set => SetProperty(ref _highlightNote, value);
    }

    public string HighlightSample => HighlightText.Length > 0 ? HighlightText : "Sample";

    public IBrush HighlightSampleBrush => HighlightEngine.Brush(Hex(HighlightColor)) ?? HudTheme.Ink;

    public IBrush HighlightSampleBack => HighlightEngine.Brush(Hex(HighlightBackground)) ?? HudTheme.Clear;

    private string? HighlightCharacter => HighlightScope == AllCharacters ? null : HighlightScope;

    private void InitializeHighlights()
    {
        SaveHighlightCommand = new RelayCommand(SaveHighlight);
        RemoveHighlightCommand = new RelayCommand(RemoveHighlight);
        PlayHighlightSoundCommand = new RelayCommand(PlayHighlightSound);
        _highlighter.SoundFailed += (path, problem) => AppendLines(FeedLines, WarningBrush, $"* A highlight's sound cannot play, {problem}: {path}");
        NewHighlightCommand = new RelayCommand(() =>
        {
            SelectedHighlight = null;
            HighlightPicksBackground = false;
            Fill(new HighlightRule { Color = "#FFFF90", IgnoreCase = true, WholeWord = true });
        });
        PickHighlightColorCommand = new RelayCommand<string?>(color =>
        {
            if (HighlightPicksBackground)
            {
                HighlightBackground = color ?? string.Empty;
            }
            else
            {
                HighlightColor = color ?? string.Empty;
            }
        });
        ReloadHighlights();
    }

    private void Fill(HighlightRule rule)
    {
        HighlightText = rule.Text;
        HighlightColor = rule.Color ?? string.Empty;
        HighlightBackground = rule.Background ?? string.Empty;
        HighlightWholeLine = rule.WholeLine;
        HighlightIsName = rule.IsName;
        HighlightIgnoreCase = rule.IgnoreCase;
        HighlightWholeWord = rule.WholeWord;
        HighlightSound = rule.Sound ?? string.Empty;
        HighlightNote = string.Empty;
    }

    /// <summary>Reads the lists again and puts them to work.</summary>
    private void ReloadHighlights()
    {
        var character = GetHotkeyCharacterScope();
        MarkHighlights(character);
        _highlighter.Use(ReadHighlights(null).Concat(character is null ? [] : ReadHighlights(character)));

        var wanted = HighlightScope == AllCharacters || HighlightScope == character ? HighlightScope : AllCharacters;
        if (character is not null && !HighlightScopes.Contains(character))
        {
            HighlightScopes.Add(character);
        }

        foreach (var other in HighlightScopes.Where(scope => scope != AllCharacters && scope != character).ToList())
        {
            HighlightScopes.Remove(other);
        }

        HighlightScope = wanted;
        ShowHighlights();
    }

    private List<HighlightRule> ReadHighlights(string? character)
    {
        try
        {
            return HighlightStore.Load(character);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppendLines(StatusLines, WarningBrush, $"Could not read the highlights for {character ?? "all characters"}: {ex.Message}");
            return [];
        }
    }

    private void ShowHighlights()
    {
        HighlightRows.Clear();
        foreach (var rule in ReadHighlights(HighlightCharacter)
                     .Where(rule => rule.Text.Contains(HighlightFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                     .OrderBy(rule => rule.IsName)
                     .ThenBy(rule => rule.Text, StringComparer.OrdinalIgnoreCase))
        {
            HighlightRows.Add(new HighlightRowViewModel(rule));
        }

        SelectedHighlight = null;
    }

    /// <summary>Accepts "#RRGGBB" with or without the "#", or a colour name. Null if it is none of those.</summary>
    private static string? Hex(string? text)
    {
        text = text?.Trim() ?? string.Empty;
        return Color.TryParse(text, out var color) || Color.TryParse("#" + text, out color)
            ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
            : null;
    }

    private void SaveHighlight()
    {
        if (string.IsNullOrWhiteSpace(HighlightText))
        {
            HighlightNote = "Enter the text to look for.";
            return;
        }

        var (color, back) = (Hex(HighlightColor), Hex(HighlightBackground));
        if ((color is null && !string.IsNullOrWhiteSpace(HighlightColor)) || (back is null && !string.IsNullOrWhiteSpace(HighlightBackground)))
        {
            HighlightNote = "Colours look like #FFCC00.";
            return;
        }

        var sound = HighlightSound.Trim().Trim('"');
        if (color is null && back is null && sound.Length == 0)
        {
            HighlightNote = "Pick a text colour, a background or a sound.";
            return;
        }

        var rule = new HighlightRule
        {
            Text = HighlightText,
            Color = color,
            Background = back,
            WholeLine = HighlightWholeLine,
            IgnoreCase = HighlightIgnoreCase,
            WholeWord = HighlightWholeWord,
            Sound = sound.Length > 0 ? sound : null,
            IsName = HighlightIsName
        };
        var editing = SelectedHighlight?.Rule;
        ChangeHighlights(rules =>
        {
            if (editing is not null)
            {
                rules.Remove(editing);
            }

            HighlightStore.Put(rules, rule);
        });
        SelectedHighlight = HighlightRows.FirstOrDefault(row => row.Rule == rule);
        HighlightNote = sound.Length > 0 && Sounds.Problem(sound) is { } problem ? $"Saved, but the sound cannot play: {problem}." : "Saved.";
    }

    /// <summary>The sound in the box, saved or not. Plays even while sounds are muted.</summary>
    private void PlayHighlightSound()
    {
        var sound = HighlightSound.Trim().Trim('"');
        if (sound.Length == 0)
        {
            HighlightNote = "Pick a sound first.";
            return;
        }

        HighlightNote = Sounds.Problem(sound) is { } problem ? $"That sound cannot play: {problem}."
            : Sounds.Play(sound) ? $"Playing {Path.GetFileName(sound)}."
            : "Windows would not play that sound.";
    }

    private void RemoveHighlight()
    {
        if (SelectedHighlight?.Rule is { } rule)
        {
            ChangeHighlights(rules => rules.Remove(rule));
            HighlightNote = $"Removed \"{rule.Text}\".";
        }
    }

    private void ChangeHighlights(Action<List<HighlightRule>> change)
    {
        try
        {
            HighlightStore.Change(HighlightCharacter, change);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            HighlightNote = $"Could not save: {ex.Message}";
        }

        ReloadHighlights();
    }
}
