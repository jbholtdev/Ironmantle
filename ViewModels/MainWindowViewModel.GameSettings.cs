using System;
using System.Collections.Generic;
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

/// <summary>The Game settings page.</summary>
public sealed partial class MainWindowViewModel
{
    private string _gameSettingsNote = string.Empty;

    public IRelayCommand OpenProfileGameCommand { get; private set; } = null!;

    public IReadOnlyList<GameColorViewModel> GameColorRows { get; private set; } = [];

    public bool IsGameSectionVisible => _profileSection == ProfileSection.Game;

    public string GameSettingsNote
    {
        get => _gameSettingsNote;
        private set => SetProperty(ref _gameSettingsNote, value);
    }

    private void InitializeGameSettings()
    {
        GameColors.Load();
        OpenProfileGameCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Game));
        GameColorRows = GameColors.All.Select(color => new GameColorViewModel(color, Hex, SaveGameColors)).ToList();
    }

    private void ShowGameSettings()
    {
        GameColors.Load();
        _alerts = AlertSettings.Load();
        ShowAlerts();
        GameSettingsNote = string.Empty;
        foreach (var row in GameColorRows)
        {
            row.Refresh();
        }
    }

    private void SaveGameColors()
    {
        try
        {
            GameColors.Save();
            GameSettingsNote = "Saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GameSettingsNote = $"Could not save: {ex.Message}";
        }
    }
}
