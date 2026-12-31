// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>Result of one <see cref="MemberDialogGate.SendAsync"/> call.</summary>
/// <param name="Sent">Whether the request was actually sent (a client existed and the gate was free).</param>
/// <param name="ErrorKey">Localization key of the failure, or <see langword="null"/> when none.</param>
public readonly record struct MemberDialogOutcome(bool Sent, string? ErrorKey)
{
    /// <summary>Gets a value indicating whether the request was sent and succeeded.</summary>
    public bool Succeeded => this.Sent && this.ErrorKey is null;
}
