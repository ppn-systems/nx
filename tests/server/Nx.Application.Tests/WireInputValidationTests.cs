// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Storage;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Application.Omnichannel.Inbox;
using Nx.Application.Storage;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Storage;
using Nx.Domain.Chat;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Wire timestamp and undefined-enum validation at the service/domain layer (no containers).</summary>
public sealed class WireInputValidationTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat = new();
    private readonly InMemoryStorageObjectStore _storage = new();
    private readonly IRealtimePublisher _realtime = Substitute.For<IRealtimePublisher>();
    private readonly ChatRoomService _service;
    private readonly OrganizationId _org = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();

    public WireInputValidationTests()
    {
        _service = ChatRoomServiceComposer.Create(_chat, _identity, _realtime, _time, _storage);
        this.SeedMember(_org, _alice);
    }

    [Theory]
    [InlineData(0L, true, false)]
    [InlineData(1L, true, true)]
    [InlineData(WireTimestamp.MaxUnixMs, true, true)]
    [InlineData(WireTimestamp.MaxUnixMs + 1, false, false)]
    [InlineData(long.MaxValue, false, false)]
    [InlineData(-1L, false, false)]
    [InlineData(long.MinValue, false, false)]
    public void TryFromOptionalUnixMs_ReturnsExpected(long input, bool expectedOk, bool expectedValue)
    {
        bool ok = WireTimestamp.TryFromOptionalUnixMs(input, out DateTimeOffset? value);

        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedValue, value is not null);
    }

    [Fact]
    public async Task SetRoomPreferenceAsync_WithMutedUntilAboveMax_ReturnsInvalidAndWritesNothing()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        _realtime.ClearReceivedCalls();

        OpStatus status = await _service.SetRoomPreferenceAsync(Ctx(_org, _alice), room, true, long.MaxValue, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        await _realtime.DidNotReceiveWithAnyArgs().PublishRoomListChangedAsync(default, default, default, default, ct: default).ConfigureAwait(true);
    }

    [Fact]
    public async Task SetRoomPreferenceAsync_WithMutedUntilMinusOne_StoresIndefiniteMute()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        OpStatus status = await _service.SetRoomPreferenceAsync(Ctx(_org, _alice), room, false, -1, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(ChatDomainPolicy.TryFromWireMutedUntilUnixMs(-1, out DateTimeOffset? muted));
        Assert.Equal(DateTimeOffset.MaxValue, muted);
    }

    [Fact]
    public async Task SetRoomPreferenceAsync_WithMutedUntilMax_ReturnsOk()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        OpStatus status = await _service.SetRoomPreferenceAsync(Ctx(_org, _alice), room, false, WireTimestamp.MaxUnixMs, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)3)]
    [InlineData((byte)255)]
    public async Task UpsertRoomBoardItemAsync_WithKindZeroOrUndefined_ReturnsInvalid(byte kind)
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        (OpStatus status, RoomBoardItemRecord? item) = await _service
            .UpsertRoomBoardItemAsync(Ctx(_org, _alice), null, room, (RoomBoardItemKind)kind, "t", "c", null, false)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Null(item);
    }

    [Fact]
    public async Task UpsertRoomBoardItemAsync_WithReminderKind_ReturnsOk()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        (OpStatus status, _) = await _service
            .UpsertRoomBoardItemAsync(Ctx(_org, _alice), null, room, RoomBoardItemKind.Reminder, "t", "c", s_now.AddDays(1), false)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task CreateChannelAsync_WithUndefinedPostPolicy_ReturnsInvalidAndCreatesNoRoom()
    {
        OpenRoomResult result = await _service
            .CreateChannelAsync(Ctx(_org, _alice), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "bad-policy", PostPolicy = (RoomPostPolicy)byte.MaxValue })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.True(result.RoomId.IsEmpty);
    }

    [Fact]
    public async Task UpdateRoomManagementAsync_WithUnknownPermissionBits_ReturnsInvalid()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        OpStatus status = await _service
            .UpdateRoomManagementAsync(Ctx(_org, _alice), room, (RoomMemberPermissions)(1 << 8), false, true, 0)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
    }

    [Fact]
    public async Task UpdateRoomManagementAsync_WithAll_ReturnsOk()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);

        OpStatus status = await _service
            .UpdateRoomManagementAsync(Ctx(_org, _alice), room, RoomMemberPermissions.All, false, true, 0)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
    }

    [Fact]
    public async Task UpdateOwnProfileAsync_WithUndefinedGender_ReturnsInvalid_AndUnspecifiedIsNotInvalid()
    {
        MemberAccountService accounts = new(_identity, _identity, _identity, _identity, _realtime, _time, _storage);

        MemberProfileOutcome bad = await accounts
            .UpdateOwnProfileAsync(Ctx(_org, _alice), new UpdateOwnProfileCommand { DisplayName = "Alice", Gender = (MemberGender)9 })
            .ConfigureAwait(true);
        MemberProfileOutcome good = await accounts
            .UpdateOwnProfileAsync(Ctx(_org, _alice), new UpdateOwnProfileCommand { DisplayName = "Alice", Gender = MemberGender.Unspecified })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, bad.Status);
        Assert.NotEqual(OpStatus.Invalid, good.Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public async Task RequestUploadAsync_WithPurposeZeroOrUndefined_ReturnsInvalid(int purpose)
    {
        StorageService storage = new(_storage, _chat, _identity, new HmacKeccakStorageTicketSigner("unit-test-storage-secret-key-2026"), _time, "http://127.0.0.1:8080");

        RequestObjectUploadOutcome outcome = await storage
            .RequestUploadAsync(
                Ctx(_org, _alice),
                new RequestObjectUploadCommand { Purpose = (StorageObjectPurpose)purpose, OriginalFileName = "a.png", ContentType = "image/png", SizeBytes = 10 },
                CancellationToken.None)
            .ConfigureAwait(true);
        RequestObjectUploadOutcome omni = await storage
            .RequestUploadAsync(
                Ctx(_org, _alice),
                new RequestObjectUploadCommand { Purpose = StorageObjectPurpose.OmniMedia, OriginalFileName = "a.png", ContentType = "image/png", SizeBytes = 10 },
                CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
        Assert.Equal(OpStatus.Forbidden, omni.Status);
    }

    [Fact]
    public async Task InboxService_QueryAsync_WithCursorAboveMax_ReturnsInvalid_AndAtMaxIsNotInvalid()
    {
        Nx.Server.TestDoubles.InMemoryOmnichannelStore store = new();
        InMemoryRoutingStore routing = new(store, _time);
        InMemoryInboxQueryStore inbox = new(store);
        InboxService service = new(inbox, store, routing, _identity, new RecordingOmnichannelRealtimeNotifier(), _time, NullLogger<InboxService>.Instance);
        RequestContext ctx = PermCtx(_org, _alice, Permissions.OmnichannelConversationRead);

        InboxQueryResult above = await service.QueryAsync(ctx, new InboxQuery(), WireTimestamp.MaxUnixMs + 1, Guid.NewGuid(), 10).ConfigureAwait(true);
        InboxQueryResult atMax = await service.QueryAsync(ctx, new InboxQuery(), WireTimestamp.MaxUnixMs, Guid.NewGuid(), 10).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, above.Status);
        Assert.NotEqual(OpStatus.Invalid, atMax.Status);
    }

    private async Task<RoomId> CreateRoomAsync()
    {
        OpenRoomResult room = await _service
            .CreateChannelAsync(Ctx(_org, _alice), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = $"room-{Guid.NewGuid():N}"[..20] })
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, room.Status);
        return room.RoomId;
    }

    private static RequestContext Ctx(OrganizationId org, MemberId member)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(org, s_now);
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            org,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1,
            CancellationToken.None);
    }

    private static RequestContext PermCtx(OrganizationId org, MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = org,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = org,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    private void SeedMember(OrganizationId org, MemberId member)
    {
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = org,
            Slug = $"slug-{org.Value:N}",
            Name = "Test Org",
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).GetAwaiter().GetResult();
        _identity.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = s_now,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = org,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).GetAwaiter().GetResult();
    }
}
