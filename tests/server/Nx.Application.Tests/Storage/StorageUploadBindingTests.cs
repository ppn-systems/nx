// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

public sealed class StorageUploadBindingTests
{
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly InMemoryStorageObjectStore _storageStore = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero));
    private readonly HmacKeccakStorageTicketSigner _ticketSigner = new("unit-test-storage-secret-key-2026");
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();

    public StorageUploadBindingTests()
    {
        _chatStore = new InMemoryChatStore(_time, _identityStore);
        this.SeedMember(_organization, _alice, "Alice", OrganizationRole.Owner);
    }

    [Fact]
    public async Task CompleteUpload_WithoutInspector_CommitsWithoutAnyObjectCheck()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext ctx = CreateContext(_organization, _alice, OrganizationRole.Owner, 101);

        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(ctx, AvatarCommand("image/png"), CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, upload.Status);

        // No bytes are ever stored anywhere; a null inspector means "no verification".
        OpStatus complete = await storage.CompleteUploadAsync(ctx, upload.ObjectId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, complete);
    }

    [Fact]
    public async Task RequestUpload_AcceptsSvgAvatarAndRawContentType_Today()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext ctx = CreateContext(_organization, _alice, OrganizationRole.Owner, 101);

        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(ctx, AvatarCommand("image/svg+xml"), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, upload.Status);
        StorageObjectRecord? record = await _storageStore.GetObjectAsync(_organization, upload.ObjectId).ConfigureAwait(true);
        Assert.NotNull(record);
        Assert.Equal("image/svg+xml", record.ContentType);
    }

    private StorageService CreateWithInspector(FakeStoredObjectClient inspector)
        => new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), inspector, TestDependencies.Quota());

    private static RequestObjectUploadTicketCommand AttachmentCommand(string contentType, long size = 5) => new()
    {
        Purpose = StorageObjectPurpose.ChatAttachment,
        OriginalFileName = "note.txt",
        ContentType = contentType,
        SizeBytes = size,
    };

    private async Task<(StorageService Service, RequestContext Ctx, FakeStoredObjectClient Inspector, StorageObjectId Id)> PendingAsync(
        string contentType = "text/plain", long size = 5)
    {
        FakeStoredObjectClient inspector = new();
        StorageService storage = this.CreateWithInspector(inspector);
        RequestContext ctx = CreateContext(_organization, _alice, OrganizationRole.Owner, 101);
        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(
            ctx,
            new RequestObjectUploadTicketCommand
            {
                Purpose = StorageObjectPurpose.UserAvatar,
                OriginalFileName = "a.png",
                ContentType = contentType.StartsWith("image/", StringComparison.Ordinal) ? contentType : "image/png",
                SizeBytes = size,
            },
            CancellationToken.None).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, upload.Status);
        StorageObjectRecord record = (await _storageStore.GetObjectAsync(_organization, upload.ObjectId).ConfigureAwait(false))!;
        return (storage, ctx, inspector, record.Id);
    }

    private async Task AssertPendingAsync(StorageObjectId id)
    {
        StorageObjectRecord? record = await _storageStore.GetObjectAsync(_organization, id).ConfigureAwait(false);
        Assert.NotNull(record);
        Assert.Equal(StorageObjectStatus.Pending, record.Status);
    }

    [Theory]
    [InlineData("Text/Plain; charset=utf-8", "text/plain")]
    [InlineData("  IMAGE/PNG  ", "image/png")]
    [InlineData("application/vnd.ms-excel;x=y", "application/vnd.ms-excel")]
    public void Normalize_StripsParametersAndCase(string raw, string expected)
    {
        Assert.True(StorageDomainPolicy.TryNormalizeContentType(raw, out string normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("text/pl|ain")]
    [InlineData("text/plain\r\nX-Evil: 1")]
    [InlineData("text/")]
    [InlineData("/plain")]
    [InlineData("textplain")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Normalize_RejectsPipeCrLfAndEmptySubtype_FallsBack(string? raw)
    {
        Assert.False(StorageDomainPolicy.TryNormalizeContentType(raw, out _));

        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext ctx = CreateContext(_organization, _alice, OrganizationRole.Owner, 101);
        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(ctx, AttachmentCommand(raw!), CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, upload.Status);
        StorageObjectRecord? record = await _storageStore.GetObjectAsync(_organization, upload.ObjectId).ConfigureAwait(true);
        Assert.Equal("application/octet-stream", record!.ContentType);
    }

    [Theory]
    [InlineData("image/png", true)]
    [InlineData("image/jpeg", true)]
    [InlineData("image/gif", true)]
    [InlineData("image/webp", true)]
    [InlineData("video/mp4", true)]
    [InlineData("video/webm", true)]
    [InlineData("video/quicktime", true)]
    [InlineData("image/svg+xml", false)]
    [InlineData("text/html", false)]
    [InlineData("application/pdf", false)]
    [InlineData("IMAGE/PNG", false)]
    public void InlineSafe_AllowsOnlyRasterAndVideoAllowlist(string type, bool expected)
        => Assert.Equal(expected, StorageDomainPolicy.IsInlineSafeContentType(type));

    [Fact]
    public async Task RequestUpload_StoresNormalizedContentType_AndSignsIt()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext ctx = CreateContext(_organization, _alice, OrganizationRole.Owner, 101);

        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(ctx, AttachmentCommand("Text/Plain; charset=utf-8"), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, upload.Status);
        Assert.True(_ticketSigner.TryVerify(upload.PresignTicket, _time.GetUtcNow(), out StoragePresignTicket? ticket));
        Assert.Equal("text/plain", ticket!.ContentType);
        StorageObjectRecord? record = await _storageStore.GetObjectAsync(_organization, upload.ObjectId).ConfigureAwait(true);
        Assert.Equal("text/plain", record!.ContentType);
    }

    [Fact]
    public async Task ClientReplies_NeverCarryHeadOrDeleteTickets()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext ctx = CreateContext(_organization, _alice, OrganizationRole.Owner, 101);

        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(ctx, AvatarCommand("image/png"), CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await storage.CompleteUploadAsync(ctx, upload.ObjectId).ConfigureAwait(true));
        RequestObjectDownloadTicketOutcome download = await storage.RequestDownloadAsync(ctx, upload.ObjectId).ConfigureAwait(true);

        Assert.True(_ticketSigner.TryVerify(upload.PresignTicket, _time.GetUtcNow(), out StoragePresignTicket? up));
        Assert.True(_ticketSigner.TryVerify(download.PresignTicket, _time.GetUtcNow(), out StoragePresignTicket? down));
        Assert.Equal("PUT", up!.Method);
        Assert.Equal("GET", down!.Method);
    }

    [Fact]
    public async Task Complete_ObjectMissing_ReturnsNotFound_RowStaysPending()
    {
        (StorageService storage, RequestContext ctx, FakeStoredObjectClient inspector, StorageObjectId id) = await this.PendingAsync().ConfigureAwait(true);
        inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Missing, 0, string.Empty);

        Assert.Equal(OpStatus.NotFound, await storage.CompleteUploadAsync(ctx, id).ConfigureAwait(true));
        await this.AssertPendingAsync(id).ConfigureAwait(true);
    }

    [Fact]
    public async Task Complete_SizeMismatch_DeletesObject_ReturnsInvalid_RowStaysPending()
    {
        (StorageService storage, RequestContext ctx, FakeStoredObjectClient inspector, StorageObjectId id) = await this.PendingAsync("image/png", 5).ConfigureAwait(true);
        inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Found, 4096, "image/png");

        Assert.Equal(OpStatus.Invalid, await storage.CompleteUploadAsync(ctx, id).ConfigureAwait(true));
        _ = Assert.Single(inspector.DeletedKeys);
        await this.AssertPendingAsync(id).ConfigureAwait(true);
    }

    [Fact]
    public async Task Complete_ContentTypeMismatch_DeletesObject_ReturnsInvalid()
    {
        (StorageService storage, RequestContext ctx, FakeStoredObjectClient inspector, StorageObjectId id) = await this.PendingAsync("image/png", 5).ConfigureAwait(true);
        inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Found, 5, "text/html");

        Assert.Equal(OpStatus.Invalid, await storage.CompleteUploadAsync(ctx, id).ConfigureAwait(true));
        _ = Assert.Single(inspector.DeletedKeys);
        await this.AssertPendingAsync(id).ConfigureAwait(true);
    }

    [Fact]
    public async Task Complete_ProbeUnavailable_ReturnsUnavailable_NoDelete()
    {
        (StorageService storage, RequestContext ctx, FakeStoredObjectClient inspector, StorageObjectId id) = await this.PendingAsync().ConfigureAwait(true);
        inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Unavailable, 0, string.Empty);

        Assert.Equal(OpStatus.Unavailable, await storage.CompleteUploadAsync(ctx, id).ConfigureAwait(true));
        Assert.Empty(inspector.DeletedKeys);
        await this.AssertPendingAsync(id).ConfigureAwait(true);
    }

    [Fact]
    public async Task Complete_AfterRetention_IsRejected_EvenWhenObjectMatches()
    {
        (StorageService storage, RequestContext ctx, FakeStoredObjectClient inspector, StorageObjectId id) = await this.PendingAsync("image/png", 5).ConfigureAwait(true);
        inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Found, 5, "image/png");
        _time.Advance(StorageDomainPolicy.PendingUploadRetention);

        Assert.Equal(OpStatus.NotFound, await storage.CompleteUploadAsync(ctx, id).ConfigureAwait(true));
        Assert.Empty(inspector.HeadKeys);
        await this.AssertPendingAsync(id).ConfigureAwait(true);
    }

    [Fact]
    public async Task Complete_WithoutInspector_AfterRetention_IsRejected()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota());
        RequestContext ctx = CreateContext(_organization, _alice, OrganizationRole.Owner, 101);
        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(ctx, AvatarCommand("image/png"), CancellationToken.None).ConfigureAwait(true);
        _time.Advance(StorageDomainPolicy.PendingUploadRetention + TimeSpan.FromSeconds(1));

        Assert.Equal(OpStatus.NotFound, await storage.CompleteUploadAsync(ctx, upload.ObjectId).ConfigureAwait(true));
    }

    [Fact]
    public async Task Complete_Match_CommitsAndReturnsOk()
    {
        (StorageService storage, RequestContext ctx, FakeStoredObjectClient inspector, StorageObjectId id) = await this.PendingAsync("image/png", 5).ConfigureAwait(true);
        inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Found, 5, "image/png");

        Assert.Equal(OpStatus.Ok, await storage.CompleteUploadAsync(ctx, id).ConfigureAwait(true));
        Assert.Empty(inspector.DeletedKeys);
        StorageObjectRecord? record = await _storageStore.GetObjectAsync(_organization, id).ConfigureAwait(true);
        Assert.Equal(StorageObjectStatus.Committed, record!.Status);
    }

    [Fact]
    public async Task Complete_ByOtherMember_ReturnsNotFound_NoProbe()
    {
        (StorageService storage, _, FakeStoredObjectClient inspector, StorageObjectId id) = await this.PendingAsync().ConfigureAwait(true);
        MemberId bob = MemberId.NewVersion7();
        this.SeedMember(_organization, bob, "Bob", OrganizationRole.Member);
        RequestContext bobCtx = CreateContext(_organization, bob, OrganizationRole.Member, 102);
        inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Found, 5, "image/png");

        Assert.Equal(OpStatus.NotFound, await storage.CompleteUploadAsync(bobCtx, id).ConfigureAwait(true));
        Assert.Empty(inspector.HeadKeys);
        await this.AssertPendingAsync(id).ConfigureAwait(true);
    }

    [Fact]
    public async Task Complete_UnavailableInspector_ReturnsUnavailable()
    {
        StorageService storage = new(_storageStore, _chatStore, _chatStore, _identityStore, _ticketSigner, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), new UnavailableStoredObjectClient(), TestDependencies.Quota());
        RequestContext ctx = CreateContext(_organization, _alice, OrganizationRole.Owner, 101);
        RequestObjectUploadTicketOutcome upload = await storage.RequestUploadAsync(ctx, AvatarCommand("image/png"), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, await storage.CompleteUploadAsync(ctx, upload.ObjectId).ConfigureAwait(true));
        await this.AssertPendingAsync(upload.ObjectId).ConfigureAwait(true);
    }

    private static RequestObjectUploadTicketCommand AvatarCommand(string contentType) => new()
    {
        Purpose = StorageObjectPurpose.UserAvatar,
        OriginalFileName = "avatar.png",
        ContentType = contentType,
        SizeBytes = 1024,
    };

    private void SeedMember(OrganizationId organizationId, MemberId memberId, string displayName, OrganizationRole role)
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
        string email = $"{displayName.ToLowerInvariant().Replace(' ', '.')}@example.com";

        _identityStore.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Active,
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

    private static RequestContext CreateContext(OrganizationId organizationId, MemberId memberId, OrganizationRole role, ulong connectionKey)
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
            connectionKey,
            CancellationToken.None);
    }
}
