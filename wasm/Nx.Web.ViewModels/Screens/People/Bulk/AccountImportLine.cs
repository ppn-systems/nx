// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens.People.Bulk;

/// <summary>One thing wrong with a line of the file.</summary>
/// <param name="Key">Localization key.</param>
/// <param name="Argument">Value of the key's placeholder, when it has one.</param>
public sealed record ImportProblem(string Key, string? Argument = null);

/// <summary>One account line of the file as previewed.</summary>
public sealed record AccountImportLine(int Line, string Name, string Email, IReadOnlyList<string> RoleSlugs, IReadOnlyList<ImportProblem> Problems)
{
    /// <summary>Gets a value indicating whether the account can be created.</summary>
    public bool IsValid => this.Problems.Count == 0;
}
