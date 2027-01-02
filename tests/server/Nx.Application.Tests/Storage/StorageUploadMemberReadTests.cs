// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Storage;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>Pins the member read count and the status ordering of <c>StorageService.RequestUploadAsync</c>.</summary>
public sealed class StorageUploadMemberReadTests
{
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly InMemoryStorageObjectStore _storageStore = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero));
    private readonly HmacKeccakStorageTicketSigner _ticketSigner = new("unit-test-storage-secret-key-2026");
    private readonly CountingMemberDirectory _directory;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly StorageService _storage;

    public StorageUploadMemberReadTests()
    {
        _directory = new CountingMemberDirectory(_identityStore);
        _chatStore = new InMemoryChatStore(_time, _directory, _identityStore);
        _storage = new StorageService(_storageStore, _chatStore, _chatStore, _directory, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        this.SeedMember(_organization, _alice, "Alice", OrganizationRole.Owner, MemberStatus.Active);
    }

    [Fact]
    public async Task RequestUpload_RoomAvatar_ReadsTheMemberOnce()
    {
        RoomId room = this.SeedRoom(_organization, RoomKind.PrivateChannel, _alice);

        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, _alice), Command(StorageObjectPurpose.RoomAvatar, room)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(1, _directory.GetMemberCalls);
    }

    [Fact]
    public async Task RequestUpload_ChatAttachment_ReadsTheMemberOnce()
    {
        RoomId room = this.SeedRoom(_organization, RoomKind.PrivateChannel, _alice);

        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, _alice), Command(StorageObjectPurpose.ChatAttachment, room)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(1, _directory.GetMemberCalls);
    }

    [Fact]
    public async Task RequestUpload_RoomlessAvatarOrProfile_ReadsTheMemberOnce()
    {
        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, _alice), Command(StorageObjectPurpose.UserAvatar, null)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(1, _directory.GetMemberCalls);
    }

    [Theory]
    [InlineData(StorageObjectPurpose.RoomAvatar)]
    [InlineData(StorageObjectPurpose.ChatAttachment)]
    public async Task RequestUpload_InactiveCaller_RoomScoped_ReturnsForbidden(StorageObjectPurpose purpose)
    {
        MemberId bob = MemberId.NewVersion7();
        this.SeedMember(_organization, bob, "Bob", OrganizationRole.Member, MemberStatus.Disabled);
        RoomId room = this.SeedRoom(_organization, RoomKind.PrivateChannel, _alice, bob);

        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, bob), Command(purpose, room)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
    }

    [Theory]
    [InlineData(StorageObjectPurpose.RoomAvatar)]
    [InlineData(StorageObjectPurpose.ChatAttachment)]
    public async Task RequestUpload_InactiveCaller_EmptyRoomId_ReturnsForbidden(StorageObjectPurpose purpose)
    {
        MemberId bob = MemberId.NewVersion7();
        this.SeedMember(_organization, bob, "Bob", OrganizationRole.Member, MemberStatus.Disabled);

        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, bob), Command(purpose, default(RoomId))).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
    }

    [Theory]
    [InlineData(StorageObjectPurpose.RoomAvatar)]
    [InlineData(StorageObjectPurpose.ChatAttachment)]
    public async Task RequestUpload_ActiveCaller_EmptyRoomId_ReturnsInvalid(StorageObjectPurpose purpose)
    {
        // A plain member lacks the omnichannel permission, so a ChatAttachment without a room is not "roomless".
        MemberId bob = MemberId.NewVersion7();
        this.SeedMember(_organization, bob, "Bob", OrganizationRole.Member, MemberStatus.Active);

        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, bob, OrganizationRole.Member), Command(purpose, default(RoomId))).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
        Assert.Equal(1, _directory.GetMemberCalls);
    }

    [Theory]
    [InlineData(StorageObjectPurpose.RoomAvatar)]
    [InlineData(StorageObjectPurpose.ChatAttachment)]
    public async Task RequestUpload_CallerOfAnotherOrganization_ReturnsForbidden(StorageObjectPurpose purpose)
    {
        RoomId room = this.SeedRoom(_organization, RoomKind.PrivateChannel, _alice);
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId mallory = MemberId.NewVersion7();
        this.SeedMember(other, mallory, "Mallory", OrganizationRole.Owner, MemberStatus.Active);

        // Mallory is active in her own organization, but her session is bound to the other organization's id space:
        // the room belongs to _organization, so she cannot reach it through her own context.
        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, mallory), Command(purpose, room)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
    }

    [Fact]
    public async Task RequestUpload_UnknownRoom_ReturnsNotFound()
    {
        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, _alice), Command(StorageObjectPurpose.ChatAttachment, RoomId.NewVersion7())).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, outcome.Status);
    }

    [Fact]
    public async Task RequestUpload_NonMemberOfPrivateRoom_ReturnsResolvedNonMemberStatus()
    {
        MemberId bob = MemberId.NewVersion7();
        this.SeedMember(_organization, bob, "Bob", OrganizationRole.Member, MemberStatus.Active);
        RoomId room = this.SeedRoom(_organization, RoomKind.PrivateChannel, _alice);

        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, bob), Command(StorageObjectPurpose.ChatAttachment, room)).ConfigureAwait(true);

        Assert.Equal(ChatDomainPolicy.ResolveNonMemberStatus(RoomKind.PrivateChannel), outcome.Status);
        Assert.Equal(OpStatus.NotFound, outcome.Status);
    }

    [Fact]
    public async Task RequestUpload_EmptyOrganization_ReturnsUnauthorizedWithoutReads()
    {
        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(default, _alice), Command(StorageObjectPurpose.ChatAttachment, RoomId.NewVersion7())).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, outcome.Status);
        Assert.Equal(0, _directory.GetMemberCalls);
    }

    [Theory]
    [InlineData(StorageObjectPurpose.ChatAttachment, OpStatus.Conflict)]
    [InlineData(StorageObjectPurpose.UserCover, OpStatus.Conflict)]
    [InlineData(StorageObjectPurpose.UserAvatar, OpStatus.Ok)]
    [InlineData(StorageObjectPurpose.RoomAvatar, OpStatus.Ok)]
    [InlineData(StorageObjectPurpose.OrganizationLogo, OpStatus.Ok)]
    public async Task RequestUpload_PastTheLimit_RefusesAllButProfileRoomAndOrganizationPictures(StorageObjectPurpose purpose, OpStatus expected)
    {
        InMemoryStorageUsageStore usage = new();
        usage.Limits[_organization] = 100;
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _directory, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, new StorageQuota(usage, _time, null));
        RoomId? room = purpose is StorageObjectPurpose.ChatAttachment or StorageObjectPurpose.RoomAvatar ? this.SeedRoom(_organization, RoomKind.PrivateChannel, _alice) : null;

        RequestObjectUploadTicketOutcome outcome = await storage.RequestUploadAsync(Context(_organization, _alice), Command(purpose, room)).ConfigureAwait(true);

        Assert.Equal(expected, outcome.Status);
        Assert.Equal(expected == OpStatus.Ok, outcome.PresignTicket.Length > 0);
    }

    [Theory]
    [InlineData("image/png", 1024L, OpStatus.Ok)]
    [InlineData("image/webp", 10L * 1024 * 1024, OpStatus.Ok)]
    [InlineData("image/png", (10L * 1024 * 1024) + 1, OpStatus.Invalid)]
    [InlineData("image/svg+xml", 1024L, OpStatus.Invalid)]
    [InlineData("text/plain", 1024L, OpStatus.Invalid)]
    public async Task RequestUpload_OrganizationLogo_TakesOnlyAShownImageWithinTheLimit(string contentType, long size, OpStatus expected)
    {
        RequestObjectUploadTicketCommand command = Command(StorageObjectPurpose.OrganizationLogo, null) with { ContentType = contentType, SizeBytes = size };

        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(Context(_organization, _alice), command).ConfigureAwait(true);

        Assert.Equal(expected, outcome.Status);
    }

    [Fact]
    public async Task RequestUpload_OrganizationLogo_ByAMemberWithoutSettingsManage_ReturnsForbidden()
    {
        MemberId bob = MemberId.NewVersion7();
        this.SeedMember(_organization, bob, "Bob", OrganizationRole.Member, MemberStatus.Active);

        RequestObjectUploadTicketOutcome outcome = await _storage.RequestUploadAsync(
            Context(_organization, bob, OrganizationRole.Member), Command(StorageObjectPurpose.OrganizationLogo, null)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
    }

    [Fact]
    public async Task Download_OrganizationLogo_IsForMembersOfThatOrganizationOnly()
    {
        MemberId bob = MemberId.NewVersion7();
        this.SeedMember(_organization, bob, "Bob", OrganizationRole.Member, MemberStatus.Active);
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId mallory = MemberId.NewVersion7();
        this.SeedMember(other, mallory, "Mallory", OrganizationRole.Owner, MemberStatus.Active);
        RequestObjectUploadTicketOutcome upload = await _storage.RequestUploadAsync(
            Context(_organization, _alice), Command(StorageObjectPurpose.OrganizationLogo, null)).ConfigureAwait(true);
        Assert.True(await _storageStore.CommitObjectAsync(_organization, upload.ObjectId, _alice, _time.GetUtcNow()).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, (await _storage.RequestDownloadAsync(Context(_organization, bob, OrganizationRole.Member), upload.ObjectId).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _storage.RequestDownloadAsync(Context(other, mallory), upload.ObjectId).ConfigureAwait(true)).Status);
    }

    private static RequestObjectUploadTicketCommand Command(StorageObjectPurpose purpose, RoomId? room) => new()
    {
        Purpose = purpose,
        OriginalFileName = purpose == StorageObjectPurpose.ChatAttachment ? "note.txt" : "pic.png",
        ContentType = purpose == StorageObjectPurpose.ChatAttachment ? "text/plain" : "image/png",
        SizeBytes = 1024,
        RoomId = room,
    };

    private RoomId SeedRoom(OrganizationId organization, RoomKind kind, params MemberId[] members)
    {
        RoomId room = RoomId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        _chatStore.SeedRoom(
            new RoomRecord
            {
                OrganizationId = organization,
                Id = room,
                Kind = kind,
                Name = "room",
                CreatedBy = members[0],
                CreatedAt = now,
                MemberCount = members.Length,
            },
            [.. members.Select((m, i) => new RoomMemberRecord
            {
                OrganizationId = organization,
                RoomId = room,
                MemberId = m,
                Role = i == 0 ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = now,
            })]);
        return room;
    }

    private void SeedMember(OrganizationId organizationId, MemberId memberId, string displayName, OrganizationRole role, MemberStatus status)
    {
        DateTimeOffset now = _time.GetUtcNow();
        _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationId,
            Slug = organizationId.Value.ToString("N")[..8],
            Name = "Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();

        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, now);
        _identityStore.EnsureSystemRolesSeededAsync(organizationId, systemRoles).GetAwaiter().GetResult();

        string slug = role == OrganizationRole.Owner ? SystemRoleCatalog.OwnerSlug : SystemRoleCatalog.MemberSlug;
        RoleId roleId = systemRoles.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)).Id;
        _identityStore.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = $"{displayName.ToLowerInvariant()}@example.com",
                Role = role,
                Status = status,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organizationId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
    }

    private static RequestContext Context(OrganizationId organizationId, MemberId memberId, OrganizationRole role = OrganizationRole.Owner)
    {
        string targetSlug = role == OrganizationRole.Owner ? SystemRoleCatalog.OwnerSlug : SystemRoleCatalog.MemberSlug;
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, DateTimeOffset.UtcNow);
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, targetSlug, StringComparison.Ordinal))];
        EffectivePermissionSet permissions = EffectivePermissionSet.FromDefinitions(assigned);

        return new RequestContext(
            organizationId,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            permissions,
            1,
            101,
            CancellationToken.None);
    }

    private sealed class CountingMemberDirectory : IMemberDirectoryReader
    {
        private readonly IMemberDirectoryReader _inner;
        private int _getMemberCalls;

        public CountingMemberDirectory(IMemberDirectoryReader inner) => _inner = inner;

        public int GetMemberCalls => Volatile.Read(ref _getMemberCalls);

        public Task<MemberRecord?> FindMemberByEmailAsync(OrganizationId organizationId, string normalizedEmail, CancellationToken ct = default)
            => _inner.FindMemberByEmailAsync(organizationId, normalizedEmail, ct);

        public Task<MemberRecord?> GetMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _getMemberCalls);
            return _inner.GetMemberAsync(organizationId, memberId, ct);
        }

        public Task<IReadOnlyDictionary<MemberId, StorageObjectId>> GetMemberPicturesAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
            => _inner.GetMemberPicturesAsync(organizationId, memberIds, ct);

        public Task<IReadOnlyDictionary<MemberId, MemberStatus>> GetMemberStatusesAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
            => _inner.GetMemberStatusesAsync(organizationId, memberIds, ct);

        public Task<IReadOnlyList<AdminMemberRow>> ListMembersForAdminAsync(OrganizationId organizationId, DateTimeOffset nowUtc, CancellationToken ct = default)
            => _inner.ListMembersForAdminAsync(organizationId, nowUtc, ct);

        public Task<IReadOnlyList<MemberSearchRow>> SearchActiveMembersAsync(OrganizationId organizationId, string text, MemberSearchCursor? after, int limit, CancellationToken ct = default)
            => _inner.SearchActiveMembersAsync(organizationId, text, after, limit, ct);

    }
}
