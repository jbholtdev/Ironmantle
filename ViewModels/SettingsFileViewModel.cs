using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>A tick box for everything in the lists that belongs to one character, or to all of them.</summary>
public sealed class SettingsOwnerViewModel(string name, string? character, Action<SettingsOwnerViewModel, bool> tick) : ViewModelBase
{
    private bool? _isSelected = true;

    public string Name { get; } = name;

    public string? Character { get; } = character;

    /// <summary>Ticked, unticked, or null when only some things are. A click on a half-ticked box means none.</summary>
    public bool? IsSelected
    {
        get => _isSelected;
        set => tick(this, value == true);
    }

    internal void Show(bool? on)
    {
        _isSelected = on;
        OnPropertyChanged(nameof(IsSelected));
    }
}

/// <summary>Advanced > Export and Import: the page where you tick what goes into a settings file, or comes out of one.</summary>
public sealed class SettingsFileViewModel : ViewModelBase
{
    private const string SameCharacters = "The same characters";
    private const string BackupStart = "before-import-";
    private const int BackupsKept = 10;

    private readonly Func<string?> _lichScripts;
    private readonly Func<string?> _character;
    private readonly Action _saveFirst;
    private readonly Action _imported;
    private bool _isOpen;
    private bool _isExport;
    private bool _ticking;
    private string _note = string.Empty;
    private string _about = string.Empty;
    private string _target = SameCharacters;

    /// <param name="lichScripts">Lich's scripts folder, if there is one.</param>
    /// <param name="character">The character this window is for.</param>
    /// <param name="saveFirst">Writes out anything the window has not saved yet.</param>
    /// <param name="imported">Puts what is now in the files to work.</param>
    public SettingsFileViewModel(Func<string?> lichScripts, Func<string?> character, Action saveFirst, Action imported)
    {
        (_lichScripts, _character, _saveFirst, _imported) = (lichScripts, character, saveFirst, imported);
        CloseCommand = new RelayCommand(() => IsOpen = false);
        OpenGroupCommand = new RelayCommand<ImportGroupViewModel?>(ShowGroup);
        TickAllCommand = new RelayCommand(() => TickEverything(true));
        TickNoneCommand = new RelayCommand(() => TickEverything(false));
        ImportCommand = new RelayCommand(Import);
    }

    public ObservableCollection<ImportGroupViewModel> Groups { get; } = [];

    public ObservableCollection<SettingsOwnerViewModel> Owners { get; } = [];

    public ObservableCollection<string> Targets { get; } = [];

    public IRelayCommand CloseCommand { get; }

    public IRelayCommand<ImportGroupViewModel?> OpenGroupCommand { get; }

    public IRelayCommand TickAllCommand { get; }

    public IRelayCommand TickNoneCommand { get; }

