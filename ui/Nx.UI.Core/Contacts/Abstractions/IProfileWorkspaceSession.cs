// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Storage;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Contacts.Abstractions;

/// <summary>
/// Segregated workspace session port for viewing and updating member profiles and uploading S3 profile images.
/// </summary>
public interface IProfileWorkspaceSession
{
    /// <summary>Loads the profile of <paramref name="targetMemberId"/> (or the signed-in member when <see langword="null"/>).</summary>
    Task<(OpStatus Status, MemberProfileModel? Profile)> GetMemberProfileAsync(
        Guid? targetMemberId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Reads what the server holds of the signed-in member now, without the picture bytes: a change is built on it, so
    /// that it sends back nothing another device has replaced.
    /// </summary>
    Task<(OpStatus Status, MemberProfileModel? Profile)> ReadOwnProfileAsync(CancellationToken ct = default);

    /// <summary>Updates the signed-in member's own profile information.</summary>
    Task<(OpStatus Status, MemberProfileModel? Profile)> UpdateOwnProfileAsync(
        string displayName,
        string bioDescription,
        MemberGender gender,
        byte birthDay,
        byte birthMonth,
        short birthYear,
        string phoneNumber,
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default);

    /// <summary>Uploads a profile avatar or cover image to S3-compatible storage and returns its committed object ID.</summary>
    Task<(OpStatus Status, Guid ObjectId)> UploadProfileImageAsync(
        StorageObjectPurpose purpose,
        PickedMediaFile file,
        CancellationToken ct = default);
}
