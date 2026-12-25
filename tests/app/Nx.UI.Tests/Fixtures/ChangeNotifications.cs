// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>Checks that a view model says so whenever one of its public values is no longer what it was.</summary>
internal static class ChangeNotifications
{
    /// <summary>
    /// Runs <paramref name="act"/> and requires a <see cref="INotifyPropertyChanged.PropertyChanged"/> for every
    /// public readable property of <typeparamref name="T"/> whose value it changed, raised late enough that a view
    /// reading it then got the new value. Returns the names that changed.
    /// </summary>
    public static IReadOnlyList<string> AssertAllRaised<T>(T source, string step, Action act)
        where T : class, INotifyPropertyChanged
    {
        PropertyInfo[] properties =
        [
            .. typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(static p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0),
        ];
        object?[] before = [.. properties.Select(p => p.GetValue(source))];

        // What a view would show: the value it read at the last notification.
        Dictionary<string, object?> shown = new(StringComparer.Ordinal);

        void Note(object? sender, PropertyChangedEventArgs e)
        {
            foreach (PropertyInfo property in properties)
            {
                if (string.IsNullOrEmpty(e.PropertyName) || property.Name == e.PropertyName)
                {
                    shown[property.Name] = property.GetValue(source);
                }
            }
        }

        source.PropertyChanged += Note;
        try
        {
            act();
        }
        finally
        {
            source.PropertyChanged -= Note;
        }

        object?[] after = [.. properties.Select(p => p.GetValue(source))];
        string[] changed = [.. properties.Where((_, i) => !Equals(before[i], after[i])).Select(static p => p.Name)];
        string[] stale =
        [
            .. properties.Where((p, i) => !Equals(before[i], after[i]) && !(shown.TryGetValue(p.Name, out object? read) && Equals(read, after[i])))
                .Select(static p => p.Name),
        ];
        Assert.True(stale.Length == 0, $"{typeof(T).Name}, {step}: a view still shows the old value of: {string.Join(", ", stale)}");
        return changed;
    }
}
