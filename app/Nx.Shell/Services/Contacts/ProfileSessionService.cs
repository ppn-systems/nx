// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Storage;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages;

namespace Nx.Shell.Services.Contacts;

/// <summary>Own and peer member profiles, including the profile-image upload.</summary>
internal sealed class ProfileSessionService : IProfileWorkspaceSession
{
    private readonly IMemberSocketClient _socket;
    private readonly WorkspaceObjectTransferService _objectTransfer;
    private readonly IWorkspaceSessionState _state;
    private readonly Func<(OpStatus Status, MemberProfileModel? Profile), (OpStatus Status, MemberProfileModel? Profile)> _learnName;

    public ProfileSessionService(
        IMemberSocketClient socket,
        WorkspaceObjectTransferService objectTransfer,
        IWorkspaceSessionState state,
        Func<(OpStatus Status, MemberProfileModel? Profile), (OpStatus Status, MemberProfileModel? Profile)> learnName)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(objectTransfer);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(learnName);
        _socket = socket;
        _objectTransfer = objectTransfer;
        _state = state;
        _learnName = learnName;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, MemberProfileModel? Profile)> GetMemberProfileAsync(
        Guid? targetMemberId = null,
        CancellationToken ct = default)
    {
        (OpStatus status, MemberProfileSnapshot? snapshot) = await _socket
            .GetMemberProfileAsync(targetMemberId ?? Guid.Empty, ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || snapshot is null)
        {
            return (status, null);
        }

        (byte[]? avatarBytes, byte[]? coverBytes) = await _objectTransfer
            .DownloadProfileMediaAsync(snapshot.AvatarObjectId, snapshot.CoverObjectId, ct)
            .ConfigureAwait(false);

        // A profile names its member: the session learns the name from it.
        return _learnName((OpStatus.Ok, WorkspaceModelMapper.MapProfile(snapshot, avatarBytes, coverBytes)));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, MemberProfileModel? Profile)> ReadOwnProfileAsync(CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => this.ReadSnapshotAsync(ct),
            static status => (status, (MemberProfileModel?)null));

    private async Task<(OpStatus Status, MemberProfileModel? Profile)> ReadSnapshotAsync(CancellationToken ct)
    {
        (OpStatus status, MemberProfileSnapshot? snapshot) = await _socket
            .GetMemberProfileAsync(Guid.Empty, ct)
            .ConfigureAwait(false);

        return status != OpStatus.Ok || snapshot is null
            ? (status, null)
            : (OpStatus.Ok, WorkspaceModelMapper.MapProfile(snapshot, null, null));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, MemberProfileModel? Profile)> UpdateOwnProfileAsync(
        string displayName,
        string bioDescription,
        MemberGender gender,
        byte birthDay,
        byte birthMonth,
        short birthYear,
        string phoneNumber,
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => this.SendProfileAsync(displayName, bioDescription, gender, birthDay, birthMonth, birthYear, phoneNumber, avatarObjectId, coverObjectId, ct),
            static status => (status, (MemberProfileModel?)null));

    private async Task<(OpStatus Status, MemberProfileModel? Profile)> SendProfileAsync(
        string displayName,
        string bioDescription,
        MemberGender gender,
        byte birthDay,
        byte birthMonth,
        short birthYear,
        string phoneNumber,
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct)
    {
        (OpStatus status, MemberProfileSnapshot? snapshot) = await _socket
            .UpdateOwnProfileAsync(
                displayName,
                bioDescription,
                gender,
                birthDay,
                birthMonth,
                birthYear,
                phoneNumber,
                avatarObjectId,
                coverObjectId,
                ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || snapshot is null)
        {
            return (status, null);
        }

        _state.Account = _state.Account with { DisplayName = snapshot.DisplayName };
        (byte[]? avatarBytes, byte[]? coverBytes) = await _objectTransfer
            .DownloadProfileMediaAsync(snapshot.AvatarObjectId, snapshot.CoverObjectId, ct)
            .ConfigureAwait(false);

        return (OpStatus.Ok, WorkspaceModelMapper.MapProfile(snapshot, avatarBytes, coverBytes));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadProfileImageAsync(
        StorageObjectPurpose purpose,
        PickedMediaFile file,
        CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => _objectTransfer.UploadAndCommitAsync(purpose, Guid.Empty, file, ct),
            static status => (status, Guid.Empty));
}
