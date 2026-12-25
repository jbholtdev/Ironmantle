using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

public sealed partial class MainWindowViewModel
{
    private static readonly Regex BracketCommandRegex = new(@"\[(?<command>[^\[\]\r\n]+)\]", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions HotkeyJsonOptions = new() { WriteIndented = true };

    private readonly List<HotkeyBindingViewModel> _allKeyBindings = [];
    private ProfileSection _profileSection = ProfileSection.KeyBindings;
    private bool _isProfileOverlayVisible;
    private bool _isKeyBindingEditorVisible;
    private string _selectedKeyBindingSet = "Global";
    private HotkeyBindingViewModel? _selectedHotkeyBinding;
    private string _pendingKeyGestureDisplay = "Press the key combination";
    private Key _pendingHotkeyKey = Key.None;
    private KeyModifiers _pendingHotkeyModifiers = KeyModifiers.None;
    private string _pendingHotkeyActionText = string.Empty;

    public ObservableCollection<string> KeyBindingSetOptions { get; } = ["Global", "Character"];

    public ObservableCollection<HotkeyBindingViewModel> VisibleKeyBindings { get; } = [];

    public IRelayCommand OpenProfileScriptsCommand { get; private set; } = null!;

    public IRelayCommand OpenProfileHighlightsCommand { get; private set; } = null!;

    public IRelayCommand OpenProfileKeyBindingsCommand { get; private set; } = null!;

    public IRelayCommand OpenProfileFlagsCommand { get; private set; } = null!;

    public IRelayCommand OpenProfileAdvancedCommand { get; private set; } = null!;

    public IRelayCommand CloseProfileOverlayCommand { get; private set; } = null!;

    public IRelayCommand CloseLoginOverlayCommand { get; private set; } = null!;

    public IRelayCommand ShowLoginCommand { get; private set; } = null!;

    public IRelayCommand RemoveSelectedKeyBindingCommand { get; private set; } = null!;

    public IRelayCommand SavePendingKeyBindingCommand { get; private set; } = null!;

    public IRelayCommand CancelPendingKeyBindingCommand { get; private set; } = null!;

    public IRelayCommand ShowHelpPlaceholderCommand { get; private set; } = null!;

    public bool IsProfileOverlayVisible
    {
        get => _isProfileOverlayVisible;
        private set => SetProperty(ref _isProfileOverlayVisible, value);
    }

    public bool IsKeyBindingEditorVisible
    {
        get => _isKeyBindingEditorVisible;
        private set => SetProperty(ref _isKeyBindingEditorVisible, value);
    }

    public string SelectedKeyBindingSet
    {
        get => _selectedKeyBindingSet;
        set
        {
            if (SetProperty(ref _selectedKeyBindingSet, value))
            {
                RefreshVisibleKeyBindings();
            }
        }
    }

    public HotkeyBindingViewModel? SelectedHotkeyBinding
    {
        get => _selectedHotkeyBinding;
        set => SetProperty(ref _selectedHotkeyBinding, value);
    }

    public string PendingKeyGestureDisplay
    {
        get => _pendingKeyGestureDisplay;
        private set => SetProperty(ref _pendingKeyGestureDisplay, value);
    }

    public string PendingHotkeyActionText
    {
        get => _pendingHotkeyActionText;
        set => SetProperty(ref _pendingHotkeyActionText, value);
    }

    public string ProfileSectionTitle => _profileSection switch
    {
        ProfileSection.Scripts => "Scripts",
        ProfileSection.Highlights => "Highlights",
        ProfileSection.KeyBindings => "Key Bindings",
        ProfileSection.Aliases => "Aliases",
        ProfileSection.Game => "Game settings",
        ProfileSection.Flags => "Flags",
        ProfileSection.Advanced => "Advanced",
        _ => "Profile"
    };

    public bool IsScriptsSectionVisible => _profileSection == ProfileSection.Scripts;

    public bool IsHighlightsSectionVisible => _profileSection == ProfileSection.Highlights;

    public bool IsKeyBindingsSectionVisible => _profileSection == ProfileSection.KeyBindings;

    public bool IsFlagsSectionVisible => _profileSection == ProfileSection.Flags;

    public bool IsAdvancedSectionVisible => _profileSection == ProfileSection.Advanced;

    private void InitializeProfileShell()
    {
        OpenProfileScriptsCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Scripts));
        OpenProfileHighlightsCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Highlights));
        OpenProfileKeyBindingsCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.KeyBindings));
        OpenProfileFlagsCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Flags));
        OpenProfileAdvancedCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Advanced));
        CloseProfileOverlayCommand = new RelayCommand(CloseProfileOverlay);
        CloseLoginOverlayCommand = new RelayCommand(CloseLoginOverlay);
        ShowLoginCommand = new RelayCommand(() => IsLoginOverlayVisible = true);
        RemoveSelectedKeyBindingCommand = new RelayCommand(RemoveSelectedKeyBinding);
        SavePendingKeyBindingCommand = new RelayCommand(SavePendingKeyBinding);
        CancelPendingKeyBindingCommand = new RelayCommand(CancelPendingKeyBinding);
        ShowHelpPlaceholderCommand = new RelayCommand(ShowHelpPlaceholder);

        AddDefaultKeyBindings();
        LoadPersistedHotkeyBindings();
        RefreshVisibleKeyBindings();
        InitializeScripts();
        InitializeNewScript();
        InitializeHighlights();
        InitializeAliases();
        InitializeGameSettings();
        InitializeImport();
    }

    public void OpenProfileSection(ProfileSection section)
    {
        _profileSection = section;
        IsImportOverlayVisible = false;
        IsProfileOverlayVisible = true;
        if (section == ProfileSection.Scripts)
        {
            IsAddingScript = false;
            LoadScripts();
        }
        else if (section == ProfileSection.Aliases)
        {
            ReloadAliases();
        }
        else if (section == ProfileSection.Flags)
        {
            AskForFlags();
        }
        else if (section == ProfileSection.Game)
        {
            ShowGameSettings();
        }

        OnPropertyChanged(nameof(ProfileSectionTitle));
        OnPropertyChanged(nameof(IsScriptsSectionVisible));
        OnPropertyChanged(nameof(IsHighlightsSectionVisible));
        OnPropertyChanged(nameof(IsKeyBindingsSectionVisible));
        OnPropertyChanged(nameof(IsAliasesSectionVisible));
        OnPropertyChanged(nameof(IsGameSectionVisible));
        OnPropertyChanged(nameof(IsFlagsSectionVisible));
        OnPropertyChanged(nameof(IsAdvancedSectionVisible));
    }

    public void BeginAddKeyBinding()
    {
        _pendingHotkeyKey = Key.None;
        _pendingHotkeyModifiers = KeyModifiers.None;
        PendingKeyGestureDisplay = "Press the key combination";
        PendingHotkeyActionText = string.Empty;
        IsKeyBindingEditorVisible = true;
    }

    public void CapturePendingKeyGesture(Key key, KeyModifiers modifiers)
    {
        if (HotkeyFormatter.IsModifierOnly(key))
        {
            return;
        }

        _pendingHotkeyKey = key;
        _pendingHotkeyModifiers = HotkeyFormatter.Normalize(modifiers);
        PendingKeyGestureDisplay = HotkeyFormatter.Format(key, modifiers);
    }

    public async Task<HotkeyExecutionResult?> TryHandleHotkeyAsync(Key key, KeyModifiers modifiers, string currentText, int caretIndex)
    {
        var binding = ResolveBinding(key, modifiers);
        if (binding is null)
        {
            return null;
        }

        if (WraythKeys.IsBuiltIn(binding.ActionText))
        {
            await RunBuiltInAsync(binding.ActionText);
            return new HotkeyExecutionResult(CommandText, CommandText.Length);
        }

        var execution = ExpandAliases(binding.ActionText);
        return await ApplyHotkeyActionAsync(execution, currentText, caretIndex);
    }

    public bool HasHotkey(Key key, KeyModifiers modifiers) => ResolveBinding(key, modifiers) is not null;

    /// <summary>Asks the view to scroll the story: lines up or down, or an end.</summary>
    public event Action<string>? ScrollRequested;

    private async Task RunBuiltInAsync(string action)
    {
        switch (action.Trim('{', '}').ToLowerInvariant())
        {
            case "historyprev":
                RecallCommand(-1);
                return;
            case "historynext":
                RecallCommand(1);
                return;
            case "repeatlast":
                await RepeatCommandAsync(1);
                return;
            case "repeatsecondtolast":
                await RepeatCommandAsync(2);
                return;
            case "pausescript":
                if (HasTypedScript)
                {
                    PauseTypedScript();
                }
                else
                {
                    await SendRawCommandAsync(";pause", appendLocalEcho: true);
                }

                return;
            case "highlightsdialog":
                OpenProfileSection(ProfileSection.Highlights);
                return;
            case "macrosdialog":
                OpenProfileSection(ProfileSection.KeyBindings);
                return;
            case "importdialog":
                OpenWraythImport();
                return;
            case var scroll:
                ScrollRequested?.Invoke(scroll);
                return;
        }
    }

    private void ShowHelpPlaceholder()
    {
        AppendLines(StatusLines, DimTextBrush, "Help placeholder ready. Add About, docs, and release notes here next.");
        StatusLine = "Help placeholder ready.";
    }

    private void CloseProfileOverlay()
    {
        IsKeyBindingEditorVisible = false;
        IsProfileOverlayVisible = false;
    }

    private void CloseLoginOverlay()
    {
        IsLoginOverlayVisible = false;
    }

    private void SavePendingKeyBinding()
    {
        if (_pendingHotkeyKey == Key.None)
        {
            AppendLines(StatusLines, WarningBrush, "Capture a key combination before saving the binding.");
            StatusLine = "Capture a key combination before saving the binding.";
            return;
        }

        if (string.IsNullOrWhiteSpace(PendingHotkeyActionText))
        {
            AppendLines(StatusLines, WarningBrush, "Enter what the keybinding should do before saving.");
            StatusLine = "Enter a keybinding action before saving.";
            return;
        }

        _allKeyBindings.RemoveAll(binding =>
            binding.BindingSet.Equals(SelectedKeyBindingSet, StringComparison.OrdinalIgnoreCase) &&
            binding.Matches(_pendingHotkeyKey, _pendingHotkeyModifiers));

        var binding = new HotkeyBindingViewModel(
            SelectedKeyBindingSet,
            _pendingHotkeyKey,
            _pendingHotkeyModifiers,
            PendingHotkeyActionText.Trim());

        _allKeyBindings.Add(binding);
        PersistHotkeyBindings();
        RefreshVisibleKeyBindings();
        SelectedHotkeyBinding = VisibleKeyBindings.FirstOrDefault(item => ReferenceEquals(item, binding));
        IsKeyBindingEditorVisible = false;

        var message = $"Saved {binding.GestureDisplay} for {SelectedKeyBindingSet.ToLowerInvariant()} bindings.";
        AppendLines(StatusLines, PositiveBrush, message);
        StatusLine = message;
    }

    private void CancelPendingKeyBinding()
    {
        IsKeyBindingEditorVisible = false;
    }

    private void RemoveSelectedKeyBinding()
    {
        if (SelectedHotkeyBinding is null)
        {
            AppendLines(StatusLines, WarningBrush, "Select a keybinding to remove.");
            StatusLine = "Select a keybinding to remove.";
            return;
        }

        _allKeyBindings.Remove(SelectedHotkeyBinding);
        PersistHotkeyBindings();
        var removedGesture = SelectedHotkeyBinding.GestureDisplay;
        RefreshVisibleKeyBindings();

        var message = $"Removed {removedGesture} from {SelectedKeyBindingSet.ToLowerInvariant()} bindings.";
        AppendLines(StatusLines, PositiveBrush, message);
        StatusLine = message;
    }

    private HotkeyBindingViewModel? ResolveBinding(Key key, KeyModifiers modifiers)
    {
        return _allKeyBindings
            .Where(binding =>
                binding.BindingSet.Equals("Character", StringComparison.OrdinalIgnoreCase) ||
                binding.BindingSet.Equals("Global", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(binding => binding.BindingSet.Equals("Character", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(binding => binding.Matches(key, modifiers));
    }

    private async Task<HotkeyExecutionResult> ApplyHotkeyActionAsync(string actionText, string currentText, int caretIndex)
    {
        var working = currentText ?? string.Empty;
        var insertionIndex = Math.Clamp(caretIndex, 0, working.Length);
        var pendingSend = new List<string>();
        var cursorIndex = -1;

        for (var index = 0; index < actionText.Length; index++)
        {
            var current = actionText[index];
            if (current == '\\' && index + 1 < actionText.Length)
            {
                var command = char.ToLowerInvariant(actionText[++index]);
                switch (command)
                {
                    case 'x':
                        working = string.Empty;
                        insertionIndex = 0;
                        cursorIndex = -1;
                        break;

                    case 'r':
                        if (!string.IsNullOrWhiteSpace(working))
                        {
                            pendingSend.Add(working);
                        }

                        working = string.Empty;
                        insertionIndex = 0;
                        cursorIndex = -1;
                        break;

                    default:
                        working = working.Insert(insertionIndex, command.ToString());
                        insertionIndex += 1;
                        break;
                }

                continue;
            }

            if (current == '@')
            {
                cursorIndex = insertionIndex;
                continue;
            }

            working = working.Insert(insertionIndex, current.ToString());
            insertionIndex += 1;
        }

        foreach (var command in pendingSend)
        {
            await SubmitAsync(command);
        }

        CommandText = working;
        return new HotkeyExecutionResult(working, cursorIndex >= 0 ? cursorIndex : insertionIndex);
    }

    private void AddDefaultKeyBindings()
    {
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad7, KeyModifiers.None, "[NW]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad8, KeyModifiers.None, "[N]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad9, KeyModifiers.None, "[NE]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad4, KeyModifiers.None, "[W]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad5, KeyModifiers.None, "[OUT]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad6, KeyModifiers.None, "[E]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad1, KeyModifiers.None, "[SW]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad2, KeyModifiers.None, "[S]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad3, KeyModifiers.None, "[SE]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.NumPad0, KeyModifiers.None, "[DOWN]", isBuiltIn: true));
        _allKeyBindings.Add(new HotkeyBindingViewModel("Global", Key.Decimal, KeyModifiers.None, "[UP]", isBuiltIn: true));
    }

    /// <summary>Adds bindings to a set. A key that is already bound there takes the new action.</summary>
    private void PutBindings(string bindingSet, IReadOnlyCollection<HotkeyBindingViewModel> bindings)
    {
        foreach (var binding in bindings)
        {
            _allKeyBindings.RemoveAll(old => old.BindingSet == bindingSet && old.Matches(binding.Key, binding.Modifiers));
            _allKeyBindings.Add(new HotkeyBindingViewModel(bindingSet, binding.Key, binding.Modifiers, binding.ActionText));
        }

        PersistHotkeyBindings();
        RefreshVisibleKeyBindings();
    }

    private void LoadPersistedHotkeyBindings()
    {
        LoadPersistedBindingSet("Global", GetGlobalHotkeyProfilePath());

        // Or the last character's keys would follow you to one with none saved.
        _allKeyBindings.RemoveAll(binding => binding.BindingSet == "Character");
        var characterPath = GetCharacterHotkeyProfilePath();
        if (!string.IsNullOrWhiteSpace(characterPath))
        {
            LoadPersistedBindingSet("Character", characterPath);
        }
    }

    private void LoadPersistedBindingSet(string bindingSet, string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(path);
            var persisted = JsonSerializer.Deserialize<List<PersistedHotkeyBinding>>(json, HotkeyJsonOptions);
            if (persisted is null)
            {
                return;
            }

            _allKeyBindings.RemoveAll(binding => binding.BindingSet.Equals(bindingSet, StringComparison.OrdinalIgnoreCase));
            foreach (var binding in persisted)
            {
                if (!Enum.TryParse<Key>(binding.Key, ignoreCase: true, out var key))
                {
                    continue;
                }

                if (!Enum.TryParse<KeyModifiers>(binding.Modifiers, ignoreCase: true, out var modifiers))
                {
                    modifiers = KeyModifiers.None;
                }

                _allKeyBindings.Add(new HotkeyBindingViewModel(bindingSet, key, modifiers, binding.ActionText, binding.IsBuiltIn));
            }
        }
        catch (Exception ex)
        {
            AppendLines(StatusLines, WarningBrush, $"Unable to load {bindingSet.ToLowerInvariant()} hotkeys: {ex.Message}");
        }
    }

    private void PersistHotkeyBindings()
    {
        PersistBindingSet("Global", GetGlobalHotkeyProfilePath());

        var characterPath = GetCharacterHotkeyProfilePath();
        if (!string.IsNullOrWhiteSpace(characterPath))
        {
            PersistBindingSet("Character", characterPath);
        }
    }

    private void PersistBindingSet(string bindingSet, string path)
    {
        var bindings = _allKeyBindings
            .Where(binding => binding.BindingSet.Equals(bindingSet, StringComparison.OrdinalIgnoreCase))
            .OrderBy(binding => binding.GestureDisplay, StringComparer.OrdinalIgnoreCase)
            .Select(binding => new PersistedHotkeyBinding(
                binding.Key.ToString(),
                binding.Modifiers.ToString(),
                binding.ActionText,
                binding.IsBuiltIn))
            .ToList();

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (bindings.Count == 0)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return;
        }

        var json = JsonSerializer.Serialize(bindings, HotkeyJsonOptions);
        File.WriteAllText(path, json);
    }

    private string GetGlobalHotkeyProfilePath()
    {
        return Path.Combine(GetHotkeyProfilesDirectory(), "hotkeys.global.json");
    }

    private string? GetCharacterHotkeyProfilePath()
    {
        var characterScope = GetHotkeyCharacterScope();
        if (string.IsNullOrWhiteSpace(characterScope))
        {
            return null;
        }

        var sanitized = string.Concat(characterScope.Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)));
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return null;
        }

        return Path.Combine(GetHotkeyProfilesDirectory(), $"hotkeys.{sanitized.ToLowerInvariant()}.json");
    }

    private static string GetHotkeyProfilesDirectory()
    {
        var folder = Path.Combine(AppPaths.Root, "Profiles");
        var old = Path.Combine(AppContext.BaseDirectory, "RuntimeData", "Profiles");
        if (!Directory.Exists(folder) && Directory.Exists(old))
        {
            // They used to be kept beside the program, where another copy of it could not see them.
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var file in Directory.GetFiles(old, "*.json"))
                {
                    File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still there to copy by hand.
            }
        }

        return folder;
    }

    private string? GetHotkeyCharacterScope()
    {
        if (!string.IsNullOrWhiteSpace(_requestedCharacterName))
        {
            return _requestedCharacterName;
        }

        if (!string.IsNullOrWhiteSpace(SelectedLoginCharacter?.CharacterName))
        {
            return SelectedLoginCharacter.CharacterName;
        }

        return string.Equals(CharacterName, "Ironmantle", StringComparison.OrdinalIgnoreCase)
            ? null
            : CharacterName;
    }

    private void RefreshVisibleKeyBindings()
    {
        (Key Key, KeyModifiers Modifiers, string BindingSet)? selectedSignature = SelectedHotkeyBinding is null
            ? null
            : (SelectedHotkeyBinding.Key, SelectedHotkeyBinding.Modifiers, SelectedHotkeyBinding.BindingSet);

        VisibleKeyBindings.Clear();
        foreach (var binding in _allKeyBindings
                     .Where(item => item.BindingSet.Equals(SelectedKeyBindingSet, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(item => item.GestureDisplay, StringComparer.OrdinalIgnoreCase))
        {
            VisibleKeyBindings.Add(binding);
        }

        SelectedHotkeyBinding = selectedSignature is null
            ? VisibleKeyBindings.FirstOrDefault()
            : VisibleKeyBindings.FirstOrDefault(item =>
                item.Key == selectedSignature.Value.Key &&
                item.Modifiers == selectedSignature.Value.Modifiers &&
                item.BindingSet.Equals(selectedSignature.Value.BindingSet, StringComparison.OrdinalIgnoreCase));
    }

    private static string ExpandAliases(string actionText)
    {
        return BracketCommandRegex.Replace(actionText, match =>
        {
            var command = match.Groups["command"].Value.Trim();
            return string.IsNullOrWhiteSpace(command)
                ? match.Value
                : $"\\x{command}\\r";
        });
    }

    private sealed record PersistedHotkeyBinding(string Key, string Modifiers, string ActionText, bool IsBuiltIn);
}
