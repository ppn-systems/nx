// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Which parts of the pages are folded, by the kind of part and never by whom it shows. In memory only, and empty again
/// after sign-out.
/// </summary>
public sealed class PageFolds
{
    private readonly Dictionary<string, bool> _chosen = new(StringComparer.Ordinal);

    /// <summary>Returns the folds of <paramref name="session"/>.</summary>
    public static PageFolds For(AdminSession session)
    {
        PageFolds folds = new();
        folds.Watch(session);
        return folds;
    }

    /// <summary>Forgets everything from now on whenever <paramref name="session"/> signs out.</summary>
    public void Watch(AdminSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.Changed += () => this.Follow(session.State);
    }

    /// <summary>Raised when a part may look different.</summary>
    public event Action? Changed;

    /// <summary>Gets the kind a link has led to: it is open whatever was chosen for it, until it is toggled or left.</summary>
    public string? Led { get; private set; }

    /// <summary>Returns whether a part of <paramref name="kind"/> is folded.</summary>
    /// <param name="kind">The kind of part.</param>
    /// <param name="foldedAtFirst">What holds while nothing was chosen for this kind.</param>
    public bool IsFolded(string kind, bool foldedAtFirst = false)
        => this.Led != kind && (_chosen.TryGetValue(kind, out bool folded) ? folded : foldedAtFirst);

    /// <summary>Folds or opens every part of <paramref name="kinds"/>, and remembers it.</summary>
    public void Set(bool folded, params ReadOnlySpan<string> kinds)
    {
        foreach (string kind in kinds)
        {
            _chosen[kind] = folded;
            if (this.Led == kind)
            {
                this.Led = null;
            }
        }

        this.Changed?.Invoke();
    }

    /// <summary>A link leads to a part: it opens without changing what is remembered.</summary>
    public void Lead(string kind)
    {
        this.Led = kind;
        this.Changed?.Invoke();
    }

    /// <summary>The page a link led to was left.</summary>
    public void Unlead()
    {
        if (this.Led is not null)
        {
            this.Led = null;
            this.Changed?.Invoke();
        }
    }

    /// <summary>Forgets everything when the member is no longer signed in.</summary>
    public void Follow(AdminState state)
    {
        if (state != AdminState.SignedIn)
        {
            _chosen.Clear();
            this.Led = null;
        }
    }
}
