using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Menu > Import > Wrayth: pick highlights, scripts and hotkeys out of an exported settings file.</summary>
public sealed partial class MainWindowViewModel
{
    private bool _isImportOverlayVisible;
    private string _importPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Wrayth.xml");
    private string _importNote = string.Empty;
    private WraythSettings? _import;

    public ObservableCollection<ImportGroupViewModel> ImportGroups { get; } = [];

    public IRelayCommand OpenWraythImportCommand { get; private set; } = null!;

    public IRelayCommand CloseImportCommand { get; private set; } = null!;

    public IRelayCommand ReadImportCommand { get; private set; } = null!;

    public IRelayCommand RunImportCommand { get; private set; } = null!;

    public IRelayCommand<ImportGroupViewModel?> OpenImportGroupCommand { get; private set; } = null!;

    public bool IsImportOverlayVisible
    {
        get => _isImportOverlayVisible;
        private set => SetProperty(ref _isImportOverlayVisible, value);
    }

    public string ImportPath
    {
        get => _importPath;
        set => SetProperty(ref _importPath, value);
    }

    public string ImportNote
    {
        get => _importNote;
        private set => SetProperty(ref _importNote, value);
    }

    public bool HasImport => ImportGroups.Count > 0;

    public ImportGroupViewModel? OpenImportGroup => ImportGroups.FirstOrDefault(group => group.IsOpen);

    private void InitializeImport()
    {
        OpenWraythImportCommand = new RelayCommand(OpenWraythImport);
        CloseImportCommand = new RelayCommand(() => IsImportOverlayVisible = false);
        ReadImportCommand = new RelayCommand(ReadImport);
        RunImportCommand = new RelayCommand(RunImport);
        OpenImportGroupCommand = new RelayCommand<ImportGroupViewModel?>(ShowImportGroup);
    }

    private void OpenWraythImport()
    {
        CloseProfileOverlay();
        ClearImport();
        ImportNote = "In Wrayth, export your settings to a file, then choose that file here.";
        IsImportOverlayVisible = true;
        if (File.Exists(ImportPath))
        {
            ReadImport();
        }
    }

    private void ClearImport()
    {
        _import = null;
        ImportGroups.Clear();
        OnPropertyChanged(nameof(HasImport));
        OnPropertyChanged(nameof(OpenImportGroup));
    }

    private void ShowImportGroup(ImportGroupViewModel? wanted)
    {
        foreach (var group in ImportGroups)
        {
            group.IsOpen = ReferenceEquals(group, wanted);
        }

        OnPropertyChanged(nameof(OpenImportGroup));
    }

    private void ReadImport()
    {
        ClearImport();
        var path = Environment.ExpandEnvironmentVariables(ImportPath.Trim().Trim('"'));
        try
        {
            _import = WraythSettings.Load(path, AppPaths.FindLichRoot());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidDataException or ArgumentException)
        {
            ImportNote = $"Could not read that file: {ex.Message}";
            return;
        }

        var character = GetHotkeyCharacterScope();
        ImportGroups.Add(new ImportGroupViewModel(
            "Highlights",
            "Coloured text and names",
            _import.Strings.Concat(_import.Names).Select(HighlightItem),
            character,
            hasScopes: true));
        ImportGroups.Add(new ImportGroupViewModel(
            "Scripts",
            "Run these by typing .name",
            _import.Scripts.GroupBy(script => script.Name, StringComparer.OrdinalIgnoreCase).SelectMany(ScriptItems),
            character,
            hasScopes: false));
        ImportGroups.Add(new ImportGroupViewModel(
            "Hotkeys",
            "Keys that are already set are replaced",
            _import.Macros.OrderByDescending(macro => macro.SetId == _import.ActiveMacroSet).Select(macro => HotkeyItem(macro, character)),
            character,
            hasScopes: false,
            hasTargets: true));
        ShowImportGroup(ImportGroups[0]);
        OnPropertyChanged(nameof(HasImport));
        ImportNote = "Tick what you want. Your current settings stay unless something here replaces them.";
    }

    private static ImportItemViewModel HighlightItem(HighlightRule rule) =>
        new(rule.Text, HighlightRowViewModel.Describe(rule), rule, rule.Color is null && rule.Background is null && rule.Sound is null ? "no colour set" : null)
        {
            Foreground = HighlightEngine.Brush(rule.Color) ?? Controls.HudTheme.Ink,
            Background = HighlightEngine.Brush(rule.Background) ?? Controls.HudTheme.Clear
        };

