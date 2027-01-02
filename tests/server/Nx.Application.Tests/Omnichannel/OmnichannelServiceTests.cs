// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Application.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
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

namespace Nx.Application.Tests.Omnichannel;

public sealed class OmnichannelServiceTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000c001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000d001"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000c101"));
    private static readonly MemberId s_otherAgent = new(Guid.Parse("01930000-0000-7000-8000-00000000c102"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000c103"));
    private static readonly MemberId s_inactive = new(Guid.Parse("01930000-0000-7000-8000-00000000c104"));
    private static readonly MemberId s_outsider = new(Guid.Parse("01930000-0000-7000-8000-00000000d101"));
    private static readonly Guid s_accountId = Guid.Parse("01930000-0000-7000-8000-00000000c201");
    private static readonly Guid s_conversationId = Guid.Parse("01930000-0000-7000-8000-00000000c301");
    private static readonly Guid s_foreignConversationId = Guid.Parse("01930000-0000-7000-8000-00000000d301");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private OmnichannelServices? _service;

    public OmnichannelServiceTests() => _routing = new InMemoryRoutingStore(_store, _time);

    [Fact]
    public async Task EveryOperation_CallerWithoutOmnichannelPermissions_IsForbidden()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext none = Ctx(s_agent);
        Guid client = Guid.CreateVersion7();

        Assert.Equal(OpStatus.Forbidden, (await service.Accounts.StartQrLoginAsync(none, ChannelKind.ZaloPersonal, Guid.Empty, Guid.Empty).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.Accounts.CancelQrLoginAsync(none, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, (await service.Accounts.ListChannelAccountsAsync(none).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.Accounts.DisconnectChannelAccountAsync(none, s_accountId).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.Accounts.ReconnectChannelAccountAsync(none, s_accountId).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, (await service.Sync.SyncConversationsAsync(none, 10).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.Sync.SyncConversationAsync(none, s_conversationId, 0, 10).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.Outbound.SendChannelMessageAsync(none, new SendChannelMessageCommand(s_conversationId, client, "hi", Guid.Empty, Guid.Empty, [])).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await service.Outbound.AddInternalNoteAsync(none, s_conversationId, client, "note").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.Assignment.SetAssigneesAsync(none, s_conversationId, [s_agent.Value]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.MessageActions.MarkReadAsync(none, s_conversationId, 1).ConfigureAwait(true));

        Assert.Empty(_store.Commands);
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task ComplianceOversee_DoesNotGrantOmnichannelWrites()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext oversee = Ctx(s_agent, Permissions.ComplianceOverseeRead);

        AppendMessageResult reply = await service
            .Outbound.SendChannelMessageAsync(oversee, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, reply.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task EveryOperation_InactiveCaller_IsUnauthorized()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext ctx = Ctx(s_inactive, Permissions.OmnichannelConversationRead, Permissions.OmnichannelChannelAccountManage);

        Assert.Equal(OpStatus.Unauthorized, (await service.Sync.SyncConversationsAsync(ctx, 10).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await service.Accounts.StartQrLoginAsync(ctx, ChannelKind.ZaloPersonal, Guid.Empty, Guid.Empty).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task StartQrLogin_Admin_CreatesPendingCommandForCallerWithTosVersion()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        StartQrLoginResult result = await service
            .Accounts.StartQrLoginAsync(Ctx(s_admin, Permissions.OmnichannelChannelAccountManage), ChannelKind.ZaloPersonal, Guid.Empty, Guid.Empty)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(result.LoginId, command.Id);
        Assert.Equal(ConnectorCommandKind.BeginLogin, command.Kind);
        Assert.Equal(ConnectorCommandState.Pending, command.State);
        Assert.Equal(ChannelKind.ZaloPersonal, command.ChannelKind);
        Assert.Equal(s_admin, command.RequestedByMemberId);
        Assert.Equal(s_organizationA, command.OrganizationId);
        Assert.Equal(_time.GetUtcNow().AddMinutes(3), command.ExpiresAt);
        Assert.Contains($"\"tosWarningVersion\":{ChannelAccountService.QrLoginWarningVersion}", command.PayloadJson, StringComparison.Ordinal);
        Assert.Contains("\"tosWarningVersion\":4", command.PayloadJson, StringComparison.Ordinal);
        Assert.Equal("{\"tosWarningVersion\":4}", command.PayloadJson);
        Assert.Equal(new BeginLoginRequest(4), JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.BeginLoginRequest));
    }

    [Theory]
    [InlineData(false, "{\"channelKind\":1,\"warningVersion\":4}")]
    [InlineData(true, "{\"channelKind\":1,\"warningVersion\":4,\"channelAccountId\":\"01930000-0000-7000-8000-00000000c201\"}")]
    public async Task StartQrLogin_RecordsWhoAcceptedWhichWarning_AndTheAccountOnlyWhenItIsKnown(bool known, string detail)
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Guid account = known ? s_accountId : Guid.Empty;

        _ = await service
            .Accounts.StartQrLoginAsync(Ctx(s_admin, Permissions.OmnichannelChannelAccountManage), ChannelKind.ZaloPersonal, account, Guid.Empty)
            .ConfigureAwait(true);

        Assert.Equal(
            new InMemoryOmnichannelStore.RecordedAudit(s_organizationA, s_admin, AuditAction.ChannelAccountWarningAccepted, known ? s_accountId : null, detail),
            Assert.Single(_store.Audits));
    }

    [Fact]
    public async Task CancelQrLogin_OnlyTheRequesterOfAStartCommand_QueuesCancel()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext admin = Ctx(s_admin, Permissions.OmnichannelChannelAccountManage);
        RequestContext otherAdmin = Ctx(s_otherAgent, Permissions.OmnichannelChannelAccountManage);
        StartQrLoginResult started = await service.Accounts.StartQrLoginAsync(admin, ChannelKind.ZaloPersonal, Guid.Empty, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await service.Accounts.CancelQrLoginAsync(otherAdmin, started.LoginId).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.Accounts.CancelQrLoginAsync(admin, Guid.CreateVersion7()).ConfigureAwait(true));
        _ = Assert.Single(_store.Commands);

        Assert.Equal(OpStatus.Ok, await service.Accounts.CancelQrLoginAsync(admin, started.LoginId).ConfigureAwait(true));

        Assert.Equal(2, _store.Commands.Count);
        Assert.Contains(_store.Commands, static c => c.Kind == ConnectorCommandKind.CancelLogin && c.RequestedByMemberId == s_admin);
        _ = Assert.Single(_store.Audits);
    }

    [Fact]
    public async Task CancelQrLogin_CopiesTheKindOfTheStartCommand()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext admin = Ctx(s_admin, Permissions.OmnichannelChannelAccountManage);
        StartQrLoginResult started = await service.Accounts.StartQrLoginAsync(admin, ChannelKind.ZaloPersonal, Guid.Empty, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.Accounts.CancelQrLoginAsync(admin, started.LoginId).ConfigureAwait(true));

        ConnectorCommandRecord start = _store.Commands.Single(static c => c.Kind == ConnectorCommandKind.BeginLogin);
        ConnectorCommandRecord cancel = _store.Commands.Single(static c => c.Kind == ConnectorCommandKind.CancelLogin);
        Assert.Equal(start.ChannelKind, cancel.ChannelKind);
    }

    [Fact]
    public async Task ListChannelAccounts_Admin_ReturnsOnlyOwnOrganization()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        ListChannelAccountsResult result = await service
            .Accounts.ListChannelAccountsAsync(Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelChannelAccountManage))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ChannelAccountRecord account = Assert.Single(result.Accounts);
        Assert.Equal(s_accountId, account.Id);
    }

    [Fact]
    public async Task StartQrLogin_WithChannelAccountId_QueuesACommandTargetingThatAccount()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        StartQrLoginResult result = await service
            .Accounts.StartQrLoginAsync(Ctx(s_admin, Permissions.OmnichannelChannelAccountManage), ChannelKind.ZaloPersonal, s_accountId, Guid.Empty)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(s_accountId, command.ChannelAccountId);
        Assert.Equal(ConnectorCommandKind.BeginLogin, command.Kind);
        Assert.Equal(ChannelKind.ZaloPersonal, command.ChannelKind);
    }

    [Fact]
    public async Task StartQrLogin_WithoutChannelAccountId_QueuesAnUntargetedCommand()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        _ = await service
            .Accounts.StartQrLoginAsync(Ctx(s_admin, Permissions.OmnichannelChannelAccountManage), ChannelKind.ZaloPersonal, Guid.Empty, Guid.Empty)
            .ConfigureAwait(true);

        Assert.Null(Assert.Single(_store.Commands).ChannelAccountId);
    }

    [Fact]
    public async Task StartQrLogin_UnknownAccount_IsNotFound_AndQueuesNothing()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Guid target = Guid.CreateVersion7();

        StartQrLoginResult result = await service
            .Accounts.StartQrLoginAsync(Ctx(s_admin, Permissions.OmnichannelChannelAccountManage), ChannelKind.ZaloPersonal, target, Guid.Empty)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Equal(Guid.Empty, result.LoginId);
        Assert.Empty(_store.Commands);
        Assert.Empty(_store.Audits);
    }

    [Theory]
    [InlineData(ChannelKind.FacebookPage)]
    [InlineData((ChannelKind)0)]
    [InlineData((ChannelKind)200)]
    public async Task StartQrLogin_KindWithoutQrLinking_ReturnsInvalid(ChannelKind kind)
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        StartQrLoginResult result = await service
            .Accounts.StartQrLoginAsync(Ctx(s_admin, Permissions.OmnichannelChannelAccountManage), kind, Guid.Empty, Guid.Empty)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.Commands);
        Assert.Empty(_store.Audits);
    }

    [Theory]
    [InlineData(ChannelKind.ZaloPersonal, ChannelKind.FacebookPage)]
    [InlineData(ChannelKind.FacebookPage, ChannelKind.ZaloPersonal)]
    public async Task StartQrLogin_AccountOfAnotherKind_ReturnsNotFound(ChannelKind stored, ChannelKind requested)
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Guid target = Guid.CreateVersion7();
        _store.SeedAccount(this.Account(s_organizationA, target, "Shop A2") with { Kind = stored });

        StartQrLoginResult result = await service
            .Accounts.StartQrLoginAsync(Ctx(s_admin, Permissions.OmnichannelChannelAccountManage), requested, target, Guid.Empty)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(_store.Commands);
        Assert.Empty(_store.Audits);
    }

    [Fact]
    public async Task StartQrLogin_AccountOfAnotherOrganization_ReturnsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Guid target = Guid.CreateVersion7();
        _store.SeedAccount(this.Account(s_organizationB, target, "Shop B2"));

        StartQrLoginResult result = await service
            .Accounts.StartQrLoginAsync(Ctx(s_admin, Permissions.OmnichannelChannelAccountManage), ChannelKind.ZaloPersonal, target, Guid.Empty)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(_store.Commands);
        Assert.Empty(_store.Audits);
    }

    [Fact]
    public async Task ListChannelAccounts_Agent_GetsStatesWithoutReasonOrLastConnected_AndCannotManage()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        _store.SeedAccount(this.Account(s_organizationA, s_accountId, "Shop A") with
        {
            State = ChannelAccountState.NeedsRelogin,
            StateReason = "session_expired",
            LastConnectedAt = _time.GetUtcNow(),
        });

        ListChannelAccountsResult result = await service
            .Accounts.ListChannelAccountsAsync(Ctx(s_agent, Permissions.OmnichannelConversationRead))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ChannelAccountRecord account = Assert.Single(result.Accounts);
        Assert.Equal(ChannelAccountState.NeedsRelogin, account.State);
        Assert.Equal(string.Empty, account.StateReason);
        Assert.Null(account.LastConnectedAt);
        Assert.False(result.CallerCanManage);
    }

    [Fact]
    public async Task ListChannelAccounts_Manager_GetsTheReason_AndCanManage()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        DateTimeOffset connected = _time.GetUtcNow();
        _store.SeedAccount(this.Account(s_organizationA, s_accountId, "Shop A") with
        {
            State = ChannelAccountState.NeedsRelogin,
            StateReason = "session_expired",
            LastConnectedAt = connected,
        });

        ListChannelAccountsResult result = await service
            .Accounts.ListChannelAccountsAsync(Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelChannelAccountManage))
            .ConfigureAwait(true);

        ChannelAccountRecord account = Assert.Single(result.Accounts);
        Assert.Equal("session_expired", account.StateReason);
        Assert.Equal(connected, account.LastConnectedAt);
        Assert.True(result.CallerCanManage);
    }

    [Fact]
    public async Task ListChannelAccounts_WithoutConversationRead_IsForbidden()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        ListChannelAccountsResult onlyManage = await service
            .Accounts.ListChannelAccountsAsync(Ctx(s_admin, Permissions.OmnichannelChannelAccountManage))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, onlyManage.Status);
        Assert.Empty(onlyManage.Accounts);
        Assert.False(onlyManage.CallerCanManage);
    }

    [Fact]
    public async Task DisconnectAndReconnect_ExistingAccount_QueueCommands_UnknownAccountNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext admin = Ctx(s_admin, Permissions.OmnichannelChannelAccountManage);

        Assert.Equal(OpStatus.NotFound, await service.Accounts.DisconnectChannelAccountAsync(admin, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.Accounts.DisconnectChannelAccountAsync(admin, s_accountId).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.Accounts.ReconnectChannelAccountAsync(admin, s_accountId).ConfigureAwait(true));

        Assert.Equal(2, _store.Commands.Count);
        Assert.Contains(_store.Commands, static c => c.Kind == ConnectorCommandKind.DisconnectAccount && c.ChannelAccountId == s_accountId);
        Assert.Contains(_store.Commands, static c => c.Kind == ConnectorCommandKind.ReconnectAccount && c.ChannelAccountId == s_accountId);
    }

    [Fact]
    public async Task SyncConversations_Reader_SeesUnreadAndOtherOrganizationInvisible()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext reader = Ctx(s_agent, Permissions.OmnichannelConversationRead);

        SyncConversationsResult result = await service.Sync.SyncConversationsAsync(reader, 50).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConversationSummary summary = Assert.Single(result.Conversations);
        Assert.Equal(s_conversationId, summary.Conversation.Id);
        Assert.Equal(2, summary.UnreadCount);
        Assert.Equal("second", summary.LastMessagePreview);
    }

    [Fact]
    public async Task SyncConversation_PagesAndRejectsOtherOrganizationConversation()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext reader = Ctx(s_agent, Permissions.OmnichannelConversationRead);

        SyncConversationResult newest = await service.Sync.SyncConversationAsync(reader, s_conversationId, 0, 5).ConfigureAwait(true);
        SyncConversationResult firstPage = await service.Sync.SyncConversationAsync(reader, s_conversationId, 1, 1).ConfigureAwait(true);
        SyncConversationResult secondPage = await service.Sync.SyncConversationAsync(reader, s_conversationId, firstPage.Cursor, 5).ConfigureAwait(true);
        SyncConversationResult foreign = await service.Sync.SyncConversationAsync(reader, s_foreignConversationId, 0, 5).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, firstPage.Status);
        Assert.False(newest.HasMore);
        Assert.Equal([1L, 2L], [.. Seqs(newest.Messages)]);
        Assert.Equal(newest.Messages.Max(static m => m.ModSeq), newest.Cursor);
        Assert.True(firstPage.HasMore);
        Assert.Equal([1L], [.. Seqs(firstPage.Messages)]);
        Assert.False(secondPage.HasMore);
        Assert.Equal([2L], [.. Seqs(secondPage.Messages)]);
        Assert.Equal(OpStatus.NotFound, foreign.Status);
        Assert.Empty(foreign.Messages);
    }

    [Fact]
    public async Task SendReply_AssigneeWithHandle_QueuesOneOutboundJobAndPublishesOnce()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelConversationHandle);
        SendChannelMessageCommand command = new(s_conversationId, Guid.CreateVersion7(), "  hello  ", Guid.Empty, Guid.Empty, []);

        AppendMessageResult first = await service.Outbound.SendChannelMessageAsync(agent, command).ConfigureAwait(true);
        AppendMessageResult retry = await service.Outbound.SendChannelMessageAsync(agent, command).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, first.Status);
        Assert.Equal(OpStatus.Ok, retry.Status);
        Assert.Equal(first.MessageId, retry.MessageId);
        Assert.Equal(first.Seq, retry.Seq);
        _ = Assert.Single(_store.OutboundJobs);
        (OrganizationId organization, ChannelMessageRecord published) = Assert.Single(_realtime.Messages);
        Assert.Equal(s_organizationA, organization);
        Assert.Equal("hello", published.Body);
        Assert.Equal(MessageDirection.Outbound, published.Direction);
        _ = Assert.Single(_realtime.Conversations);
    }

    [Fact]
    public async Task SendReply_NonAssigneeWithoutAssign_IsForbidden_ButAssignHolderMayReply()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext stranger = Ctx(s_otherAgent, Permissions.OmnichannelConversationHandle);
        RequestContext supervisor = Ctx(s_admin, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

        AppendMessageResult denied = await service
            .Outbound.SendChannelMessageAsync(stranger, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);
        AppendMessageResult allowed = await service
            .Outbound.SendChannelMessageAsync(supervisor, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, denied.Status);
        Assert.Equal(OpStatus.Ok, allowed.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendReply_InvalidInput_IsRejectedWithoutSideEffects()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelConversationHandle);

        OpStatus[] statuses =
        [
            (await service.Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "   ", Guid.Empty, Guid.Empty, [])).ConfigureAwait(true)).Status,
            (await service.Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), new string('x', 4001), Guid.Empty, Guid.Empty, [])).ConfigureAwait(true)).Status,
            (await service.Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.Empty, "hi", Guid.Empty, Guid.Empty, [])).ConfigureAwait(true)).Status,
            (await service.Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", Guid.CreateVersion7(), Guid.Empty, [])).ConfigureAwait(true)).Status,
        ];

        Assert.All(statuses, static s => Assert.Equal(OpStatus.Invalid, s));
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_realtime.Messages);
    }

    [Theory]
    [InlineData(StorageObjectPurpose.OmniMedia)]
    [InlineData(StorageObjectPurpose.ChatAttachment)]
    public async Task SendReply_ImageAttachment_IsAcceptedWithoutBody_AndQueuedWithTheObject(StorageObjectPurpose purpose)
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationRead);
        StorageObjectId media = this.SeedMedia(s_organizationA, purpose, "image/png");
        if (purpose == StorageObjectPurpose.OmniMedia)
        {
            _ = _store.SeedInboundMessage(s_organizationA, s_conversationId, "photo", _time.GetUtcNow(), media.Value);
        }

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "   ", media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
        (_, ChannelMessageRecord published) = Assert.Single(_realtime.Messages);
        Assert.Equal(media.Value, published.AttachmentObjectId);
        Assert.Equal("image/png", published.AttachmentContentType);
        Assert.Equal(string.Empty, published.Body);
    }

    [Fact]
    public async Task SendReply_ImageWithCaption_KeepsTheCaptionAsBody()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelConversationHandle);
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.ChatAttachment, "image/jpeg");

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "bảng giá", media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        (_, ChannelMessageRecord published) = Assert.Single(_realtime.Messages);
        Assert.Equal("bảng giá", published.Body);
        Assert.Equal(media.Value, published.AttachmentObjectId);
    }

    [Fact]
    public async Task SendReply_UnusableAttachment_IsInvalidWithoutSideEffects()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelConversationHandle);
        StorageObjectId foreign = this.SeedMedia(s_organizationB, StorageObjectPurpose.OmniMedia, "image/png");
        StorageObjectId notImage = this.SeedMedia(s_organizationA, StorageObjectPurpose.ChatAttachment, "text/html");
        StorageObjectId roomScoped = this.SeedMedia(s_organizationA, StorageObjectPurpose.ChatAttachment, "image/png", RoomId.NewVersion7());
        StorageObjectId pending = this.SeedMedia(s_organizationA, StorageObjectPurpose.OmniMedia, "image/png", status: StorageObjectStatus.Pending);

        OpStatus[] statuses =
        [
            .. new[] { foreign, notImage, roomScoped, pending }.Select(id => service
                .Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", id.Value, Guid.Empty, []))
                .GetAwaiter().GetResult().Status),
        ];

        Assert.All(statuses, static status => Assert.Equal(OpStatus.Invalid, status));
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task SendChannelMessage_PdfAttachmentOfTheCaller_IsAccepted()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelConversationHandle);
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.ChatAttachment, "application/pdf");

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), string.Empty, media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        (_, ChannelMessageRecord published) = Assert.Single(_realtime.Messages);
        Assert.Equal("application/pdf", published.AttachmentContentType);
    }

    [Fact]
    public async Task SendChannelMessage_VideoAttachment_ReturnsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelConversationHandle);
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.ChatAttachment, "video/mp4");

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task SendReply_RoomlessAttachmentUploadedByCaller_IsAccepted()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        StorageObjectId media = this.SeedRoomlessAttachment(s_organizationA, s_agent);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Ctx(s_agent, Permissions.OmnichannelConversationHandle), new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendReply_RoomlessAttachmentUploadedByOtherMemberOfSameOrganization_IsInvalidWithoutSideEffects()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        StorageObjectId media = this.SeedRoomlessAttachment(s_organizationA, MemberId.NewVersion7());
        ConversationRecord before = (await _store.GetConversationAsync(s_organizationA, s_conversationId).ConfigureAwait(true))!;

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Ctx(s_agent, Permissions.OmnichannelConversationHandle), new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_realtime.Messages);
        ConversationRecord after = (await _store.GetConversationAsync(s_organizationA, s_conversationId).ConfigureAwait(true))!;
        Assert.Equal(before.AssigneeMemberIds, after.AssigneeMemberIds);
    }

    [Fact]
    public async Task SendReply_RoomlessAttachmentOfOtherOrganization_IsInvalidWithoutSideEffects()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        StorageObjectId media = this.SeedRoomlessAttachment(s_organizationB, s_agent);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Ctx(s_agent, Permissions.OmnichannelConversationHandle), new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task SendReply_OmniMediaWithoutUploader_StillAccepted()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.OmniMedia, "image/png");
        _ = _store.SeedInboundMessage(s_organizationA, s_conversationId, "photo", _time.GetUtcNow(), media.Value);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Ctx(s_agent, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationRead), new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
    }

    [Fact]
    public async Task InternalNote_NeverCarriesMedia()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelNoteWrite, Permissions.OmnichannelConversationRead);

        AppendMessageResult note = await service.Outbound.AddInternalNoteAsync(agent, s_conversationId, Guid.CreateVersion7(), "ghi chú").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, note.Status);
        (_, ChannelMessageRecord published) = Assert.Single(_realtime.Messages);
        Assert.Null(published.AttachmentObjectId);
        Assert.Empty(_store.OutboundJobs);
    }

    [Theory]
    [InlineData(ChannelAccountState.Connecting)]
    [InlineData(ChannelAccountState.Degraded)]
    [InlineData(ChannelAccountState.NeedsRelogin)]
    [InlineData(ChannelAccountState.Disabled)]
    public async Task SendReply_ChannelAccountNotActive_IsUnavailable(ChannelAccountState state)
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        await _store.SetChannelAccountStateAsync(s_organizationA, s_accountId, state, "session_expired").ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Ctx(s_agent, Permissions.OmnichannelConversationHandle), new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), "hi", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task AddInternalNote_WhileAccountNeedsRelogin_Succeeds_AndCreatesNoOutboundJob()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        await _store.SetChannelAccountStateAsync(s_organizationA, s_accountId, ChannelAccountState.NeedsRelogin, "session_expired").ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.AddInternalNoteAsync(Ctx(s_agent, Permissions.OmnichannelConversationRead, Permissions.OmnichannelNoteWrite), s_conversationId, Guid.CreateVersion7(), "ghi chú")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendReply_ConversationOfOtherOrganization_IsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Ctx(s_agent, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign), new SendChannelMessageCommand(s_foreignConversationId, Guid.CreateVersion7(), "hi", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task AddInternalNote_Writer_NeverCreatesOutboundJob_AndPublishesToAgents()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext writer = Ctx(s_agent, Permissions.OmnichannelConversationRead, Permissions.OmnichannelNoteWrite);

        AppendMessageResult result = await service
            .Outbound.AddInternalNoteAsync(writer, s_conversationId, Guid.CreateVersion7(), "customer is VIP")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Empty(_store.OutboundJobs);
        (_, ChannelMessageRecord published) = Assert.Single(_realtime.Messages);
        Assert.Equal(MessageDirection.InternalNote, published.Direction);
    }

    [Fact]
    public async Task AddInternalNote_WithoutNoteWrite_IsForbidden()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        AppendMessageResult result = await service
            .Outbound.AddInternalNoteAsync(Ctx(s_agent, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle), s_conversationId, Guid.CreateVersion7(), "note")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task SetAssignees_Supervisor_ReplacesAssigneesAndRejectsForeignOrInactiveMembers()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext supervisor = Ctx(s_admin, Permissions.OmnichannelConversationAssign);

        Assert.Equal(OpStatus.NotFound, await service.Assignment.SetAssigneesAsync(supervisor, s_conversationId, [s_outsider.Value]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.Assignment.SetAssigneesAsync(supervisor, s_conversationId, [s_inactive.Value]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.Assignment.SetAssigneesAsync(supervisor, s_conversationId, [s_otherAgent.Value, s_otherAgent.Value]).ConfigureAwait(true));

        ConversationRecord? stored = await _store.GetConversationAsync(s_organizationA, s_conversationId).ConfigureAwait(true);
        Assert.Equal([s_otherAgent.Value], stored!.AssigneeMemberIds);
        _ = Assert.Single(_realtime.Conversations);
    }

    [Fact]
    public async Task SetAssignees_TellsWhoWasReplaced_OnlyWhenTheAssigneesChange()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext supervisor = Ctx(s_admin, Permissions.OmnichannelConversationAssign);
        Assert.Equal(OpStatus.Ok, await service.Assignment.SetAssigneesAsync(supervisor, s_conversationId, [s_agent.Value]).ConfigureAwait(true));
        int before = _realtime.Removals.Count;

        Assert.Equal(OpStatus.Ok, await service.Assignment.SetAssigneesAsync(supervisor, s_conversationId, [s_agent.Value]).ConfigureAwait(true));
        Assert.Equal(before, _realtime.Removals.Count);

        Assert.Equal(OpStatus.Ok, await service.Assignment.SetAssigneesAsync(supervisor, s_conversationId, [s_otherAgent.Value]).ConfigureAwait(true));
        Assert.Equal(before + 1, _realtime.Removals.Count);
        Assert.Equal(s_organizationA, _realtime.Removals[^1].OrganizationId);
        Assert.Equal(s_conversationId, _realtime.Removals[^1].ConversationId);
        Assert.Equal([s_agent.Value], _realtime.Removals[^1].Replaced);
    }

    [Fact]
    public async Task SetAssignees_TheRemovalFails_TheChangeStillSucceeds()
    {
        IConversationRealtimeNotifier failing = Substitute.For<IConversationRealtimeNotifier>();
        _ = failing.PublishConversationRemovedAsync(default, default, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));
        _ = await this.CreateAsync().ConfigureAwait(true);
        OmnichannelServices service = OmnichannelServiceComposer.Create(_store, _identity, failing, _time, new InMemoryRoutingStore(_store, _time));

        OpStatus status = await service
            .Assignment.SetAssigneesAsync(Ctx(s_admin, Permissions.OmnichannelConversationAssign), s_conversationId, [s_otherAgent.Value])
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await failing.ReceivedWithAnyArgs(1).PublishConversationRemovedAsync(default, default, default!, default).ConfigureAwait(true);
    }

    private static readonly MemberId s_invited = new(Guid.Parse("01930000-0000-7000-8000-00000000c105"));
    private static readonly MemberId s_inactiveToo = new(Guid.Parse("01930000-0000-7000-8000-00000000c106"));

    [Theory]
    [InlineData(MemberStatus.Disabled)]
    [InlineData(MemberStatus.Invited)]
    public async Task SetAssignees_PresentInactiveAssignee_IsDroppedAndTheAdditionIsStored(MemberStatus status)
    {
        MemberId stale = status == MemberStatus.Invited ? s_invited : s_inactive;
        OmnichannelServices service = await this.CreateWithAssigneesAsync(s_agent, stale).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.Assignment.SetAssigneesAsync(Supervisor(), s_conversationId, [s_agent.Value, stale.Value, s_otherAgent.Value]).ConfigureAwait(true));

        Assert.Equal([s_agent.Value, s_otherAgent.Value], await this.AssigneesAsync().ConfigureAwait(true));
        _ = Assert.Single(_realtime.Conversations);
    }

    [Fact]
    public async Task SetAssignees_TwoInactiveAssigneesWithOneRemoved_StoresNeither()
    {
        OmnichannelServices service = await this.CreateWithAssigneesAsync(s_agent, s_inactive, s_inactiveToo).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.Assignment.SetAssigneesAsync(Supervisor(), s_conversationId, [s_agent.Value, s_inactive.Value]).ConfigureAwait(true));

        Assert.Equal([s_agent.Value], await this.AssigneesAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task SetAssignees_OnlyPresentInactiveAssignees_LeavesTheConversationUnassigned()
    {
        OmnichannelServices service = await this.CreateWithAssigneesAsync(s_inactive, s_inactiveToo).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.Assignment.SetAssigneesAsync(Supervisor(), s_conversationId, [s_inactive.Value, s_inactiveToo.Value]).ConfigureAwait(true));

        Assert.Empty(await this.AssigneesAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task SetAssignees_BesideAPresentInactiveAssignee_StillRefusesEveryOtherTarget()
    {
        OmnichannelServices service = await this.CreateWithAssigneesAsync(s_inactive).ConfigureAwait(true);
        _store.SeedConversation(this.Conversation(s_organizationA, s_otherAccountConversationId, s_accountId, [s_inactiveToo.Value]), "Khách A2");
        RequestContext supervisor = Supervisor();

        // Present on another conversation only, so new to this one.
        Assert.Equal(OpStatus.Invalid, await service.Assignment.SetAssigneesAsync(supervisor, s_conversationId, [s_inactive.Value, s_inactiveToo.Value]).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.Assignment.SetAssigneesAsync(supervisor, s_conversationId, [s_inactive.Value, Guid.CreateVersion7()]).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.Assignment.SetAssigneesAsync(supervisor, s_conversationId, [s_inactive.Value, s_outsider.Value]).ConfigureAwait(true));

        Assert.Equal([s_inactive.Value], await this.AssigneesAsync().ConfigureAwait(true));
        Assert.Empty(_realtime.Conversations);
    }

    private static RequestContext Supervisor() => Ctx(s_admin, Permissions.OmnichannelConversationAssign);

    private async Task<OmnichannelServices> CreateWithAssigneesAsync(params MemberId[] assignees)
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_invited, MemberStatus.Invited).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_inactiveToo, MemberStatus.Disabled).ConfigureAwait(false);
        _store.SeedConversation(this.Conversation(s_organizationA, s_conversationId, s_accountId, [.. assignees.Select(static a => a.Value)]), "Khách A");
        return service;
    }

    private async Task<IReadOnlyList<Guid>> AssigneesAsync()
        => (await _store.GetConversationAsync(s_organizationA, s_conversationId).ConfigureAwait(false))!.AssigneeMemberIds;

    private static readonly Guid s_otherAccountId = Guid.Parse("01930000-0000-7000-8000-00000000c202");
    private static readonly Guid s_otherAccountConversationId = Guid.Parse("01930000-0000-7000-8000-00000000c302");

    private static RequestContext ManagerCtx(MemberId member)
        => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    private async Task<OmnichannelServices> CreateWithManagerAsync(MemberId? manager)
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(false);
        _store.SeedAccount(this.Account(s_organizationA, s_accountId, "Shop A") with { ManagerMemberId = manager });
        _store.SeedAccount(this.Account(s_organizationA, s_otherAccountId, "Shop A2"));
        _store.SeedConversation(this.Conversation(s_organizationA, s_otherAccountConversationId, s_otherAccountId, []), "Khách A2");
        return service;
    }

    [Fact]
    public async Task SetAssignees_ManagerOfTheConversationsAccount_WithoutAssign_ReplacesAssignees()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);

        OpStatus status = await service.Assignment.SetAssigneesAsync(ManagerCtx(s_otherAgent), s_conversationId, [s_admin.Value]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        ConversationRecord? stored = await _store.GetConversationAsync(s_organizationA, s_conversationId).ConfigureAwait(true);
        Assert.Equal([s_admin.Value], stored!.AssigneeMemberIds);
        _ = Assert.Single(_realtime.Conversations);
    }

    [Fact]
    public async Task SetAssignees_PassesTheCallerAsTheActingMember()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.Assignment.SetAssigneesAsync(ManagerCtx(s_otherAgent), s_conversationId, [s_admin.Value]).ConfigureAwait(true));

        Assert.Equal(s_otherAgent, _store.LastAssigningMemberId);
    }

    [Fact]
    public async Task SetAssignees_ManagerOfAnotherAccount_ReturnsForbidden()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);

        OpStatus status = await service.Assignment.SetAssigneesAsync(ManagerCtx(s_otherAgent), s_otherAccountConversationId, [s_admin.Value]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(_realtime.Conversations);
    }

    [Fact]
    public async Task SetAssignees_AgentWhoIsNotManager_ReturnsForbidden()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);

        OpStatus status = await service.Assignment.SetAssigneesAsync(ManagerCtx(s_agent), s_conversationId, [s_admin.Value]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    [Fact]
    public async Task SetAssignees_UnknownConversationByNonAssigner_ReturnsForbiddenNotNotFound()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);

        OpStatus status = await service.Assignment.SetAssigneesAsync(ManagerCtx(s_agent), Guid.CreateVersion7(), [s_admin.Value]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    [Fact]
    public async Task SetAssignees_ManagerWithoutConversationRead_ReturnsForbidden()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);

        OpStatus status = await service
            .Assignment.SetAssigneesAsync(Ctx(s_otherAgent, Permissions.OmnichannelConversationHandle), s_conversationId, [s_admin.Value])
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    [Fact]
    public async Task SetAssignees_ManagerNoLongerActive_ReturnsUnauthorized()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_inactive).ConfigureAwait(true);

        OpStatus status = await service.Assignment.SetAssigneesAsync(ManagerCtx(s_inactive), s_conversationId, [s_admin.Value]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, status);
    }

    [Fact]
    public async Task SetAssignees_AfterManagerCleared_ReturnsForbidden()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.Assignment.SetAssigneesAsync(ManagerCtx(s_otherAgent), s_conversationId, [s_admin.Value]).ConfigureAwait(true));

        _ = await _store
            .SetChannelAccountManagerAsync(s_organizationA, s_accountId, null, s_admin, _time.GetUtcNow())
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, await service.Assignment.SetAssigneesAsync(ManagerCtx(s_otherAgent), s_conversationId, [s_agent.Value]).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetAssignees_ManagerStillCannotAssignInactiveOrForeignMembers()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);
        RequestContext manager = ManagerCtx(s_otherAgent);

        Assert.Equal(OpStatus.Invalid, await service.Assignment.SetAssigneesAsync(manager, s_conversationId, [s_inactive.Value]).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.Assignment.SetAssigneesAsync(manager, s_conversationId, [s_outsider.Value]).ConfigureAwait(true));
    }

    [Fact]
    public async Task StartQrLogin_AccountManagerWithoutManage_ReturnsForbidden()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);

        StartQrLoginResult result = await service.Accounts.StartQrLoginAsync(ManagerCtx(s_otherAgent), ChannelKind.ZaloPersonal, s_accountId, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task ListChannelAccounts_AccountManagerWithoutManage_StillRedactsStateReason()
    {
        OmnichannelServices service = await this.CreateWithManagerAsync(s_otherAgent).ConfigureAwait(true);
        _store.SeedAccount(this.Account(s_organizationA, s_accountId, "Shop A") with
        {
            ManagerMemberId = s_otherAgent,
            State = ChannelAccountState.NeedsRelogin,
            StateReason = "session_expired",
            LastConnectedAt = _time.GetUtcNow(),
        });

        ListChannelAccountsResult result = await service.Accounts.ListChannelAccountsAsync(ManagerCtx(s_otherAgent)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ChannelAccountRecord account = result.Accounts.Single(a => a.Id == s_accountId);
        Assert.Equal(string.Empty, account.StateReason);
        Assert.Null(account.LastConnectedAt);
        Assert.Equal(s_otherAgent, account.ManagerMemberId);
        Assert.False(result.CallerCanManage);
    }

    [Fact]
    public async Task MarkRead_IsMonotonicAndClampedToHead()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext reader = Ctx(s_agent, Permissions.OmnichannelConversationRead);

        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(reader, s_conversationId, 2).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(reader, s_conversationId, 1).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.MessageActions.MarkReadAsync(reader, s_conversationId, 999).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.MessageActions.MarkReadAsync(reader, s_conversationId, -1).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.MessageActions.MarkReadAsync(reader, s_foreignConversationId, 1).ConfigureAwait(true));

        SyncConversationsResult synced = await service.Sync.SyncConversationsAsync(reader, 10).ConfigureAwait(true);
        ConversationSummary summary = Assert.Single(synced.Conversations);
        Assert.Equal(2, summary.LastReadSeq);
        Assert.Equal(0, summary.UnreadCount);
    }

    private static IEnumerable<long> Seqs(IReadOnlyList<ChannelMessageRecord> messages)
    {
        for (int i = 0; i < messages.Count; i++)
        {
            yield return messages[i].Seq;
        }
    }

    private static RequestContext Ctx(MemberId member, params string[] permissions)
    {
        OrganizationId organization = member == s_outsider ? s_organizationB : s_organizationA;
        return new RequestContext
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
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
    }

    [Fact]
    public async Task SendReply_OmniMediaReferencedOnlyByAHiddenConversation_AssignedOnly_IsInvalidWithoutSideEffects()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        await this.RestrictVisibilityAsync(s_accountId).ConfigureAwait(true);
        Guid hidden = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(s_organizationA, hidden, s_accountId, [s_otherAgent.Value]), "Khách ẩn");
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.OmniMedia, "image/png");
        _ = _store.SeedInboundMessage(s_organizationA, hidden, "photo", _time.GetUtcNow(), media.Value);
        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationRead);

        AppendMessageResult denied = await service
            .Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), string.Empty, media.Value, Guid.Empty, []))
            .ConfigureAwait(true);
        AppendMessageResult unknown = await service
            .Outbound.SendChannelMessageAsync(agent, new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), string.Empty, Guid.CreateVersion7(), Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, denied.Status);
        Assert.Equal(Guid.Empty, denied.MessageId);
        Assert.Equal(unknown.Status, denied.Status);
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task SendReply_OmniMediaReferencedByAVisibleConversation_AssignedOnly_IsAccepted()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        await this.RestrictVisibilityAsync(s_accountId).ConfigureAwait(true);
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.OmniMedia, "image/png");
        _ = _store.SeedInboundMessage(s_organizationA, s_conversationId, "photo", _time.GetUtcNow(), media.Value);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(
                Ctx(s_agent, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationRead),
                new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), string.Empty, media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendReply_OmniMediaReferencedOnlyByAHiddenConversation_WithAssignPermission_IsAccepted()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        await this.RestrictVisibilityAsync(s_accountId).ConfigureAwait(true);
        Guid hidden = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(s_organizationA, hidden, s_accountId, [s_otherAgent.Value]), "Khách ẩn");
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.OmniMedia, "image/png");
        _ = _store.SeedInboundMessage(s_organizationA, hidden, "photo", _time.GetUtcNow(), media.Value);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(
                Ctx(s_admin, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign),
                new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), string.Empty, media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
    }

    [Fact]
    public async Task SendReply_OmniMediaReferencedOnlyByAHiddenConversation_AccountManagerWithoutAssign_IsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Guid accountB = Guid.CreateVersion7();
        _store.SeedAccount(this.Account(s_organizationA, accountB, "Shop A2") with { ManagerMemberId = s_otherAgent });
        Guid managed = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(s_organizationA, managed, accountB, [s_otherAgent.Value]), "Khách B2");
        await this.RestrictVisibilityAsync(s_accountId).ConfigureAwait(true);
        await this.RestrictVisibilityAsync(accountB).ConfigureAwait(true);
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.OmniMedia, "image/png");
        _ = _store.SeedInboundMessage(s_organizationA, s_conversationId, "photo", _time.GetUtcNow(), media.Value);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(
                Ctx(s_otherAgent, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationRead),
                new SendChannelMessageCommand(managed, Guid.CreateVersion7(), string.Empty, media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendReply_UnreferencedOmniMedia_IsInvalid_EvenForTheAssigner()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.OmniMedia, "image/png");

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(
                Ctx(s_admin, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign),
                new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), string.Empty, media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendReply_OmniMediaWithoutReadPermission_IsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        StorageObjectId media = this.SeedMedia(s_organizationA, StorageObjectPurpose.OmniMedia, "image/png");
        _ = _store.SeedInboundMessage(s_organizationA, s_conversationId, "photo", _time.GetUtcNow(), media.Value);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(
                Ctx(s_agent, Permissions.OmnichannelConversationHandle),
                new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), string.Empty, media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendReply_OmniMediaOfAnotherOrganization_IsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        StorageObjectId media = this.SeedMedia(s_organizationB, StorageObjectPurpose.OmniMedia, "image/png");
        _ = _store.SeedInboundMessage(s_organizationB, s_foreignConversationId, "photo", _time.GetUtcNow(), media.Value);

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(
                Ctx(s_agent, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign),
                new SendChannelMessageCommand(s_conversationId, Guid.CreateVersion7(), string.Empty, media.Value, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SendReply_AssignedOnly_ConversationOfSomeoneElse_IsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        await this.RestrictVisibilityAsync(s_accountId).ConfigureAwait(true);
        Guid others = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(s_organizationA, others, s_accountId, [s_otherAgent.Value]), "Khách khác");

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Ctx(s_agent, Permissions.OmnichannelConversationHandle), new SendChannelMessageCommand(others, Guid.CreateVersion7(), "hi", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(_store.OutboundJobs);
    }

    [Fact]
    public async Task SyncConversation_AssignedOnly_ConversationOfSomeoneElse_IsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        await this.RestrictVisibilityAsync(s_accountId).ConfigureAwait(true);
        Guid others = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(s_organizationA, others, s_accountId, [s_otherAgent.Value]), "Khách khác");

        SyncConversationResult result = await service
            .Sync.SyncConversationAsync(Ctx(s_agent, Permissions.OmnichannelConversationRead), others, 0, 10)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task EveryConversationPath_RefusesAHiddenConversation_AndAnotherOrganization()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Guid others = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(s_organizationA, others, s_accountId, [s_otherAgent.Value]), "Khách khác");
        _ = _store.SeedInboundMessage(s_organizationA, others, "hidden", _time.GetUtcNow());
        Guid message = (await _store.GetMessageBySeqAsync(s_organizationA, others, 1).ConfigureAwait(true))!.Id;
        string[] handle = [Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelNoteWrite];
        RequestContext agent = Ctx(s_agent, handle);

        // An account without a settings row shows every conversation to every agent.
        Assert.Equal(OpStatus.Ok, (await service.Sync.SyncConversationAsync(agent, others, 0, 10).ConfigureAwait(true)).Status);

        await this.RestrictVisibilityAsync(s_accountId).ConfigureAwait(true);

        Assert.All(await this.StatusesAsync(service, agent, others, message).ConfigureAwait(true), static status => Assert.Equal(OpStatus.NotFound, status));
        Assert.All(
            await this.StatusesAsync(service, Ctx(s_outsider, [.. handle, Permissions.OmnichannelConversationAssign]), others, message).ConfigureAwait(true),
            static status => Assert.Equal(OpStatus.NotFound, status));
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_store.Commands);

        // The same calls reach the conversation for a caller who may see it.
        Assert.All(
            await this.StatusesAsync(service, Ctx(s_admin, [.. handle, Permissions.OmnichannelConversationAssign]), others, message).ConfigureAwait(true),
            static status => Assert.NotEqual(OpStatus.NotFound, status));
    }

    private async Task<OpStatus[]> StatusesAsync(OmnichannelServices service, RequestContext context, Guid conversationId, Guid messageId)
        =>
        [
            (await service.Sync.SyncConversationAsync(context, conversationId, 0, 10).ConfigureAwait(false)).Status,
            (await service.Sync.GetGroupParticipantsAsync(context, conversationId).ConfigureAwait(false)).Status,
            (await service.History.LoadOlderAsync(context, conversationId, long.MaxValue, 10, default).ConfigureAwait(false)).Status,
            await service.MessageActions.SetChannelMessageReactionAsync(context, conversationId, messageId, Reaction.Like).ConfigureAwait(false),
            await service.MessageActions.RecallMessageAsync(context, conversationId, messageId).ConfigureAwait(false),
            await service.MessageActions.MarkReadAsync(context, conversationId, 1).ConfigureAwait(false),
            (await service.Outbound.SendChannelMessageAsync(context, new SendChannelMessageCommand(conversationId, Guid.CreateVersion7(), "hi", Guid.Empty, Guid.Empty, [])).ConfigureAwait(false)).Status,
            (await service.Outbound.AddInternalNoteAsync(context, conversationId, Guid.CreateVersion7(), "note").ConfigureAwait(false)).Status,
        ];

    [Theory]
    [InlineData(RoutingMode.SelfClaim, true, OpStatus.Ok)]
    [InlineData(RoutingMode.SelfClaim, false, OpStatus.Forbidden)]
    [InlineData(RoutingMode.Manual, true, OpStatus.Forbidden)]
    public async Task SendReply_UnassignedConversation_IsClaimedOnlyWhenTheAccountSaysSo(RoutingMode mode, bool claimsOnReply, OpStatus expected)
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        RoutingSettings settings = RoutingSettings.CreateDefault(s_accountId) with { Mode = mode, AutoAssignFirstReplier = claimsOnReply };
        _ = await _routing.SaveSettingsAsync(s_organizationA, settings, [], false, s_admin).ConfigureAwait(true);
        Guid unassigned = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(s_organizationA, unassigned, s_accountId, []), "Khách mới");

        AppendMessageResult result = await service
            .Outbound.SendChannelMessageAsync(Ctx(s_agent, Permissions.OmnichannelConversationHandle), new SendChannelMessageCommand(unassigned, Guid.CreateVersion7(), "hi", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(expected, result.Status);
    }

    private async Task RestrictVisibilityAsync(Guid accountId)
    {
        RoutingSettings settings = RoutingSettings.CreateDefault(accountId) with { Visibility = VisibilityMode.AssignedOnly };
        _ = await _routing.SaveSettingsAsync(s_organizationA, settings, [], false, s_admin).ConfigureAwait(false);
    }

    private async Task<OmnichannelServices> CreateAsync()
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_organizationA, s_agent, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_otherAgent, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_admin, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_inactive, MemberStatus.Disabled).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationB, s_outsider, MemberStatus.Active).ConfigureAwait(false);

        _store.SeedAccount(this.Account(s_organizationA, s_accountId, "Shop A"));
        _store.SeedAccount(this.Account(s_organizationB, Guid.CreateVersion7(), "Shop B"));
        _store.SeedConversation(this.Conversation(s_organizationA, s_conversationId, s_accountId, [s_agent.Value]), "Khách A");
        _store.SeedConversation(this.Conversation(s_organizationB, s_foreignConversationId, Guid.CreateVersion7(), []), "Khách B");
        _ = _store.SeedInboundMessage(s_organizationA, s_conversationId, "first", _time.GetUtcNow());
        _ = _store.SeedInboundMessage(s_organizationA, s_conversationId, "second", _time.GetUtcNow());

        _service = OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, _routing);
        return _service;
    }

    private Task SeedMemberAsync(OrganizationId organization, MemberId member, MemberStatus status)
        => _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = status,
                CreatedAt = _time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });

    private StorageObjectId SeedRoomlessAttachment(OrganizationId organization, MemberId uploader)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        _store.SeedMediaObject(new StorageObjectRecord
        {
            OrganizationId = organization,
            Id = id,
            UploaderId = uploader,
            RoomId = null,
            Purpose = StorageObjectPurpose.ChatAttachment,
            ObjectKey = StorageDomainPolicy.BuildObjectKey(organization, StorageObjectPurpose.ChatAttachment, id),
            OriginalFileName = "x.png",
            ContentType = "image/png",
            SizeBytes = 7,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
        });
        return id;
    }

    private StorageObjectId SeedMedia(
        OrganizationId organization,
        StorageObjectPurpose purpose,
        string contentType,
        RoomId? room = null,
        StorageObjectStatus status = StorageObjectStatus.Committed)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        _store.SeedMediaObject(new StorageObjectRecord
        {
            OrganizationId = organization,
            Id = id,
            UploaderId = purpose == StorageObjectPurpose.OmniMedia ? default : s_agent,
            RoomId = room,
            Purpose = purpose,
            ObjectKey = StorageDomainPolicy.BuildObjectKey(organization, purpose, id),
            OriginalFileName = "x.bin",
            ContentType = contentType,
            SizeBytes = 7,
            Status = status,
            CreatedAt = _time.GetUtcNow(),
        });
        return id;
    }

    private ChannelAccountRecord Account(OrganizationId organization, Guid id, string name)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = name,
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_admin,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

    private ConversationRecord Conversation(OrganizationId organization, Guid id, Guid accountId, IReadOnlyList<Guid> assignees)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            ChannelAccountId = accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + id.ToString("N"),
            State = ConversationState.Open,
            AssigneeMemberIds = assignees,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };
}
