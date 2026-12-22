// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>
/// Alphabetical group of <see cref="FriendContactItemViewModel"/> entries under a single section letter.
/// </summary>
public sealed class ContactAlphaGroupViewModel
{
    /// <summary>Initializes a new <see cref="ContactAlphaGroupViewModel"/>.</summary>
    public ContactAlphaGroupViewModel(string letter, IReadOnlyList<FriendContactItemViewModel> items)
    {
        this.Letter = letter;
        this.Items = items;
    }

    /// <summary>Uppercase section header letter (e.g. <c>A</c>, <c>B</c>, <c>#</c>).</summary>
    public string Letter { get; }

    /// <summary>Friends sorted under this letter.</summary>
    public IReadOnlyList<FriendContactItemViewModel> Items { get; }
}
