// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using BSH.MainApp.Models;
using NUnit.Framework;

namespace BSH.Test;

public class ResettableObservableCollectionTests
{
    [Test]
    public void ReplaceAll_RaisesOneResetAndKeepsTheNewItems()
    {
        var collection = new ResettableObservableCollection<string> { "old" };
        var actions = new System.Collections.Generic.List<NotifyCollectionChangedAction>();
        collection.CollectionChanged += (_, e) => actions.Add(e.Action);

        collection.ReplaceAll(["a", "b", "c"]);

        Assert.That(collection, Is.EqualTo(new[] { "a", "b", "c" }));
        Assert.That(actions, Is.EqualTo(new[] { NotifyCollectionChangedAction.Reset }));
    }

    [Test]
    public void ReplaceAll_WithNoItems_ClearsTheCollectionInOneReset()
    {
        var collection = new ResettableObservableCollection<string> { "old" };
        var actions = new List<NotifyCollectionChangedAction>();
        var properties = new List<string?>();
        collection.CollectionChanged += (_, e) => actions.Add(e.Action);
        ((INotifyPropertyChanged)collection).PropertyChanged += (_, e) => properties.Add(e.PropertyName);

        collection.ReplaceAll([]);

        Assert.That(collection, Is.Empty);
        Assert.That(actions, Is.EqualTo(new[] { NotifyCollectionChangedAction.Reset }));
        Assert.That(properties, Is.EqualTo(new[] { nameof(collection.Count), "Item[]" }));
    }
}