    public IRelayCommand ImportCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    public bool IsExport
    {
        get => _isExport;
        private set
        {
            _isExport = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsImport));
            OnPropertyChanged(nameof(Title));
        }
    }

    public bool IsImport => !IsExport;

    public string Title => IsExport ? "Export settings" : "Import settings";

    public string About
    {
        get => _about;
        private set => SetProperty(ref _about, value);
    }

    public string Note
    {
        get => _note;
        private set => SetProperty(ref _note, value);
    }

    public ImportGroupViewModel? OpenGroup => Groups.FirstOrDefault(group => group.IsOpen);

    public bool HasGroups => Groups.Count > 0;

    public bool HasOwners => Owners.Count > 1;

    /// <summary>Whether another character than the one it was saved from can be chosen.</summary>
    public bool HasTargets => IsImport && Targets.Count > 1;

    public string Target
    {
        get => _target;
        set
        {
            if (value is not null)
            {
                SetProperty(ref _target, value);
            }
        }
    }

    private IEnumerable<ImportItemViewModel> Items => Groups.SelectMany(group => group.Items);

    private List<SettingsEntry> Ticked => Groups.SelectMany(group => group.Selected).Select(item => (SettingsEntry)item.Payload).ToList();

    public bool HasTicked => Groups.Any(group => group.Selected.Any());

    public string ExportLabel => Items.All(item => item.IsSelected || !item.CanImport) ? "Export all..." : "Export ticked...";

    public static string SuggestedName => $"Ironmantle settings {DateTime.Now:yyyy-MM-dd}.json";

    // ---- export ---------------------------------------------------------------------------

    public void StartExport()
    {
        IsExport = true;
        _saveFirst();
        var problems = new List<string>();
        Show(SettingsParts.Gather(_lichScripts(), problems));
        About = "Everything is ticked. Untick what you do not want in the file. Passwords are never in it. Your own pictures and sound files are not either.";
        Note = problems.Count > 0 ? $"Could not read, so not in the list: {string.Join(", ", problems)}." : string.Empty;
        IsOpen = true;
    }

    public void Export(string path)
    {
        var ticked = Ticked;
        if (ticked.Count == 0)
        {
            Note = "Nothing is ticked.";
            return;
        }

        try
        {
            new SettingsFile(AppUpdates.Version, DateTime.Now, ticked).Write(path);
            Note = $"Saved {Things(ticked.Count)} to {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Note = $"Could not save: {ex.Message}";
        }
    }

    // ---- import ---------------------------------------------------------------------------

    public void StartImport(string path)
    {
        IsExport = false;
        Show([]);
        About = string.Empty;
        try
        {
            var file = SettingsFile.Read(path);
            var known = SettingsParts.Groups.SelectMany(group => group.Kinds).ToHashSet();
            var strange = file.Entries.Count(entry => !known.Contains(entry.Kind));
            Show(file.Entries);
            About = $"{Path.GetFileName(path)}, saved {file.Saved:yyyy-MM-dd HH:mm} by Ironmantle {file.Version}. What you tick replaces the same thing here. Everything else you have stays.";
            Note = HasGroups
                ? strange > 0 ? $"{Things(strange)} in the file are of a kind this version does not know." : string.Empty
                : "There are no settings in that file.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Note = $"Could not read {Path.GetFileName(path)}: {ex.Message}.";
        }

        IsOpen = true;
    }

    private void Import()
    {
        var ticked = Ticked;
        if (ticked.Count == 0)
        {
            Note = "Nothing is ticked.";
            return;
        }

        var target = HasTargets && Target != SameCharacters ? Target : null;
        var from = ticked.Where(entry => entry.Character is not null && SettingsParts.PerCharacter.Contains(entry.Kind)).Select(entry => SettingsParts.Capital(entry.Character!)).Distinct().ToList();
        if (target is not null && from.Count > 1)
        {
            Note = $"Things of {string.Join(", ", from)} are ticked. Leave only one of them ticked to give their settings to {target}.";
            return;
        }

        string backup;
        try
        {
            _saveFirst();
            backup = BackUp();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Note = $"Nothing was imported, because your current settings could not be backed up first: {ex.Message}";
            return;
        }

        try
        {
            SettingsParts.Apply(ticked, target, _lichScripts());
            Note = $"Imported {Things(ticked.Count)}. What you had before is in {backup}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Note = $"The import stopped partway: {ex.Message} What you had before is in {backup}";
        }

        _imported();
    }

    /// <summary>Saves everything as it is now, as a file that can be imported to go back.</summary>
    private string BackUp()
    {
        var problems = new List<string>();
        var now = SettingsParts.Gather(_lichScripts(), problems);
        if (problems.Count > 0)
        {
            throw new IOException($"could not read {string.Join(", ", problems)}");
        }

        var folder = Path.Combine(AppPaths.Root, "settings-backups");
        var path = Path.Combine(folder, $"{BackupStart}{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
        new SettingsFile(AppUpdates.Version, DateTime.Now, now).Write(path);
        foreach (var old in Directory.GetFiles(folder, BackupStart + "*.json").OrderDescending(StringComparer.Ordinal).Skip(BackupsKept))
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It can go next time.
            }
        }

        return path;
    }

    // ---- the lists ------------------------------------------------------------------------

    private void Show(IReadOnlyCollection<SettingsEntry> entries)
    {
        foreach (var group in Groups)
        {
            group.PropertyChanged -= OnGroupChanged;
        }

        Groups.Clear();
        foreach (var kind in SettingsParts.Groups)
        {
            var items = entries.Where(entry => kind.Kinds.Contains(entry.Kind)).Select(SettingsParts.Item).ToList();
            if (items.Count > 0)
            {
                var group = new ImportGroupViewModel(kind.Name, kind.About, items, character: null, hasScopes: false);
                group.PropertyChanged += OnGroupChanged;
                Groups.Add(group);
            }
        }

        Owners.Clear();
        foreach (var character in Items.Select(OwnerOf).Distinct().Order(StringComparer.OrdinalIgnoreCase))
        {
            Owners.Add(new SettingsOwnerViewModel(character ?? "Shared by all", character, TickOwner));
        }

        Targets.Clear();
        Targets.Add(SameCharacters);
        if (_character() is { Length: > 0 } here && Items.Any(item => OwnerOf(item) is not null && SettingsParts.PerCharacter.Contains(((SettingsEntry)item.Payload).Kind)))
        {
            Targets.Add(here);
        }

        // The box forgets its choice when the list is emptied, so it has to hear of it again.
        _target = string.Empty;
        OnPropertyChanged(nameof(Target));
        Target = SameCharacters;
        ShowGroup(Groups.FirstOrDefault());
        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(HasOwners));
        OnPropertyChanged(nameof(HasTargets));
        OnTicked();
    }

    private static string? OwnerOf(ImportItemViewModel item) => ((SettingsEntry)item.Payload).Character is { Length: > 0 } character ? SettingsParts.Capital(character) : null;

    private void ShowGroup(ImportGroupViewModel? wanted)
    {
        foreach (var group in Groups)
        {
            group.IsOpen = ReferenceEquals(group, wanted);
        }

        OnPropertyChanged(nameof(OpenGroup));
    }

    private void TickOwner(SettingsOwnerViewModel owner, bool on) => Tick(item => OwnerOf(item) == owner.Character, on);

    private void TickEverything(bool on) => Tick(_ => true, on);

    private void Tick(Func<ImportItemViewModel, bool> which, bool on)
    {
        _ticking = true;
        foreach (var group in Groups)
        {
            group.Tick(group.Items.Where(which), on);
        }

        _ticking = false;
        OnTicked();
    }

    private void OnGroupChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImportGroupViewModel.Count) && !_ticking)
        {
            OnTicked();
        }
    }

    private void OnTicked()
    {
        foreach (var owner in Owners)
        {
            var theirs = Items.Where(item => item.CanImport && OwnerOf(item) == owner.Character).ToList();
            var on = theirs.Count(item => item.IsSelected);
            owner.Show(on == 0 ? false : on == theirs.Count ? true : null);
        }

        OnPropertyChanged(nameof(HasTicked));
        OnPropertyChanged(nameof(ExportLabel));
    }

    private static string Things(int count) => count == 1 ? "1 setting" : $"{count} settings";
}
