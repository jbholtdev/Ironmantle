using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>One colour on the Game settings page. It takes effect as soon as it is a colour.</summary>
public sealed class GameColorViewModel : ViewModelBase
{
    private readonly Action _save;
    private string _text;

    public GameColorViewModel(GameColor color, Func<string?, string?> hex, Action save)
    {
        Color = color;
        _save = save;
        _text = GameColors.Hex(color);
        PickCommand = new RelayCommand<string?>(picked => Text = picked ?? string.Empty);
        ResetCommand = new RelayCommand(() => Text = color.Default);
        Parse = hex;
    }

    private Func<string?, string?> Parse { get; }

    public GameColor Color { get; }

    public IRelayCommand<string?> PickCommand { get; }

    public IRelayCommand ResetCommand { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value ?? string.Empty) && Parse(_text) is { } color && color != GameColors.Hex(Color))
            {
                Color.Brush.Color = Avalonia.Media.Color.Parse(color);
                _save();
            }
        }
    }

    /// <summary>Another window may have changed it.</summary>
    public void Refresh() => Text = GameColors.Hex(Color);
}

/// <summary>One font on the Game settings page. It takes effect at once.</summary>
public sealed class GameFontViewModel : ViewModelBase
{
    private const string Own = "Standard (IBM Plex Sans)";

    private readonly Action _save;

    public GameFontViewModel(GameFont font, Action save)
    {
        Font = font;
        _save = save;
        SmallerCommand = new RelayCommand(() => Set(font.Choice with { Size = font.Choice.Size - 1 }), () => font.Choice.Size > GameFonts.Smallest);
        LargerCommand = new RelayCommand(() => Set(font.Choice with { Size = font.Choice.Size + 1 }), () => font.Choice.Size < GameFonts.Largest);
        ResetCommand = new RelayCommand(() => Set(font.Default));
    }

    public GameFont Font { get; }

    public IRelayCommand SmallerCommand { get; }

    public IRelayCommand LargerCommand { get; }

    public IRelayCommand ResetCommand { get; }

    public IReadOnlyList<string> Families { get; } = [Own, .. GameFonts.Installed];

    /// <summary>Null shows as nothing picked: a font that came from another computer and is not on this one.</summary>
    public string? Family
    {
        get => Font.Choice.Family is { } family ? Families.FirstOrDefault(name => name.Equals(family, StringComparison.OrdinalIgnoreCase)) : Own;
        set
        {
            // The box clears itself while it is being taken down.
            if (value is not null && value != Family)
            {
                Set(Font.Choice with { Family = value == Own ? null : value });
            }
        }
    }

    public string Missing => Family is null ? $"{Font.Choice.Family} is not on this computer" : "Pick a font";

    public string Size => Font.Choice.Size.ToString("0");

    public Avalonia.Media.FontFamily Face => Font.Family;

    public double FaceSize => Font.Choice.Size;

    /// <summary>Another window may have changed it.</summary>
    public void Refresh()
    {
        OnPropertyChanged(string.Empty);
        SmallerCommand.NotifyCanExecuteChanged();
        LargerCommand.NotifyCanExecuteChanged();
    }

    private void Set(FontChoice choice)
    {
        GameFonts.Set(Font, choice with { Size = Math.Clamp(choice.Size, GameFonts.Smallest, GameFonts.Largest) });
        Refresh();
        _save();
    }
}

/// <summary>The Game settings page.</summary>
public sealed partial class MainWindowViewModel
{
    private string _gameSettingsNote = string.Empty;

    /// <summary>Opens on the page you used last.</summary>
    public IRelayCommand OpenGameMenuCommand { get; private set; } = null!;

    public IRelayCommand OpenProfileGameCommand { get; private set; } = null!;

    public IReadOnlyList<GameColorViewModel> GameColorRows { get; private set; } = [];

    public IReadOnlyList<GameFontViewModel> GameFontRows { get; private set; } = [];

    public bool IsGameSectionVisible => _profileSection == ProfileSection.Game;

    public string[] StoryLinesOptions { get; } = [.. StoryHistory.Choices.Select(lines => lines.ToString("N0", CultureInfo.InvariantCulture))];

    /// <summary>How far back the stories go, for every character.</summary>
    public int StoryLinesIndex
    {
        get => Array.IndexOf(StoryHistory.Choices, StoryHistory.Lines);
        set
        {
            if (value < 0 || value == StoryLinesIndex)
            {
                return;
            }

            try
            {
                StoryHistory.Set(StoryHistory.Choices[value]);
                Trim(FeedLines);
                Trim(StreamLines(UnifiedPanel));
                GameSettingsNote = "Saved.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                GameSettingsNote = $"Could not save: {ex.Message}";
            }

            OnPropertyChanged();
        }
    }

    public string GameSettingsNote
    {
        get => _gameSettingsNote;
        private set => SetProperty(ref _gameSettingsNote, value);
    }

    private void InitializeGameSettings()
    {
        InitializeThemes();
        GameColors.Load();
        GameFonts.Load();
        GameFontRows = GameFonts.All.Select(font => new GameFontViewModel(font, () => SaveGameSettings(GameFonts.Save))).ToList();
        OpenGameMenuCommand = new RelayCommand(() => OpenProfileSection(_profileSection));
        OpenProfileGameCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Game));
        GameColorRows = GameColors.All.Select(color => new GameColorViewModel(color, Hex, () => SaveGameSettings(GameColors.Save))).ToList();
    }

    private void ShowGameSettings()
    {
        GameColors.Load();
        GameFonts.Load();
        _alerts = AlertSettings.Load();
        ShowAlerts();
        StoryHistory.Check();
        OnPropertyChanged(nameof(StoryLinesIndex));
        GameSettingsNote = string.Empty;
        foreach (var row in GameFontRows)
        {
            row.Refresh();
        }

        foreach (var row in GameColorRows)
        {
            row.Refresh();
        }
    }

    private void SaveGameSettings(Action save)
    {
        try
        {
            save();
            GameSettingsNote = "Saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GameSettingsNote = $"Could not save: {ex.Message}";
        }
    }
}
