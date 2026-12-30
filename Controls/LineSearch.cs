using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>Keeps a copy of a panel's lines with only those that have every word typed.</summary>
public sealed class LineSearch
{
    private readonly ObservableCollection<FeedLineViewModel> _all;
    private string _typed = string.Empty;

    public LineSearch(ObservableCollection<FeedLineViewModel> all)
    {
        _all = all;
        Fill();
        all.CollectionChanged += OnChanged;
    }

    public ObservableCollection<FeedLineViewModel> Found { get; } = [];

    public void Find(string? typed)
    {
        typed = (typed ?? string.Empty).Trim();
        if (!typed.Equals(_typed, StringComparison.OrdinalIgnoreCase))
        {
            _typed = typed;
            Fill();
        }
    }

    private bool Matches(FeedLineViewModel line) =>
        _typed.Length == 0 || ShopKeeper.Matches(string.Concat(line.Segments.Select(segment => segment.Text)), _typed);

    private void Fill()
    {
        Found.Clear();
        foreach (var line in _all.Where(Matches))
        {
            Found.Add(line);
        }
    }

    private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewStartingIndex + e.NewItems!.Count == _all.Count:
                foreach (var line in e.NewItems.Cast<FeedLineViewModel>().Where(Matches))
                {
                    Found.Add(line);
                }

                break;

            // The oldest lines make room for new ones.
            case NotifyCollectionChangedAction.Remove when e.OldStartingIndex == 0:
                foreach (var line in e.OldItems!)
                {
                    if (Found.Count > 0 && ReferenceEquals(Found[0], line))
                    {
                        Found.RemoveAt(0);
                    }
                }

                break;

            default:
                Fill();
                break;
        }
    }
}
