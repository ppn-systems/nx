// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Onboarding;

/// <summary>
/// The screen of an account whose data is closed until the server answers. It holds the name of the organization and
/// nothing of what is stored: no conversation, no name of a person, no count.
/// </summary>
public sealed partial class ClosedAccountViewModel : ObservableObject
{
    private readonly LocalizationService _loc;

    internal ClosedAccountViewModel(string scopeKey, string organizationName, LocalizationService loc, Func<Task> signOut)
    {
        this.ScopeKey = scopeKey;
        this.OrganizationName = organizationName;
        _loc = loc;
        this.SignOutCommand = new AsyncRelayCommand(signOut);
    }

    /// <summary>The account.</summary>
    public string ScopeKey { get; }

    /// <summary>Organization name of the account.</summary>
    public string OrganizationName { get; }

    /// <summary>True when the server did not answer, so the screen says that a connection is needed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(Message))]
    public partial bool NeedsConnection { get; set; }

    /// <summary>What the screen says first.</summary>
    public string Title => _loc.Get(this.NeedsConnection ? nameof(LocalizationService.ClosedDataOfflineTitle) : nameof(LocalizationService.ClosedDataConnectingTitle));

    /// <summary>What the screen says below the title.</summary>
    public string Message => _loc.Get(this.NeedsConnection ? nameof(LocalizationService.ClosedDataOfflineMessage) : nameof(LocalizationService.ClosedDataConnectingMessage));

    /// <summary>Signs this account out.</summary>
    public IAsyncRelayCommand SignOutCommand { get; }

    internal void Relocalize()
    {
        this.OnPropertyChanged(nameof(this.Title));
        this.OnPropertyChanged(nameof(this.Message));
    }
}
