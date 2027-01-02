// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Text.Search;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private Guid _organizationLogoId;

    /// <summary>Raised on the UI thread after the name, the logo or the right to change them was read again.</summary>
    internal event Action<WorkspaceViewModel>? OrganizationProfileApplied;

    /// <summary>The organization's name.</summary>
    public string OrganizationName => this.Account.OrganizationName;

    /// <summary>The initials shown while the organization has no logo, or before it was loaded.</summary>
    public string OrganizationInitials => VietnameseTextFolder.ExtractInitials(this.OrganizationName);

    /// <summary>The organization's logo, or <see langword="null"/> to fall back to the initials.</summary>
    [ObservableProperty]
    public partial byte[]? OrganizationLogoBytes { get; set; }

    /// <summary>Whether the organization has a logo, loaded or not.</summary>
    [ObservableProperty]
    public partial bool HasOrganizationLogo { get; set; }

    /// <summary>Whether the member may change the logo.</summary>
    [ObservableProperty]
    public partial bool CanManageOrganizationProfile { get; set; }

    /// <summary>Whether the member may find and join public groups.</summary>
    [ObservableProperty]
    public partial bool CanBrowseGroups { get; set; }

    private void OnOrganizationProfileChanged() => _dispatcher.Post(this.ApplyOrganizationProfile);

    private void ApplyOrganizationProfile()
    {
        if (_disposed)
        {
            return;
        }

        this.CanManageOrganizationProfile = _session.OrganizationProfile.CanManageOrganizationProfile;

        // The permissions arrive with the sign-in, which raises the same event.
        this.CanBrowseGroups = this.Account.EffectivePermissions.Contains(BrowseGroupsDialogViewModel.Permission);
        this.Oversee.RightsChanged();
        Guid logo = this.Account.OrganizationLogoObjectId;
        this.HasOrganizationLogo = logo != Guid.Empty;
        if (logo != _organizationLogoId)
        {
            _organizationLogoId = logo;
            this.OrganizationLogoBytes = null;
        }

        // Asked again each time until it arrived: a load that failed offline is not remembered.
        if (logo != Guid.Empty && this.OrganizationLogoBytes is null)
        {
            this.RequestAvatar(logo, bytes =>
            {
                if (!_disposed && _organizationLogoId == logo)
                {
                    this.OrganizationLogoBytes = bytes;
                }
            });
        }

        this.OnPropertyChanged(nameof(this.OrganizationName));
        this.OnPropertyChanged(nameof(this.OrganizationInitials));
        this.OrganizationProfileApplied?.Invoke(this);
    }
}
