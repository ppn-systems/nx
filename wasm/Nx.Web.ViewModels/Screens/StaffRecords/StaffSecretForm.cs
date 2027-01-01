// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>
/// What a form does with one protected value. It starts empty, and an empty field keeps what is stored: the value itself
/// is never put into it.
/// </summary>
public sealed class StaffSecretForm
{
    internal StaffSecretForm(bool entered) => this.IsStored = entered;

    /// <summary>Gets a value indicating whether something is stored.</summary>
    public bool IsStored { get; internal set; }

    /// <summary>Gets or sets whether the stored value is kept, changed or removed.</summary>
    public StaffValueAction Action { get; set; }

    /// <summary>Gets or sets what is typed.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets what the save does: nothing typed keeps.</summary>
    public StaffValueAction Chosen
        => this.IsStored && this.Action == StaffValueAction.Clear ? StaffValueAction.Clear
            : this.Text.Trim().Length > 0 && (!this.IsStored || this.Action == StaffValueAction.Set) ? StaffValueAction.Set
            : StaffValueAction.Keep;

    internal StaffSecretEdit Edit()
        => this.Chosen switch
        {
            StaffValueAction.Clear => StaffSecretEdit.Clear,
            StaffValueAction.Set => StaffSecretEdit.Set(this.Text.Trim()),
            StaffValueAction.Keep or _ => StaffSecretEdit.Keep,
        };

    internal bool IsStoredAfterSave => this.Chosen switch
    {
        StaffValueAction.Clear => false,
        StaffValueAction.Set => true,
        StaffValueAction.Keep or _ => this.IsStored,
    };

    internal void Empty()
    {
        this.Action = StaffValueAction.Keep;
        this.Text = string.Empty;
    }
}