    private static IEnumerable<ImportItemViewModel> ScriptItems(IGrouping<string, WraythScript> sameName)
    {
        // Wrayth allows two scripts with one name; typing it can only ever start one of them.
        var kept = sameName.LastOrDefault(script => !string.IsNullOrWhiteSpace(script.Text));
        return sameName.Select(script => new ImportItemViewModel(
            "." + script.Name,
            script.Comment,
            script,
            string.IsNullOrWhiteSpace(script.Text) ? "empty" : ReferenceEquals(script, kept) ? null : "another script has the same name")
        {
            IsSelected = !TypedScripts.Exists(script.Name)
        });
    }

    private ImportItemViewModel HotkeyItem(WraythMacro macro, string? character)
    {
        var otherSet = macro.SetId != _import!.ActiveMacroSet;
        var title = otherSet ? $"{macro.Key}  (set {macro.SetId})" : macro.Key;
        if (!WraythKeys.TryParseKey(macro.Key, out var key, out var modifiers))
        {
            return new ImportItemViewModel(title, string.Empty, macro, "key not recognised");
        }

        if (!WraythKeys.TryConvertAction(macro.Action, out var action))
        {
            return new ImportItemViewModel(title, string.Empty, macro, macro.Action.Trim().Length == 0 ? "does nothing" : $"{macro.Action} is Wrayth only");
        }

        return new ImportItemViewModel(title, action, new HotkeyBindingViewModel(GlobalSet, key, modifiers, action))
        {
            IsSelected = !otherSet,
            HasTargets = true,
            Character = character
        };
    }

    private void RunImport()
    {
        if (_import is null || ImportGroups.Count < 3)
        {
            return;
        }

        var (highlights, scripts, hotkeys) = (ImportGroups[0], ImportGroups[1], ImportGroups[2]);
        if (highlights.Selected.Any() && !highlights.ToAll && !highlights.ToCharacter)
        {
            ImportNote = $"{highlights.Name}: tick \"All characters\" or \"{highlights.CharacterLabel}\" first.";
            return;
        }

        // The file does not say which keys are for everybody, so nothing is guessed.
        if (hotkeys.Undecided > 0)
        {
            ShowImportGroup(hotkeys);
            ImportNote = $"Hotkeys: {hotkeys.About}. Use the buttons beside each key, or filter the list and use the ones above it.";
            return;
        }

        if (hotkeys.Selected.Any(item => item.IsForCharacter) && hotkeys.Character != GetHotkeyCharacterScope())
        {
            ImportNote = "The character has changed since this file was read. Read it again.";
            return;
        }

        try
        {
            var rules = highlights.Selected.Select(item => (HighlightRule)item.Payload).ToList();
            foreach (var character in Scopes(highlights))
            {
                HighlightStore.Change(character, saved => rules.ForEach(rule => HighlightStore.Put(saved, rule)));
            }

            var texts = scripts.Selected.Select(item => (WraythScript)item.Payload).ToList();
            foreach (var script in texts)
            {
                if (TypedScripts.Find(script.Name) is { } existing)
                {
                    LichScripts.BackUp(existing);
                }

                TypedScripts.Save(script.Name, script.Comment, script.Text);
            }

            ImportVariables(texts);

            var keys = hotkeys.Selected.ToList();
            foreach (var set in keys.GroupBy(item => item.Target!))
            {
                PutBindings(set.Key, set.Select(item => (HotkeyBindingViewModel)item.Payload).ToList());
            }

            RefreshVisibleKeyBindings();

            ReloadHighlights();
            LoadScripts();
            ImportNote = $"Imported {rules.Count} highlights, {texts.Count} scripts and {keys.Count} hotkeys.";
            AppendLines(StatusLines, PositiveBrush, ImportNote);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ImportNote = $"Import stopped partway: {ex.Message}";
            AppendLines(StatusLines, WarningBrush, ImportNote);
        }

        static IEnumerable<string?> Scopes(ImportGroupViewModel group)
        {
            if (!group.Selected.Any())
            {
                yield break;
            }

            if (group.ToAll)
            {
                yield return null;
            }

            if (group.ToCharacter && group.Character is not null)
            {
                yield return group.Character;
            }
        }
    }

    /// <summary>Brings over only the variables the chosen scripts mention, and never replaces one you have.</summary>
    private void ImportVariables(List<WraythScript> scripts)
    {
        var used = scripts
            .SelectMany(script => VariableName().Matches(script.Text))
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var variables = TypedScripts.LoadVariables();
        var before = variables.Count;
        foreach (var (name, value) in _import!.Variables)
        {
            if (used.Contains(name))
            {
                variables.TryAdd(name, value);
            }
        }

        if (variables.Count != before)
        {
            TypedScripts.SaveVariables(variables);
        }
    }

    [GeneratedRegex(@"%([A-Za-z_]\w*)")]
    private static partial Regex VariableName();
}
