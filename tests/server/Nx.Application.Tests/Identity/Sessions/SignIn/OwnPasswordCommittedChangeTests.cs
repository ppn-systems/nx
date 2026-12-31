// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Security.Hashing;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions.SignIn;

/// <summary>Once the new password is written, nothing after it can turn the change into a failure.</summary>
public sealed class OwnPasswordCommittedChangeTests
{
    private const string Current = "Temp-Password-123!";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailingCleanUp_LeavesTheChangeOk_AndTheOtherStepStillRuns(bool disconnectFails)
    {
        TestPbkdf2Config.EnsureFastIterations();
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId memberId = MemberId.NewVersion7();
        DeviceSessionId revoked = DeviceSessionId.NewVersion7();
        using CancellationTokenSource request = new();

        IMemberDirectoryReader directory = Substitute.For<IMemberDirectoryReader>();
        _ = directory.GetMemberAsync(organization, memberId, Arg.Any<CancellationToken>()).Returns(new MemberRecord
        {
            OrganizationId = organization,
            Id = memberId,
            DisplayName = "Member",
            Role = OrganizationRole.Member,
            PasswordHash = Pbkdf2.Encoded.Hash(Current),
            MustChangePassword = true,
            Status = MemberStatus.Active,
            CreatedAt = DateTimeOffset.UnixEpoch,
        });

        // The request is cancelled the moment the write commits.
        IDeviceSessionStore sessions = Substitute.For<IDeviceSessionStore>();
        _ = sessions.ChangeOwnPasswordAsync(default, default!, default!, default, default, default, default!, default)
            .ReturnsForAnyArgs(async _ =>
            {
                await request.CancelAsync().ConfigureAwait(true);
                return (IReadOnlyList<DeviceSessionId>?)[revoked];
            });

        ISessionRealtimeControl realtime = Substitute.For<ISessionRealtimeControl>();
        IPushDeviceRegistry push = Substitute.For<IPushDeviceRegistry>();
        if (disconnectFails)
        {
            _ = realtime.DisconnectDeviceSessionAsync(default, default, default, default, default)
                .ReturnsForAnyArgs(Task.FromException(new IOException("disconnect")));
        }
        else
        {
            _ = push.InvalidateDevicesForSessionsAsync(default, default!, default)
                .ReturnsForAnyArgs(Task.FromException<int>(new IOException("push registry")));
        }

        MemberAccountService accounts = new(
            directory,
            Substitute.For<IMemberCredentialStore>(),
            Substitute.For<IOrganizationRoleStore>(),
            sessions,
            realtime,
            TimeProvider.System,
            new InMemoryStorageObjectStore(),
            push,
            Substitute.For<IOrganizationStore>());
        RequestContext context = new(
            organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.Empty,
            1,
            1UL,
            CancellationToken.None);

        (OpStatus status, _) = await accounts.ChangeOwnPasswordAsync(
            context,
            new ChangeOwnPasswordCommand { CurrentPassword = Current, NewPassword = "Chosen-Password-456!", RevokeOtherSessions = true },
            request.Token).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        await realtime.Received(1)
            .DisconnectDeviceSessionAsync(organization, memberId, revoked, SessionRevokeReason.AdminRevoked, CancellationToken.None)
            .ConfigureAwait(true);
        _ = await push.Received(1)
            .InvalidateDevicesForSessionsAsync(organization, Arg.Any<IReadOnlyList<DeviceSessionId>>(), CancellationToken.None)
            .ConfigureAwait(true);
    }
}
