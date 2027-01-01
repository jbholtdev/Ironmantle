using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

public sealed record VariableRow(string Name, string Value, string Note);

public sealed partial class MainWindowViewModel
{
    // A highlighted login choice needn't be the character whose window is playing.
    private string? VariableCharacter => string.IsNullOrWhiteSpace(_hudCharacter) ? null : _hudCharacter;
    private string _variableScope = AllCharacters;
    private VariableRow? _selectedVariable;
    private string _variableName = string.Empty;
    private string _variableValue = string.Empty;
    private string _variableNote = string.Empty;

    public bool IsVariablesSectionVisible => _profileSection == ProfileSection.Variables;
    public ObservableCollection<string> VariableScopes { get; } = [AllCharacters];
    public ObservableCollection<VariableRow> VariableRows { get; } = [];
    public IRelayCommand OpenProfileVariablesCommand { get; private set; } = null!;
    public IRelayCommand NewVariableCommand { get; private set; } = null!;
    public IRelayCommand SaveVariableCommand { get; private set; } = null!;
    public IRelayCommand RemoveVariableCommand { get; private set; } = null!;

    public string VariableScope
    {
        get => _variableScope;
        set
        {
            if (value is not null && SetProperty(ref _variableScope, value))
            {
                ShowVariables();
            }
        }
    }

    public VariableRow? SelectedVariable
    {
        get => _selectedVariable;
        set
        {
            if (!SetProperty(ref _selectedVariable, value)) return;
            OnPropertyChanged(nameof(HasSelectedVariable));
            if (value is null) return;
            VariableKey = value.Name;
            VariableValue = value.Value;
            VariableNote = string.Empty;
        }
    }

    public bool HasSelectedVariable => SelectedVariable is not null;

    public string VariableKey
    {
        get => _variableName;
        set => SetProperty(ref _variableName, value ?? string.Empty);
    }

    public string VariableValue
    {
        get => _variableValue;
        set => SetProperty(ref _variableValue, value ?? string.Empty);
    }

    public string VariableNote
    {
        get => _variableNote;
        private set => SetProperty(ref _variableNote, value);
    }

    private void InitializeVariables()
    {
        OpenProfileVariablesCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Variables));
        NewVariableCommand = new RelayCommand(ClearVariable);
        SaveVariableCommand = new RelayCommand(() => EditVariable(remove: false));
        RemoveVariableCommand = new RelayCommand(() => EditVariable(remove: true));
    }

    private void ReloadVariables()
    {
        var character = VariableCharacter;
        if (character is not null && !VariableScopes.Contains(character))
        {
            VariableScopes.Add(character);
        }

        foreach (var old in VariableScopes.Where(scope => scope != AllCharacters && scope != character).ToList())
        {
            VariableScopes.Remove(old);
        }

        SetProperty(ref _variableScope, character ?? AllCharacters, nameof(VariableScope));
        ShowVariables();
    }

    private void ClearVariable()
    {
        SelectedVariable = null;
        VariableKey = VariableValue = VariableNote = string.Empty;
    }

    private static bool IsVariableError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;

    private IEnumerable<VariableRow> VariablesFor(bool global)
    {
        var character = VariableCharacter;
        var shared = CommandVariables.Read(null);
        var personal = character is null ? [] : CommandVariables.Read(character);
        foreach (var (name, value) in (global ? shared : personal).OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var overridden = personal.ContainsKey(name) && shared.ContainsKey(name);
            yield return new VariableRow(name, value, !overridden ? string.Empty :
                global ? $"Overridden by {character}" : "Overrides shared");
        }
    }

    private bool ShowVariables()
    {
        ClearVariable();
        VariableRows.Clear();
        try
        {
            foreach (var row in VariablesFor(VariableScope == AllCharacters)) VariableRows.Add(row);
            return true;
        }
        catch (Exception ex) when (IsVariableError(ex))
        {
            VariableNote = $"Could not read variables: {ex.Message}";
            return false;
        }
    }

    private void EditVariable(bool remove)
    {
        if (remove && SelectedVariable is null) return;
        var name = SelectedVariable?.Name ?? VariableKey.Trim();
        if (!name.StartsWith('$')) name = "$" + name;
        try
        {
            if (VariableScope != AllCharacters && VariableScope != VariableCharacter)
            {
                VariableNote = "Open Variables again to choose the active character.";
                return;
            }

            var message = ChangeVariable(VariableScope == AllCharacters, name, remove ? null : VariableValue.Trim());
            if (!ShowVariables()) return;
            if (!remove) SelectedVariable = VariableRows.FirstOrDefault(row => Aliases.Same(row.Name, name));
            VariableNote = message;
        }
        catch (Exception ex) when (IsVariableError(ex))
        {
            VariableNote = ex.Message;
        }
    }

    private string ChangeVariable(bool global, string name, string? value)
    {
        var character = global ? null : VariableCharacter ?? throw new InvalidDataException(
            "Choose a character first, or use --global for all characters.");
        var scope = character ?? "all characters";
        if (!CommandVariables.Change(character, name, value)) return $"No {name} saved for {scope}.";
        return value is null ? $"Removed {name} for {scope}." : $"Saved {name} = {value} for {scope}.";
    }

    private void RunImVariable(string text)
    {
        static bool TakeGlobal(ref string input)
        {
            var (flag, after) = Cut(input);
            if (!Aliases.Same(flag, "--global")) return false;
            input = after;
            return true;
        }

        var global = TakeGlobal(ref text);
        var (word, rest) = Cut(text);
        var action = word.ToLowerInvariant();
        var argument = action is "remove" or "delete" or "set" or "add" or "list" ? rest : text;
        global = global || TakeGlobal(ref argument);

        try
        {
            if (action is "" or "list" && argument.Length == 0)
            {
                ListVariables(true);
                if (!global && VariableCharacter is not null) ListVariables(false);
                return;
            }

            var at = argument.IndexOf('=');
            if (action is "remove" or "delete")
            {
                Im(ChangeVariable(global, argument, null));
            }
            else if (action != "list" && at > 0)
            {
                Im(ChangeVariable(global, argument[..at].Trim(), argument[(at + 1)..].Trim()));
            }
            else
            {
                Im("Try !im variable $name=value, !im variable remove $name or !im variable list. Add --global after variable for all characters.");
                return;
            }

            if (IsVariablesSectionVisible) ShowVariables();
        }
        catch (Exception ex) when (IsVariableError(ex))
        {
            Im($"Could not work with variables: {ex.Message}");
        }

        void ListVariables(bool shared)
        {
            var rows = VariablesFor(shared).ToList();
            Im($"variables for {(shared ? "all characters" : VariableCharacter)}: {(rows.Count == 0 ? "none" : rows.Count)}");
            ImList(rows.Select(row => $"  {row.Name} = {row.Value}" + (row.Note.Length == 0 ? "" : $"  ({row.Note})")));
        }
    }
}
