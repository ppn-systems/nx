// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Where the user is: section, compact layout, open mobile screens, details pane and bottom bar.</summary>
public sealed partial class WorkspaceNavigationViewModel : ObservableObject
{
    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.Contacts"/>.</summary>
    public bool IsContactsSection => this.ActiveSection == WorkspaceSection.Contacts;

    /// <summary>Current workspace section (<see cref="WorkspaceSection.InternalChat"/>, <see cref="WorkspaceSection.Omnichannel"/>, <see cref="WorkspaceSection.Contacts"/>, or <see cref="WorkspaceSection.PersonalMe"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInternalChatSection))]
    [NotifyPropertyChangedFor(nameof(IsOmnichannelSection))]
    [NotifyPropertyChangedFor(nameof(IsContactsSection))]
    [NotifyPropertyChangedFor(nameof(IsPersonalMeSection))]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial WorkspaceSection ActiveSection { get; set; } = WorkspaceSection.InternalChat;

    /// <summary>True when the right contextual details drawer is open.</summary>
    [ObservableProperty]
    public partial bool IsDetailsPaneOpen { get; set; } = true;

    /// <summary>True when running on a narrow mobile or compact viewport.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial bool IsCompactLayout { get; set; }

    /// <summary>True on narrow/mobile viewports when the timeline screen is pushed onto the stack.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial bool IsMobileConversationOpen { get; set; }

    /// <summary>True on narrow/mobile viewports when the full-screen room info screen is pushed over the timeline.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileBottomBarVisible))]
    public partial bool IsMobileDetailsOpen { get; set; }

    /// <summary>
    /// False while nobody can see this workspace: the app is not in front, another account is shown, or the lock,
    /// Settings, the choose-server screen or the privacy gate covers it. The shell says which.
    /// </summary>
    [ObservableProperty]
    public partial bool IsInView { get; set; } = true;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.InternalChat"/>.</summary>
    public bool IsInternalChatSection => this.ActiveSection == WorkspaceSection.InternalChat;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.Omnichannel"/>.</summary>
    public bool IsOmnichannelSection => this.ActiveSection == WorkspaceSection.Omnichannel;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.PersonalMe"/>.</summary>
    public bool IsPersonalMeSection => this.ActiveSection == WorkspaceSection.PersonalMe;

    /// <summary>True when the mobile bottom tab bar should be visible.</summary>
    public bool IsMobileBottomBarVisible
        => this.IsCompactLayout
           && (!this.IsMobileConversationOpen || this.IsContactsSection || this.IsPersonalMeSection)
           && !this.IsMobileDetailsOpen;
}
