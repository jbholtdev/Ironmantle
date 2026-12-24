using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Media;
using Ironmantle.Controls;

namespace Ironmantle.ViewModels;

/// <summary>One thing in the file that can be ticked for import.</summary>
public sealed class ImportItemViewModel(string title, string details, object payload, string? problem = null) : ViewModelBase
{
    private bool _isSelected = problem is null;

    public string Title { get; } = title;

    public string Details { get; } = problem ?? details;

    public object Payload { get; } = payload;

    public bool CanImport { get; } = problem is null;

    public IBrush Foreground { get; init; } = HudTheme.Ink;

    public IBrush Background { get; init; } = HudTheme.Clear;

    public Action? Changed { get; set; }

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

    public ImportGroupViewModel(string name, string about, IEnumerable<ImportItemViewModel> items, string? character, bool hasScopes)
    {
        Name = name;
        About = about;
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

    public string About { get; }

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

    private void ShowItems()
    {
        Shown.Clear();
        foreach (var item in Items.Where(item =>
                     item.Title.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase) || item.Details.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            Shown.Add(item);
        }
    }

    private void OnItemChanged()
    {
        if (!_bulk)
        {
            OnPropertyChanged(nameof(IsSelected));
            OnPropertyChanged(nameof(Count));
        }
    }
}
