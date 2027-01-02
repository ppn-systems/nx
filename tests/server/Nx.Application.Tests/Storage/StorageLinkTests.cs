// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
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

/// <summary>Finished links: the closed list of purposes, their checks, and what a silent sidecar leaves behind.</summary>
public sealed class StorageLinkTests
{
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryStorageObjectStore _objects = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero));
    private readonly HmacKeccakStorageTicketSigner _signer = new("unit-test-storage-secret-key-2026");
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _owner = MemberId.NewVersion7();
    private readonly MemberId _member = MemberId.NewVersion7();
    private readonly Links _links = new();
    private readonly InMemoryChatStore _chat;

    public StorageLinkTests()
    {
        _chat = new InMemoryChatStore(_time, _identity, _identity);
        this.SeedMember(_organization, _owner, "Owner", OrganizationRole.Owner);
        this.SeedMember(_organization, _member, "Member", OrganizationRole.Member);
    }

    private StorageService Service(IStorageLinkIssuer? links)
        => new(_objects, _chat, _chat, _identity, _signer, _time, "http://127.0.0.1:8080", TestDependencies.MediaAccess(), null, TestDependencies.Quota(), links);

    [Fact]
    public async Task UploadLink_Logo_CarriesTheNormalizedTypeAndTheSignedHeaders()
    {
        RequestObjectUploadLinkOutcome outcome = await this.Service(_links)
            .RequestUploadLinkAsync(this.Owner(), Logo(" IMAGE/PNG; charset=binary ")).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal("image/png", outcome.ContentType);
        Assert.Equal(Links.Url, outcome.Link!.Url);
        Assert.Equal("*", outcome.Link.Headers["If-None-Match"]);
        StoragePresignTicket ticket = Assert.Single(_links.Asked);
        Assert.Equal(StoragePresignMethod.Put, ticket.Method);
        Assert.Equal("image/png", ticket.ContentType);
        Assert.Equal(1024, ticket.SizeBytes);
        Assert.NotNull(await _objects.GetObjectAsync(_organization, outcome.ObjectId).ConfigureAwait(true));
    }

    public static TheoryData<StorageObjectPurpose> EveryPurposeButTheLogo()
    {
        TheoryData<StorageObjectPurpose> purposes = [];
        foreach (StorageObjectPurpose purpose in Enum.GetValues<StorageObjectPurpose>())
        {
            if (purpose != StorageObjectPurpose.OrganizationLogo)
            {
                purposes.Add(purpose);
            }
        }

        purposes.Add((StorageObjectPurpose)250);
        return purposes;
    }

    public static TheoryData<StorageObjectPurpose> EveryPurpose()
    {
        TheoryData<StorageObjectPurpose> purposes = [];
        foreach (StorageObjectPurpose purpose in Enum.GetValues<StorageObjectPurpose>())
        {
            purposes.Add(purpose);
        }

        return purposes;
    }

    // What the generic requests answer the owner for their own file of each purpose. A purpose added to the enum has no row
    // here and fails: somebody has to decide.
    [Theory]
    [MemberData(nameof(EveryPurpose))]
    public async Task GenericRequests_AnswerEveryPurposeAsDecided(StorageObjectPurpose purpose)
    {
        (OpStatus upload, OpStatus uploadLink, OpStatus complete, OpStatus download, OpStatus link) = purpose switch
        {
            StorageObjectPurpose.UserAvatar => (OpStatus.Ok, OpStatus.Invalid, OpStatus.Ok, OpStatus.Ok, OpStatus.Ok),
            StorageObjectPurpose.UserCover => (OpStatus.Ok, OpStatus.Invalid, OpStatus.Ok, OpStatus.Ok, OpStatus.Invalid),
            StorageObjectPurpose.RoomAvatar => (OpStatus.Invalid, OpStatus.Invalid, OpStatus.Ok, OpStatus.Ok, OpStatus.Invalid),
            StorageObjectPurpose.ChatAttachment => (OpStatus.Ok, OpStatus.Invalid, OpStatus.Ok, OpStatus.Ok, OpStatus.Invalid),
            StorageObjectPurpose.OmniMedia => (OpStatus.Forbidden, OpStatus.Invalid, OpStatus.Ok, OpStatus.NotFound, OpStatus.NotFound),
            StorageObjectPurpose.DataExport => (OpStatus.Invalid, OpStatus.Invalid, OpStatus.Ok, OpStatus.NotFound, OpStatus.NotFound),
            StorageObjectPurpose.OrganizationLogo => (OpStatus.Ok, OpStatus.Ok, OpStatus.Ok, OpStatus.Ok, OpStatus.Ok),
            StorageObjectPurpose.StaffRecordFile => (OpStatus.Invalid, OpStatus.Invalid, OpStatus.NotFound, OpStatus.NotFound, OpStatus.NotFound),
            _ => throw new InvalidOperationException($"No answer decided for purpose {purpose}."),
        };
        StorageService service = this.Service(_links);
        StorageObjectId pending = await this.PendingAsync(purpose).ConfigureAwait(true);
        StorageObjectId committed = await this.CommitAsync(purpose).ConfigureAwait(true);

        Assert.Equal(upload, (await service.RequestUploadAsync(this.Owner(), Logo("image/png") with { Purpose = purpose }).ConfigureAwait(true)).Status);
        Assert.Equal(uploadLink, (await service.RequestUploadLinkAsync(this.Owner(), Logo("image/png") with { Purpose = purpose }).ConfigureAwait(true)).Status);
        Assert.Equal(complete, await service.CompleteUploadAsync(this.Owner(), pending).ConfigureAwait(true));
        Assert.Equal(download, (await service.RequestDownloadAsync(this.Owner(), committed).ConfigureAwait(true)).Status);
        Assert.Equal(link, (await service.RequestDownloadLinkAsync(this.Owner(), committed).ConfigureAwait(true)).Status);
    }

    // What the three operations of staff files answer the owner for their own file of each purpose: only a staff file is
    // served. The sidecar that checks stored bytes is not configured here, so a staff file that passes the row check is
    // Unavailable.
    [Theory]
    [MemberData(nameof(EveryPurpose))]
    public async Task StaffFileRequests_AnswerEveryPurposeAsDecided(StorageObjectPurpose purpose)
    {
        (OpStatus verify, OpStatus download) = purpose == StorageObjectPurpose.StaffRecordFile
            ? (OpStatus.Unavailable, OpStatus.Ok)
            : (OpStatus.NotFound, OpStatus.NotFound);
        StaffFileTransfer service = new(_objects, _identity, _time, null, TestDependencies.Quota(), _links);
        StorageObjectId pending = await this.PendingAsync(purpose).ConfigureAwait(true);
        StorageObjectId committed = await this.CommitAsync(purpose).ConfigureAwait(true);

        Assert.Equal(verify, await service.VerifyStaffFileUploadAsync(this.Owner(), pending).ConfigureAwait(true));
        Assert.Equal(download, (await service.IssueStaffFileLinkAsync(this.Owner(), committed).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.RequestStaffFileUploadLinkAsync(this.Owner(), "application/pdf", 1024).ConfigureAwait(true)).Status);
    }

    [Theory]
    [MemberData(nameof(EveryPurposeButTheLogo))]
    public async Task UploadLink_AnyOtherPurpose_IsInvalidAndWritesNothing(StorageObjectPurpose purpose)
    {
        RequestObjectUploadLinkOutcome outcome = await this.Service(_links)
            .RequestUploadLinkAsync(this.Owner(), Logo("image/png") with { Purpose = purpose }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, outcome.Status);
        Assert.Null(outcome.Link);
        Assert.Empty(_links.Asked);
        Assert.Equal(0, _objects.CountObjects(_organization));
    }

    [Fact]
    public async Task UploadLink_WithoutSettingsManage_IsForbidden()
    {
        RequestObjectUploadLinkOutcome outcome = await this.Service(_links)
            .RequestUploadLinkAsync(this.Context(_organization, _member, OrganizationRole.Member), Logo("image/png")).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        Assert.Empty(_links.Asked);
        Assert.Equal(0, _objects.CountObjects(_organization));
    }

    [Fact]
    public async Task StaffFileUploadLink_ByADisabledMember_IsForbiddenAndAsksForNoLink()
    {
        MemberId disabled = MemberId.NewVersion7();
        this.SeedMember(_organization, disabled, "Disabled", OrganizationRole.Owner, MemberStatus.Disabled);
        StaffFileTransfer service = new(_objects, _identity, _time, null, TestDependencies.Quota(), _links);

        RequestObjectUploadLinkOutcome outcome = await service
            .RequestStaffFileUploadLinkAsync(this.Context(_organization, disabled, OrganizationRole.Owner), "application/pdf", 1024).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, outcome.Status);
        Assert.Empty(_links.Asked);
        Assert.Equal(0, _objects.CountObjects(_organization));
    }

    [Fact]
    public async Task UploadLink_NoSidecarOrNoAnswer_IsUnavailableAndWritesNothing()
    {
        RequestObjectUploadLinkOutcome without = await this.Service(links: null).RequestUploadLinkAsync(this.Owner(), Logo("image/png")).ConfigureAwait(true);
        _links.Answers = false;
        RequestObjectUploadLinkOutcome silent = await this.Service(_links).RequestUploadLinkAsync(this.Owner(), Logo("image/png")).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, without.Status);
        Assert.Equal(OpStatus.Unavailable, silent.Status);
        Assert.Equal(0, _objects.CountObjects(_organization));
    }

    [Fact]
    public async Task DownloadLink_Logo_IsForMembersOfThatOrganizationOnly()
    {
        StorageObjectId logo = await this.CommitAsync(StorageObjectPurpose.OrganizationLogo).ConfigureAwait(true);
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId mallory = MemberId.NewVersion7();
        this.SeedMember(other, mallory, "Mallory", OrganizationRole.Owner);
        StorageService service = this.Service(_links);

        RequestObjectDownloadLinkOutcome own = await service.RequestDownloadLinkAsync(this.Context(_organization, _member, OrganizationRole.Member), logo).ConfigureAwait(true);
        RequestObjectDownloadLinkOutcome foreign = await service.RequestDownloadLinkAsync(this.Context(other, mallory, OrganizationRole.Owner), logo).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, own.Status);
        Assert.Equal(Links.Url, own.Link!.Url);
        Assert.Equal(StoragePresignMethod.Get, Assert.Single(_links.Asked).Method);
        Assert.Equal(OpStatus.NotFound, foreign.Status);
        Assert.Null(foreign.Link);
    }

    [Fact]
    public async Task DownloadLink_ReadableFileOfAnotherPurpose_IsInvalid_AndWhatCannotBeReadStaysNotFound()
    {
        StorageObjectId cover = await this.CommitAsync(StorageObjectPurpose.UserCover).ConfigureAwait(true);
        StorageObjectId export = await this.CommitAsync(StorageObjectPurpose.DataExport).ConfigureAwait(true);
        // Another member's roomless attachment that no conversation shows.
        StorageObjectId hidden = await this.CommitAsync(StorageObjectPurpose.ChatAttachment).ConfigureAwait(true);
        StorageService service = this.Service(_links);
        RequestContext member = this.Context(_organization, _member, OrganizationRole.Member);

        Assert.Equal(OpStatus.Invalid, (await service.RequestDownloadLinkAsync(member, cover).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.RequestDownloadLinkAsync(member, export).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.RequestDownloadLinkAsync(member, hidden).ConfigureAwait(true)).Status);
        // The right of the file library opens nothing here: it works through the library's own request only.
        RequestContext librarian = this.Context(_organization, _member, OrganizationRole.Owner);
        Assert.True(librarian.Permissions.HasPermission(Permissions.ComplianceFileRead));
        Assert.Equal(OpStatus.NotFound, (await service.RequestDownloadLinkAsync(librarian, hidden).ConfigureAwait(true)).Status);
        Assert.Empty(_links.Asked);
    }

    [Fact]
    public async Task DownloadLink_PictureAMemberSet_IsForMembersOfThatOrganizationOnly()
    {
        StorageObjectId avatar = await this.CommitAsync(StorageObjectPurpose.UserAvatar).ConfigureAwait(true);
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId mallory = MemberId.NewVersion7();
        this.SeedMember(other, mallory, "Mallory", OrganizationRole.Owner);
        StorageService service = this.Service(_links);

        RequestObjectDownloadLinkOutcome own = await service.RequestDownloadLinkAsync(this.Context(_organization, _member, OrganizationRole.Member), avatar).ConfigureAwait(true);
        RequestObjectDownloadLinkOutcome foreign = await service.RequestDownloadLinkAsync(this.Context(other, mallory, OrganizationRole.Owner), avatar).ConfigureAwait(true);
        RequestObjectUploadLinkOutcome upload = await service.RequestUploadLinkAsync(this.Owner(), Logo("image/png") with { Purpose = StorageObjectPurpose.UserAvatar }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, own.Status);
        Assert.Equal(StoragePresignMethod.Get, Assert.Single(_links.Asked).Method);
        Assert.Equal(OpStatus.NotFound, foreign.Status);
        Assert.Null(foreign.Link);
        Assert.Equal(OpStatus.Invalid, upload.Status);
    }

    [Fact]
    public async Task DownloadLink_NoAnswer_IsUnavailable()
    {
        StorageObjectId logo = await this.CommitAsync(StorageObjectPurpose.OrganizationLogo).ConfigureAwait(true);
        _links.Answers = false;

        Assert.Equal(OpStatus.Unavailable, (await this.Service(_links).RequestDownloadLinkAsync(this.Owner(), logo).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unavailable, (await this.Service(links: null).RequestDownloadLinkAsync(this.Owner(), logo).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task TicketRequests_AskTheSidecarForNothing()
    {
        StorageService service = this.Service(_links);
        RequestObjectUploadTicketOutcome upload = await service.RequestUploadAsync(this.Owner(), Logo("image/png")).ConfigureAwait(true);
        Assert.True(await _objects.CommitObjectAsync(_organization, upload.ObjectId, _owner, _time.GetUtcNow()).ConfigureAwait(true));
        RequestObjectDownloadTicketOutcome download = await service.RequestDownloadAsync(this.Owner(), upload.ObjectId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, upload.Status);
        Assert.Equal(OpStatus.Ok, download.Status);
        Assert.Empty(_links.Asked);
    }

    [Fact]
    public async Task SidecarAnswer_BecomesTheLinkWithItsHeaders()
    {
        using AnsweringSidecar sidecar = new();
        using HttpClient http = new(sidecar);
        SidecarStoredObjectWriter writer = new(http, "http://sidecar:8080", _signer, _time);

        StorageLink? link = await writer.IssueAsync(
            new StoragePresignTicket { Method = StoragePresignMethod.Put, OrganizationId = _organization, ObjectId = StorageObjectId.NewVersion7(), ObjectKey = "k", ContentType = "image/png", SizeBytes = 1, ExpiresAtUnixMs = 1 },
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("https://store.example.com/k?sig=1", link!.Url);
        Assert.Equal("*", link.Headers["If-None-Match"]);
    }

    private static RequestObjectUploadTicketCommand Logo(string contentType) => new()
    {
        Purpose = StorageObjectPurpose.OrganizationLogo,
        OriginalFileName = "logo.png",
        ContentType = contentType,
        SizeBytes = 1024,
    };

    private async Task<StorageObjectId> CommitAsync(StorageObjectPurpose purpose)
    {
        StorageObjectId id = await this.PendingAsync(purpose).ConfigureAwait(true);
        Assert.True(await _objects.CommitObjectAsync(_organization, id, _owner, _time.GetUtcNow()).ConfigureAwait(true));
        return id;
    }

    private async Task<StorageObjectId> PendingAsync(StorageObjectPurpose purpose)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _objects.CreatePendingObjectAsync(_organization, new StorageObjectRecord
        {
            OrganizationId = _organization,
            Id = id,
            UploaderId = _owner,
            Purpose = purpose,
            ObjectKey = $"k/{id.Value:N}",
            OriginalFileName = "f.png",
            ContentType = "image/png",
            SizeBytes = 1,
            Status = StorageObjectStatus.Pending,
            CreatedAt = _time.GetUtcNow(),
        }).ConfigureAwait(true);
        return id;
    }

    private RequestContext Owner() => this.Context(_organization, _owner, OrganizationRole.Owner);

    private RequestContext Context(OrganizationId organization, MemberId member, OrganizationRole role)
    {
        string slug = role == OrganizationRole.Owner ? SystemRoleCatalog.OwnerSlug : SystemRoleCatalog.MemberSlug;
        OrganizationRoleDefinition[] assigned = [.. System.Linq.Enumerable.Where(
            SystemRoleCatalog.CreateSystemRoles(organization, _time.GetUtcNow()), r => string.Equals(r.Slug, slug, StringComparison.Ordinal))];
        return new RequestContext(
            organization, member, DeviceSessionId.NewVersion7(), Guid.NewGuid(), role, OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned), 1, 101, CancellationToken.None);
    }

    private void SeedMember(OrganizationId organization, MemberId member, string name, OrganizationRole role, MemberStatus status = MemberStatus.Active)
    {
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = organization.Value.ToString("N"),
            Name = "Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = _time.GetUtcNow(),
        }).GetAwaiter().GetResult();
        RoleId roleId = RoleId.NewVersion7();
        _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = name,
                EmailNormalized = $"{name}@example.com",
                Role = role,
                Status = status,
                PasswordHash = "test-hash",
                CreatedAt = _time.GetUtcNow(),
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            }).GetAwaiter().GetResult();
    }

    private sealed class Links : IStorageLinkIssuer
    {
        public const string Url = "https://store.example.com/bucket/k?X-Amz-Signature=1";

        public bool Answers { get; set; } = true;

        public List<StoragePresignTicket> Asked { get; } = [];

        public Task<StorageLink?> IssueAsync(StoragePresignTicket ticket, CancellationToken ct)
        {
            this.Asked.Add(ticket);
            return Task.FromResult(this.Answers
                ? new StorageLink(Url, new Dictionary<string, string>(StringComparer.Ordinal) { ["If-None-Match"] = "*" })
                : null);
        }
    }

    private sealed class AnsweringSidecar : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"url\":\"https://store.example.com/k?sig=1\",\"method\":\"PUT\",\"expiresAtUnixMs\":1,\"headers\":{\"If-None-Match\":\"*\"}}",
                    Encoding.UTF8,
                    "application/json"),
            });
    }
}
