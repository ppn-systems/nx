// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>
/// Alphabet section header row of the flat Friends list.
/// </summary>
public sealed class ContactAlphaHeaderRowViewModel : ContactListRowViewModel
{
    /// <summary>Initializes a new <see cref="ContactAlphaHeaderRowViewModel"/>.</summary>
    public ContactAlphaHeaderRowViewModel(string letter) => this.Letter = letter;

    /// <summary>Uppercase section header letter (e.g. <c>A</c>, <c>B</c>, <c>#</c>).</summary>
    public string Letter { get; }
}
