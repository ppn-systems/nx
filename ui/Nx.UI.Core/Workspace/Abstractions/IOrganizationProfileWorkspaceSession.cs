// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Workspace.Abstractions;

/// <summary>The organization's own name and logo; both are read from the session's account.</summary>
public interface IOrganizationProfileWorkspaceSession
{
    /// <summary>
    /// Raised when the name or the logo changed, when the connection was authenticated again, and when the right to
    /// change them changed. Not necessarily on the UI thread.
    /// </summary>
    event Action? OrganizationProfileChanged;

    /// <summary>Gets a value indicating whether the member may change the logo; false until the server has said so.</summary>
    bool CanManageOrganizationProfile { get; }

    /// <summary>Uploads an image to be used as the organization's logo.</summary>
    Task<(OpStatus Status, Guid ObjectId)> UploadOrganizationLogoAsync(PickedMediaFile file, CancellationToken ct = default);

    /// <summary>Makes an uploaded image the logo, or removes the logo with <see cref="Guid.Empty"/>.</summary>
    Task<OpStatus> SetOrganizationLogoAsync(Guid objectId, CancellationToken ct = default);
}
