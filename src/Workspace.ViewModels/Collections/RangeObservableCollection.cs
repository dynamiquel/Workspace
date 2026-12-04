using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Workspace.ViewModels.Collections;

/// <summary>An observable collection that adds or removes a run of items with one change event.</summary>
public sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    private static readonly PropertyChangedEventArgs CountChanged = new(nameof(Count));
    private static readonly PropertyChangedEventArgs IndexerChanged = new("Item[]");

    public void AddRange(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return;
        }

        CheckReentrancy();
        var start = Items.Count;
        foreach (var item in items)
        {
            Items.Add(item);
        }

        Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, items.ToList(), start));
    }

    /// <summary>Removes the first <paramref name="count"/> items.</summary>
    public void RemoveFromStart(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        count = Math.Min(count, Items.Count);
        if (count == 0)
        {
            return;
        }

        CheckReentrancy();
        var removed = new List<T>(count);
        for (var i = 0; i < count; i++)
        {
            removed.Add(Items[i]);
        }

        // List<T>.RemoveRange is one copy; the base Items is a List<T> for ObservableCollection's default constructor.
        if (Items is List<T> list)
        {
            list.RemoveRange(0, count);
        }
        else
        {
            for (var i = 0; i < count; i++)
            {
                Items.RemoveAt(0);
            }
        }

        Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, 0));
    }

    public void InsertRange(int index, IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, Items.Count);
        if (items.Count == 0)
        {
            return;
        }

        CheckReentrancy();
        var added = items.ToList();
        if (Items is List<T> list)
        {
            list.InsertRange(index, added);
        }
        else
        {
            for (var i = 0; i < added.Count; i++)
            {
                Items.Insert(index + i, added[i]);
            }
        }

        Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, index));
    }

    public void RemoveRange(int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index + count, Items.Count);
        if (count == 0)
        {
            return;
        }

        CheckReentrancy();
        var removed = new List<T>(count);
        for (var i = 0; i < count; i++)
        {
            removed.Add(Items[index + i]);
        }

        if (Items is List<T> list)
        {
            list.RemoveRange(index, count);
        }
        else
        {
            for (var i = 0; i < count; i++)
            {
                Items.RemoveAt(index);
            }
        }

        Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, index));
    }

    /// <summary>Replaces every item with one Reset.</summary>
    public void ReplaceAll(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CheckReentrancy();
        Items.Clear();
        if (Items is List<T> list)
        {
            list.AddRange(items);
        }
        else
        {
            foreach (var item in items)
            {
                Items.Add(item);
            }
        }

        Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    private void Raise(NotifyCollectionChangedEventArgs change)
    {
        OnPropertyChanged(CountChanged);
        OnPropertyChanged(IndexerChanged);
        OnCollectionChanged(change);
    }
}
