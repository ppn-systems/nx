// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Shell;

/// <summary>The question before a member signs out. Every button that offers to sign out asks it first.</summary>
public sealed partial class AppShellViewModel
{
    // The account the question is about: an answer never signs out another one.
    private string? _signOutScopeKey;

    /// <summary>True while the question whether to sign out is on screen.</summary>
    [ObservableProperty]
    public partial bool IsAskingSignOut { get; set; }

    /// <summary>Asks whether to sign out of the shown account; nothing is sent until the answer.</summary>
    [RelayCommand]
    private void AskSignOut()
    {
        if (this.ActiveWorkspace is null)
        {
            return;
        }

        _signOutScopeKey = this.ActiveWorkspace.Account.ScopeKey;
        this.IsAskingSignOut = true;
    }

    /// <summary>Keeps the member signed in.</summary>
    [RelayCommand]
    private void CancelSignOut()
    {
        _signOutScopeKey = null;
        this.IsAskingSignOut = false;
    }

    /// <summary>Signs out of the account the question was asked about.</summary>
    [RelayCommand]
    private async Task ConfirmSignOutAsync()
    {
        string? asked = _signOutScopeKey;
        this.CancelSignOut();
        if (asked is null || !string.Equals(this.ActiveWorkspace?.Account.ScopeKey, asked, StringComparison.Ordinal))
        {
            return;
        }

        this.Settings.Close();
        await this.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
    }
}
