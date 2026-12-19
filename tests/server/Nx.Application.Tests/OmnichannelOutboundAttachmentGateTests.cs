// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>The per-channel outbound attachment gate: kind, size and caption rules run before the claim.</summary>
public sealed class OmnichannelOutboundAttachmentGateTests
{
    private const long MiB = 1024L * 1024;

    private static readonly OrganizationId s_orgA = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly OrganizationId s_orgB = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly Guid s_zaloAccount = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    private static readonly Guid s_messengerAccount = Guid.Parse("01930000-0000-7000-8000-00000000e202");
    private static readonly Guid s_zaloConversation = Guid.Parse("01930000-0000-7000-8000-00000000e301");
    private static readonly Guid s_messengerConversation = Guid.Parse("01930000-0000-7000-8000-00000000e302");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    public OmnichannelOutboundAttachmentGateTests() => _routing = new InMemoryRoutingStore(_store, _time);

    [Fact]
    public async Task SendChannelMessage_ZaloImageWithCaption_Succeeds()
    {
        StorageObjectId media = this.Seed(s_orgA, "image/png");

        AppendMessageResult result = await this.SendAsync(s_zaloConversation, "bảng giá", media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_ZaloPdfWithCaption_ReturnsInvalid()
    {
        StorageObjectId media = this.Seed(s_orgA, "application/pdf");

        AppendMessageResult result = await this.SendAsync(s_zaloConversation, "bảng giá", media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_ZaloPdfWithoutCaption_Succeeds()
    {
        StorageObjectId media = this.Seed(s_orgA, "application/pdf");

        AppendMessageResult result = await this.SendAsync(s_zaloConversation, string.Empty, media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_MessengerWebp_ReturnsInvalid()
    {
        StorageObjectId media = this.Seed(s_orgA, "image/webp");

        AppendMessageResult result = await this.SendAsync(s_messengerConversation, string.Empty, media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_MessengerPngWithCaption_ReturnsInvalid()
    {
        StorageObjectId media = this.Seed(s_orgA, "image/png");

        AppendMessageResult result = await this.SendAsync(s_messengerConversation, "hello", media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_MessengerPngWithoutCaption_Succeeds()
    {
        StorageObjectId media = this.Seed(s_orgA, "image/png");

        AppendMessageResult result = await this.SendAsync(s_messengerConversation, string.Empty, media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_MessengerPdfOver20MiB_ReturnsInvalid()
    {
        StorageObjectId atCap = this.Seed(s_orgA, "application/pdf", 20 * MiB);
        StorageObjectId overCap = this.Seed(s_orgA, "application/pdf", (20 * MiB) + 1);

        AppendMessageResult over = await this.SendAsync(s_messengerConversation, string.Empty, overCap).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, over.Status);
        Assert.Empty(_store.OutboundJobs);

        AppendMessageResult at = await this.SendAsync(s_messengerConversation, string.Empty, atCap).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, at.Status);
    }

    [Fact]
    public async Task SendChannelMessage_InvalidAttachment_DoesNotClaimConversation()
    {
        StorageObjectId media = this.Seed(s_orgA, "image/webp");
        Guid unassigned = Guid.Parse("01930000-0000-7000-8000-00000000e303");
        _store.SeedConversation(Conversation(s_orgA, unassigned, s_messengerAccount, []), "Khách");
        await this.EnsureSeededAsync().ConfigureAwait(true);
        RoutingSettings selfClaim = RoutingSettings.CreateDefault(s_messengerAccount) with { Mode = RoutingMode.SelfClaim, AutoAssignFirstReplier = true };
        _ = await _routing.SaveSettingsAsync(s_orgA, selfClaim, [], false, s_agent).ConfigureAwait(true);

        AppendMessageResult result = await this.SendAsync(unassigned, string.Empty, media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        ConversationRecord? after = await _store.GetConversationAsync(s_orgA, unassigned).ConfigureAwait(true);
        Assert.NotNull(after);
        Assert.Empty(after.AssigneeMemberIds);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_AttachmentOfAnotherOrganization_ReturnsInvalid()
    {
        StorageObjectId foreign = this.Seed(s_orgB, "image/png");

        AppendMessageResult result = await this.SendAsync(s_zaloConversation, string.Empty, foreign).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    private static ConversationRecord Conversation(OrganizationId org, Guid id, Guid accountId, Guid[] assignees)
        => new()
        {
            OrganizationId = org,
            Id = id,
            ChannelAccountId = accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + id.ToString("N"),
            State = ConversationState.Open,
            AssigneeMemberIds = assignees,
            CreatedAt = DateTimeOffset.UnixEpoch,
            UpdatedAt = DateTimeOffset.UnixEpoch,
        };

    private async Task<AppendMessageResult> SendAsync(Guid conversationId, string body, StorageObjectId media)
    {
        await this.EnsureSeededAsync().ConfigureAwait(false);
        Nx.Application.Omnichannel.OmnichannelService service =
            OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, _routing);
        RequestContext agent = new()
        {
            OrganizationId = s_orgA,
            MemberId = s_agent,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = s_orgA,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [Permissions.OmnichannelConversationHandle],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };
        return await service
            .SendChannelMessageAsync(agent, new SendChannelMessageCommand(conversationId, Guid.CreateVersion7(), body, media.Value))
            .ConfigureAwait(false);
    }

    private bool _seeded;

    private async Task EnsureSeededAsync()
    {
        if (_seeded)
        {
            return;
        }

        _seeded = true;
        await _identity.CreateProvisionedMemberAsync(
            s_orgA,
            new MemberRecord
            {
                OrganizationId = s_orgA,
                Id = s_agent,
                DisplayName = "Member",
                EmailNormalized = $"{s_agent.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = _time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = s_orgA,
                Id = Guid.CreateVersion7(),
                ActorMemberId = s_agent,
                TargetMemberId = s_agent,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(false);
        _store.SeedAccount(this.Account(s_zaloAccount, ChannelKind.ZaloPersonal));
        _store.SeedAccount(this.Account(s_messengerAccount, ChannelKind.FacebookPage));
        _store.SeedConversation(Conversation(s_orgA, s_zaloConversation, s_zaloAccount, [s_agent.Value]), "Khách Zalo");
        _store.SeedConversation(Conversation(s_orgA, s_messengerConversation, s_messengerAccount, [s_agent.Value]), "Khách FB");
    }

    private ChannelAccountRecord Account(Guid id, ChannelKind kind)
        => new()
        {
            OrganizationId = s_orgA,
            Id = id,
            Kind = kind,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

    private StorageObjectId Seed(OrganizationId org, string contentType, long size = 7)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        _store.SeedMediaObject(new StorageObjectRecord
        {
            OrganizationId = org,
            Id = id,
            UploaderId = s_agent,
            RoomId = null,
            Purpose = StorageObjectPurpose.ChatAttachment,
            ObjectKey = StorageDomainPolicy.BuildObjectKey(org, StorageObjectPurpose.ChatAttachment, id),
            OriginalFileName = "x.bin",
            ContentType = contentType,
            SizeBytes = size,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
        });
        return id;
    }
}
