// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Storage;
using Nx.Host.Composition;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>The per-channel outbound attachment gate: kind, size and caption rules run before the claim.</summary>
public sealed class OmnichannelOutboundAttachmentGateTests
{
    private const long MiB = 1024L * 1024;

    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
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
        StorageObjectId media = this.Seed(s_organizationA, "image/png");

        AppendMessageResult result = await this.SendAsync(s_zaloConversation, "bảng giá", media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        OutboundJobRecord job = Assert.Single(_store.OutboundJobs);
        Assert.False(_store.OutboundJobParts.ContainsKey(job.Id), "A caption Zalo carries natively stays one whole-message job.");
    }

    [Fact]
    public async Task SendChannelMessage_ZaloPdfWithCaption_Succeeds_CreatesTwoPartJobs()
    {
        StorageObjectId media = this.Seed(s_organizationA, "application/pdf");

        AppendMessageResult result = await this.SendAsync(s_zaloConversation, "bảng giá", media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        this.AssertTwoPartJobs();
    }

    [Fact]
    public async Task SendChannelMessage_ZaloPdfWithoutCaption_Succeeds()
    {
        StorageObjectId media = this.Seed(s_organizationA, "application/pdf");

        AppendMessageResult result = await this.SendAsync(s_zaloConversation, string.Empty, media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_MessengerWebp_ReturnsInvalid()
    {
        StorageObjectId media = this.Seed(s_organizationA, "image/webp");

        AppendMessageResult result = await this.SendAsync(s_messengerConversation, string.Empty, media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_MessengerPngWithCaption_Succeeds_CreatesTwoPartJobs()
    {
        StorageObjectId media = this.Seed(s_organizationA, "image/png");

        AppendMessageResult result = await this.SendAsync(s_messengerConversation, "bảng giá", media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        this.AssertTwoPartJobs();
        Assert.Equal(DeliveryState.Pending, (await _store.GetMessageAsync(s_organizationA, result.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task SendChannelMessage_MessengerCaptionOver2000_ReturnsInvalid()
    {
        StorageObjectId media = this.Seed(s_organizationA, "image/png");

        AppendMessageResult atCap = await this.SendAsync(s_messengerConversation, new string('a', ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).MaxTextChars!.Value), media).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, atCap.Status);

        AppendMessageResult over = await this.SendAsync(s_messengerConversation, new string('a', ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).MaxTextChars!.Value + 1), media).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, over.Status);
        Assert.Equal(2, _store.OutboundJobs.Count);
    }

    [Fact]
    public async Task SendChannelMessage_SameClientMessageIdTwice_CreatesOnePair()
    {
        StorageObjectId media = this.Seed(s_organizationA, "image/png");
        Guid clientMessageId = Guid.CreateVersion7();

        AppendMessageResult first = await this.SendAsync(s_messengerConversation, "bảng giá", media, clientMessageId).ConfigureAwait(true);
        AppendMessageResult replay = await this.SendAsync(s_messengerConversation, "bảng giá", media, clientMessageId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, first.Status);
        Assert.Equal(OpStatus.Ok, replay.Status);
        Assert.Equal(first.MessageId, replay.MessageId);
        this.AssertTwoPartJobs();
    }

    [Fact]
    public async Task SendChannelMessage_MessengerPngWithoutCaption_Succeeds()
    {
        StorageObjectId media = this.Seed(s_organizationA, "image/png");

        AppendMessageResult result = await this.SendAsync(s_messengerConversation, string.Empty, media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_MessengerPdfOver20MiB_ReturnsInvalid()
    {
        StorageObjectId atCap = this.Seed(s_organizationA, "application/pdf", 20 * MiB);
        StorageObjectId overCap = this.Seed(s_organizationA, "application/pdf", (20 * MiB) + 1);

        AppendMessageResult over = await this.SendAsync(s_messengerConversation, string.Empty, overCap).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, over.Status);
        Assert.Empty(_store.OutboundJobs);

        AppendMessageResult at = await this.SendAsync(s_messengerConversation, string.Empty, atCap).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, at.Status);
    }

    [Fact]
    public async Task SendChannelMessage_InvalidAttachment_DoesNotClaimConversation()
    {
        StorageObjectId media = this.Seed(s_organizationA, "image/webp");
        Guid unassigned = Guid.Parse("01930000-0000-7000-8000-00000000e303");
        _store.SeedConversation(Conversation(s_organizationA, unassigned, s_messengerAccount, []), "Khách");
        await this.EnsureSeededAsync().ConfigureAwait(true);
        RoutingSettings selfClaim = RoutingSettings.CreateDefault(s_messengerAccount) with { Mode = RoutingMode.SelfClaim, AutoAssignFirstReplier = true };
        _ = await _routing.SaveSettingsAsync(s_organizationA, selfClaim, [], false, s_agent).ConfigureAwait(true);

        AppendMessageResult result = await this.SendAsync(unassigned, string.Empty, media).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        ConversationRecord? after = await _store.GetConversationAsync(s_organizationA, unassigned).ConfigureAwait(true);
        Assert.NotNull(after);
        Assert.Empty(after.AssigneeMemberIds);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_AttachmentOfAnotherOrganization_ReturnsInvalid()
    {
        StorageObjectId foreign = this.Seed(s_organizationB, "image/png");

        AppendMessageResult result = await this.SendAsync(s_zaloConversation, string.Empty, foreign).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_CaptionWithAttachmentOfAnotherOrganization_ReturnsInvalid()
    {
        StorageObjectId foreign = this.Seed(s_organizationB, "image/png");

        AppendMessageResult result = await this.SendAsync(s_messengerConversation, "bảng giá", foreign).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_FileQueuedForDeletionWhileSending_ReturnsInvalid()
    {
        StorageObjectId media = this.Seed(s_organizationA, "image/png");
        IOutboundMessageStore gone = Substitute.For<IOutboundMessageStore>();
        _ = gone.AppendOutboundMessageAsync(default, default, default, default, default!, default, default, default, default!, default)
            .ReturnsForAnyArgs(Task.FromResult<AppendOutboundResult?>(new AppendOutboundResult(false, 0, Guid.Empty, null, AttachmentUnavailable: true)));

        AppendMessageResult result = await this.SendAsync(s_zaloConversation, string.Empty, media, outbound: gone).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task SendChannelMessage_RepeatAfterTheFileCanNoLongerBeSent_AnswersTheStoredMessage()
    {
        Guid clientMessageId = Guid.CreateVersion7();
        AppendMessageResult first = await this.SendAsync(s_zaloConversation, string.Empty, this.Seed(s_organizationA, "image/png"), clientMessageId).ConfigureAwait(true);

        AppendMessageResult repeat = await this.SendAsync(s_zaloConversation, string.Empty, new StorageObjectId(Guid.CreateVersion7()), clientMessageId).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, first.MessageId, first.Seq), (repeat.Status, repeat.MessageId, repeat.Seq));
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendChannelMessage_RepeatAfterTheAccountStopped_AnswersTheStoredMessage()
    {
        StorageObjectId media = this.Seed(s_organizationA, "image/png");
        Guid clientMessageId = Guid.CreateVersion7();
        AppendMessageResult first = await this.SendAsync(s_zaloConversation, string.Empty, media, clientMessageId).ConfigureAwait(true);
        ChannelAccountRecord account = (await _store.GetChannelAccountAsync(s_organizationA, s_zaloAccount).ConfigureAwait(true))!;
        _store.SeedAccount(account with { State = ChannelAccountState.Disabled });

        AppendMessageResult repeat = await this.SendAsync(s_zaloConversation, string.Empty, media, clientMessageId).ConfigureAwait(true);
        AppendMessageResult next = await this.SendAsync(s_zaloConversation, string.Empty, media).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, first.MessageId), (repeat.Status, repeat.MessageId));
        Assert.Equal(OpStatus.Unavailable, next.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    private static ConversationRecord Conversation(OrganizationId organizationId, Guid id, Guid accountId, Guid[] assignees)
        => new()
        {
            OrganizationId = organizationId,
            Id = id,
            ChannelAccountId = accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + id.ToString("N"),
            State = ConversationState.Open,
            AssigneeMemberIds = assignees,
            // Inside the reply window of every platform that has one.
            LastInboundAt = new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero),
            CreatedAt = DateTimeOffset.UnixEpoch,
            UpdatedAt = DateTimeOffset.UnixEpoch,
        };

    // One message split in two: the attachment job first, then the text job.
    private void AssertTwoPartJobs()
    {
        System.Collections.Generic.IReadOnlyList<OutboundJobRecord> jobs = _store.OutboundJobs;
        Assert.Equal(2, jobs.Count);
        Assert.Equal(jobs[0].MessageId, jobs[1].MessageId);
        Assert.Equal(OutboundPart.Attachment, _store.OutboundJobParts[jobs[0].Id]);
        Assert.Equal(OutboundPart.Text, _store.OutboundJobParts[jobs[1].Id]);
    }

    private async Task<AppendMessageResult> SendAsync(Guid conversationId, string body, StorageObjectId media, Guid? clientMessageId = null, IOutboundMessageStore? outbound = null)
    {
        await this.EnsureSeededAsync().ConfigureAwait(false);
        OmnichannelServices service =
            OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, _routing, outboundStore: outbound);
        RequestContext agent = new()
        {
            OrganizationId = s_organizationA,
            MemberId = s_agent,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = s_organizationA,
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
            .Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(conversationId, clientMessageId ?? Guid.CreateVersion7(), body, media.Value, Guid.Empty, []))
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
            s_organizationA,
            new MemberRecord
            {
                OrganizationId = s_organizationA,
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
                OrganizationId = s_organizationA,
                Id = Guid.CreateVersion7(),
                ActorMemberId = s_agent,
                TargetMemberId = s_agent,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(false);
        _store.SeedAccount(this.Account(s_zaloAccount, ChannelKind.ZaloPersonal));
        _store.SeedAccount(this.Account(s_messengerAccount, ChannelKind.FacebookPage));
        _store.SeedConversation(Conversation(s_organizationA, s_zaloConversation, s_zaloAccount, [s_agent.Value]), "Khách Zalo");
        _store.SeedConversation(Conversation(s_organizationA, s_messengerConversation, s_messengerAccount, [s_agent.Value]), "Khách FB");
    }

    private ChannelAccountRecord Account(Guid id, ChannelKind kind)
        => new()
        {
            OrganizationId = s_organizationA,
            Id = id,
            Kind = kind,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

    private StorageObjectId Seed(OrganizationId organizationId, string contentType, long size = 7)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        _store.SeedMediaObject(new StorageObjectRecord
        {
            OrganizationId = organizationId,
            Id = id,
            UploaderId = s_agent,
            RoomId = null,
            Purpose = StorageObjectPurpose.ChatAttachment,
            ObjectKey = StorageDomainPolicy.BuildObjectKey(organizationId, StorageObjectPurpose.ChatAttachment, id),
            OriginalFileName = "x.bin",
            ContentType = contentType,
            SizeBytes = size,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
        });
        return id;
    }
}
