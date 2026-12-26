using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Controls;

namespace Ironmantle.ViewModels;

/// <summary>One thing in the file that can be ticked for import.</summary>
public sealed class ImportItemViewModel(string title, string details, object payload, string? problem = null) : ViewModelBase
{
    private bool _isSelected = problem is null;
    private string? _target;
    private IRelayCommand<string>? _sendTo;

    public string Title { get; } = title;

    public string Details { get; } = problem ?? details;

    public object Payload { get; } = payload;

    public bool CanImport { get; } = problem is null;

    public IBrush Foreground { get; init; } = HudTheme.Ink;

    public IBrush Background { get; init; } = HudTheme.Clear;

    public Action? Changed { get; set; }

    /// <summary>For a hotkey, the set it goes to: "Global", "Character", or null while nobody has said.</summary>
    public string? Target
    {
        get => _target;
        set
        {
            if (CanImport && SetProperty(ref _target, value))
            {
                OnPropertyChanged(nameof(IsForGlobal));
                OnPropertyChanged(nameof(IsForCharacter));
                Changed?.Invoke();
            }
        }
    }

    public bool IsForGlobal => Target == "Global";

    public bool IsForCharacter => Target == "Character";

    public bool HasTargets { get; init; }

    public string? Character { get; init; }

    public bool HasCharacterTarget => HasTargets && Character is not null;

    /// <summary>Choosing where a key goes also ticks it.</summary>
    public IRelayCommand<string> SendToCommand => _sendTo ??= new RelayCommand<string>(target =>
    {
        Target = target;
        IsSelected = true;
    });

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value && CanImport))
            {
                Changed?.Invoke();
            }
        }
    }
}

/// <summary>Highlights, scripts or hotkeys: a tick box for all of them and one for each.</summary>
public sealed class ImportGroupViewModel : ViewModelBase
{
    private readonly bool _hasScopes;
    private string _filter = string.Empty;
    private bool _toAll = true;
    private bool _toCharacter;
    private bool _isOpen;
    private bool _bulk;

    public ImportGroupViewModel(string name, string about, IEnumerable<ImportItemViewModel> items, string? character, bool hasScopes, bool hasTargets = false)
    {
        Name = name;
        _about = about;
        HasTargets = hasTargets;
        SendShownToCommand = new RelayCommand<string>(SendShownTo);
        Items = items.ToList();
        Character = character;
        _hasScopes = hasScopes;
        foreach (var item in Items)
        {
            item.Changed = OnItemChanged;
        }

        Filter = string.Empty;
        ShowItems();
    }

    public string Name { get; }

    private readonly string _about;

    public string About => Undecided == 0 ? _about : $"{Undecided} still need {(Character is null ? "\"Global\"" : $"Global or {Character}")} chosen";

    /// <summary>Hotkeys: each one says for itself which set it goes to.</summary>
    public bool HasTargets { get; }

    public bool HasCharacterTarget => HasTargets && Character is not null;

    public int Undecided => HasTargets ? Selected.Count(item => item.Target is null) : 0;

    public IRelayCommand<string> SendShownToCommand { get; }

    public string ShownLabel => $"Put the {Shown.Count(item => item.IsSelected)} ticked keys listed here in";

    private void SendShownTo(string? target)
    {
        _bulk = true;
        foreach (var item in Shown.Where(item => item.IsSelected))
        {
            item.Target = target;
        }

        _bulk = false;
        OnItemChanged();
    }

    public IReadOnlyList<ImportItemViewModel> Items { get; }

    public ObservableCollection<ImportItemViewModel> Shown { get; } = [];

    public string? Character { get; }

    public bool HasScopes => _hasScopes;

    public bool HasCharacterScope => _hasScopes && Character is not null;

    public string CharacterLabel => $"{Character} only";

    public bool ToAll
    {
        get => _toAll;
        set => SetProperty(ref _toAll, value);
    }

    public bool ToCharacter
    {
        get => _toCharacter;
        set => SetProperty(ref _toCharacter, value);
    }

    public bool IsOpen
    {
        get => _isOpen;
        set => SetProperty(ref _isOpen, value);
    }

    public IEnumerable<ImportItemViewModel> Selected => Items.Where(item => item.IsSelected);

    public string Count => $"{Selected.Count()} of {Items.Count}";

    /// <summary>Ticked, unticked, or null when only some are.</summary>
    public bool? IsSelected
    {
        get
        {
            var able = Items.Count(item => item.CanImport);
            var on = Selected.Count();
            return on == 0 ? false : on == able ? true : null;
        }
        set
        {
            // A click on a half-ticked box arrives as null; take it as "none".
            _bulk = true;
            foreach (var item in Items)
            {
                item.IsSelected = value == true;
            }

            _bulk = false;
            OnItemChanged();
        }
    }

    public string Filter
    {
        get => _filter;
        set
        {
            if (SetProperty(ref _filter, value ?? string.Empty))
            {
                ShowItems();
            }
        }
    }

    /// <summary>Ticks or unticks many and tells the page once.</summary>
    public void Tick(IEnumerable<ImportItemViewModel> items, bool on)
    {
        _bulk = true;
        foreach (var item in items)
        {
            item.IsSelected = on;
        }

        _bulk = false;
        OnItemChanged();
    }

    private void ShowItems()
    {
        Shown.Clear();
        foreach (var item in Items.Where(item =>
                     item.Title.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase) || item.Details.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            Shown.Add(item);
        }

        OnPropertyChanged(nameof(ShownLabel));
    }

    private void OnItemChanged()
    {
        if (!_bulk)
        {
            OnPropertyChanged(nameof(IsSelected));
            OnPropertyChanged(nameof(Count));
            OnPropertyChanged(nameof(About));
            OnPropertyChanged(nameof(ShownLabel));
        }
    }
}
