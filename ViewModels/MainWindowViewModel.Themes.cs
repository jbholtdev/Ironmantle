using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>A theme in the list, drawn small in its own colours.</summary>
public sealed class ThemeRowViewModel(Theme theme, bool isCurrent, Action pick)
{
    public string Name => theme.Name;

    public bool IsCurrent => isCurrent;

    public IBrush Window { get; } = Of(theme, "window");

    public IBrush Panel { get; } = Of(theme, "panel");

    public IBrush Bar { get; } = Of(theme, "bar");

    public IBrush Button { get; } = Of(theme, "button");

    public IBrush Line { get; } = Of(theme, "line");

    public IBrush Accent { get; } = Of(theme, "accent");

    public IBrush Heading { get; } = Of(theme, "heading");

    public IBrush Text { get; } = Of(theme, "text");

    public IBrush Quiet { get; } = Of(theme, "quiet");

    public IRelayCommand PickCommand { get; } = new RelayCommand(pick);

    private static IBrush Of(Theme theme, string part) => new SolidColorBrush(Color.Parse(theme[part])).ToImmutable();
}

/// <summary>One colour of a theme of your own. It takes effect as soon as it is a colour.</summary>
public sealed class ThemePartViewModel : ViewModelBase
{
    private readonly Func<string?, string?> _hex;
    private readonly Action<string> _set;
    private string _text;

    public ThemePartViewModel(ThemePart part, Func<string?, string?> hex, Action<string> set)
    {
        (Name, _hex, _set) = (part.Name, hex, set);
        _text = Themes.Current[part.Id];
    }

    public string Name { get; }

    public Color Color => Color.Parse(_hex(_text) ?? "#000000");

    public IBrush Brush => new SolidColorBrush(Color);

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value ?? string.Empty) && _hex(_text) is { } color)
            {
                OnPropertyChanged(nameof(Brush));
                _set(color);
            }
        }
    }
}

/// <summary>The Themes page.</summary>
public sealed partial class MainWindowViewModel
{
    private string _themeNote = string.Empty;
    private string _themeName = string.Empty;
    private bool _askDeleteTheme;

    public IRelayCommand OpenProfileThemesCommand { get; private set; } = null!;

    public IRelayCommand CopyThemeCommand { get; private set; } = null!;

    public IRelayCommand RenameThemeCommand { get; private set; } = null!;

    public IRelayCommand AskDeleteThemeCommand { get; private set; } = null!;

    public IRelayCommand KeepThemeCommand { get; private set; } = null!;

    public IRelayCommand DeleteThemeCommand { get; private set; } = null!;

    public bool IsThemesSectionVisible => _profileSection == ProfileSection.Themes;

    public IReadOnlyList<ThemeRowViewModel> ThemeRows { get; private set; } = [];

    /// <summary>The colours of the theme in use. None for a built-in one, which stays as it is.</summary>
    public IReadOnlyList<ThemePartViewModel> ThemeParts { get; private set; } = [];

    public bool IsOwnTheme => !Themes.IsBuiltIn(Themes.Current);

    public bool AskDeleteTheme
    {
        get => _askDeleteTheme;
        private set => SetProperty(ref _askDeleteTheme, value);
    }

    public string ThemeName
    {
        get => _themeName;
        set => SetProperty(ref _themeName, value ?? string.Empty);
    }

    public string ThemeNote
    {
        get => _themeNote;
        private set => SetProperty(ref _themeNote, value);
    }

    public string CurrentThemeName => Themes.Current.Name;

    public void ExportTheme(string path) => ChangeTheme(() => Themes.Export(Themes.Current, path), $"Saved as {Path.GetFileName(path)}.");

    public void ImportTheme(string path) => ChangeTheme(() => ThemeNote = $"Added {Themes.Import(path).Name}.");

    private void InitializeThemes()
    {
        Themes.Load();
        OpenProfileThemesCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Themes));
        CopyThemeCommand = new RelayCommand(() => ChangeTheme(() => Themes.Copy(), "This copy is yours. Change any color below."));
        RenameThemeCommand = new RelayCommand(() => ChangeTheme(() =>
        {
            ThemeNote = Themes.Rename(ThemeName) ? "Saved." : "Give it a name that no other theme has.";
        }));
        AskDeleteThemeCommand = new RelayCommand(() => AskDeleteTheme = true);
        KeepThemeCommand = new RelayCommand(() => AskDeleteTheme = false);
        DeleteThemeCommand = new RelayCommand(() => ChangeTheme(Themes.Delete, "Deleted."));
        FillThemes();
    }

    private void ShowThemes()
    {
        Themes.Load();
        ThemeNote = string.Empty;
        FillThemes();
    }

    private void ChangeTheme(Action change, string? note = null)
    {
        try
        {
            change();
            ThemeNote = note ?? ThemeNote;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ThemeNote = ex is InvalidDataException ? ex.Message : $"Could not save: {ex.Message}";
        }

        FillThemes();
    }

    private void FillThemes()
    {
        AskDeleteTheme = false;
        ThemeName = Themes.Current.Name;
        FillThemeRows();
        ThemeParts = IsOwnTheme ? Themes.Parts.Select(part => new ThemePartViewModel(part, Hex, color => SetThemeColor(part.Id, color))).ToList() : [];
        OnPropertyChanged(nameof(ThemeParts));
        OnPropertyChanged(nameof(IsOwnTheme));
        OnPropertyChanged(nameof(CurrentThemeName));
    }

    private void FillThemeRows()
    {
        ThemeRows = Themes.All.Select(theme => new ThemeRowViewModel(theme, theme == Themes.Current, () => ChangeTheme(() => Themes.Pick(theme), string.Empty))).ToList();
        OnPropertyChanged(nameof(ThemeRows));
    }

    // The boxes stay, for one of them is being typed in.
    private void SetThemeColor(string part, string color)
    {
        try
        {
            Themes.SetColor(part, color);
            ThemeNote = "Saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ThemeNote = $"Could not save: {ex.Message}";
        }

        FillThemeRows();
    }
}
