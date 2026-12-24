// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace BSH.MainApp.Models;

/// <summary>
/// Observable collection that can replace every item with one reset notification.
/// </summary>
public sealed class ResettableObservableCollection<T> : ObservableCollection<T>
{
    /// <summary>
    /// Replaces the contents and raises a single <see cref="NotifyCollectionChangedAction.Reset"/>.
    /// </summary>
    public void ReplaceAll(IEnumerable<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
