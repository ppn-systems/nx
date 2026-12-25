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
    /// public readable property of <typeparamref name="T"/> whose value it changed. Returns the names that changed.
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
        HashSet<string> raised = new(StringComparer.Ordinal);

        void Note(object? sender, PropertyChangedEventArgs e) => _ = raised.Add(e.PropertyName ?? string.Empty);

        source.PropertyChanged += Note;
        try
        {
            act();
        }
        finally
        {
            source.PropertyChanged -= Note;
        }

        string[] changed = [.. properties.Where((p, i) => !Equals(before[i], p.GetValue(source))).Select(static p => p.Name)];
        string[] silent = raised.Contains(string.Empty) ? [] : [.. changed.Where(name => !raised.Contains(name))];
        Assert.True(silent.Length == 0, $"{typeof(T).Name}, {step}: changed without PropertyChanged: {string.Join(", ", silent)}");
        return changed;
    }
}
