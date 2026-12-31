// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Socket.Storage;

namespace Nx.Web.ViewModels.Screens.FileLibrary;

/// <summary>
/// The files chosen on the file library page to be deleted: only files that can be deleted by their place, and at most
/// <see cref="Max"/> at once. In memory only.
/// </summary>
public sealed class LibraryChoice
{
    /// <summary>The most files chosen at once.</summary>
    public const int Max = 200;

    private readonly Dictionary<Guid, LibraryFileSnapshot> _chosen = [];
    private Guid _anchor;

    /// <summary>How many files are chosen.</summary>
    public int Count => _chosen.Count;

    /// <summary>Their size together.</summary>
    public long Bytes => _chosen.Values.Sum(static f => f.SizeBytes);

    /// <summary>Whether no more can be chosen.</summary>
    public bool IsFull => _chosen.Count >= Max;

    /// <summary>Whether this file is chosen.</summary>
    public bool Has(Guid file) => _chosen.ContainsKey(file);

    /// <summary>
    /// A press on the box of a card: ticks or unticks it. With Shift, every card from the one pressed before to this one
    /// is chosen. <paramref name="shown"/> is the list as it is on the page.
    /// </summary>
    public void Press(LibraryFileSnapshot file, bool shift, List<LibraryFileSnapshot> shown)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(shown);
        if (!LibraryRules.CanDeleteHere(file))
        {
            return;
        }

        int from = shift ? IndexOf(shown, _anchor) : -1;
        int to = IndexOf(shown, file.ObjectId);
        _anchor = file.ObjectId;
        if (from >= 0 && to >= 0)
        {
            int step = from <= to ? 1 : -1;
            for (int i = from; i != to + step; i += step)
            {
                this.Add(shown[i]);
            }
        }
        else if (!_chosen.Remove(file.ObjectId))
        {
            this.Add(file);
        }
    }

    /// <summary>Chooses the files that are on the page, never more.</summary>
    public void All(IReadOnlyList<LibraryFileSnapshot> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        foreach (LibraryFileSnapshot file in shown)
        {
            this.Add(file);
        }
    }

    /// <summary>Unticks one file.</summary>
    public void Remove(Guid file) => _ = _chosen.Remove(file);

    /// <summary>Unticks every file.</summary>
    public void Clear()
    {
        _chosen.Clear();
        _anchor = Guid.Empty;
    }

    private void Add(LibraryFileSnapshot file)
    {
        if (!this.IsFull && LibraryRules.CanDeleteHere(file))
        {
            _ = _chosen.TryAdd(file.ObjectId, file);
        }
    }

    private static int IndexOf(IReadOnlyList<LibraryFileSnapshot> shown, Guid file)
    {
        for (int i = 0; i < shown.Count; i++)
        {
            if (shown[i].ObjectId == file)
            {
                return i;
            }
        }

        return -1;
    }
}
