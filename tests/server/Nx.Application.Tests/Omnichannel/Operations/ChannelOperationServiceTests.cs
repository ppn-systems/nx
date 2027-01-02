// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Omnichannel.Operations;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Operations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Polls;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Operations;

public sealed class ChannelOperationServiceTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly MemberId s_memberA = new(Guid.Parse("01930000-0000-7000-8000-000000000001"));
    private static readonly MemberId s_memberB = new(Guid.Parse("01930000-0000-7000-8000-000000000002"));

    [Fact]
    public async Task GetOperationResult_EnforcesRequesterAndPermission_AndLazyExpiresPendingCommand()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
        InMemoryOmnichannelStore store = new(time);
        InMemoryIdentityStore identity = new();
        await identity.CreateProvisionedMemberAsync(
            s_organizationA,
            new MemberRecord
            {
                OrganizationId = s_organizationA,
                Id = s_memberA,
                DisplayName = "Admin",
                Role = OrganizationRole.Admin,
                Status = MemberStatus.Active,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = s_organizationA,
                Id = Guid.CreateVersion7(),
                ActorMemberId = s_memberA,
                TargetMemberId = s_memberA,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = time.GetUtcNow(),
            });

        Guid zaloAccountId = Guid.CreateVersion7();
        _ = await store.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = s_organizationA,
            Id = zaloAccountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo 1",
            ExternalAccountUid = "zalo-uid-1",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_memberA,
        });

        ChannelOperationService service = new(store, store, store, new CallerAccessGuard(identity, store), time);
        RequestContext ctx = ContextWith(Permissions.OmnichannelChannelAccountManage);

        ChannelOperationOutcome queued = await service.RunAccountOperationAsync(
            ctx,
            new RunAccountOperationInput(zaloAccountId, ChannelAccountOperationKind.FetchAccountInfo, "", "", "", 0, false, Guid.Empty, []));
        Assert.Equal(OpStatus.Ok, queued.Status);
        Assert.NotEqual(Guid.Empty, queued.CommandId);

        ChannelOperationOutcome otherMember = await service.GetOperationResultAsync(
            ContextWith(Permissions.OmnichannelChannelAccountManage, s_memberB),
            queued.CommandId);
        Assert.Equal(OpStatus.NotFound, otherMember.Status);

        ChannelOperationOutcome forbidden = await service.GetOperationResultAsync(
            ContextWith(Permissions.OmnichannelConversationRead),
            queued.CommandId);
        Assert.Equal(OpStatus.Forbidden, forbidden.Status);

        ChannelOperationOutcome pending = await service.GetOperationResultAsync(ctx, queued.CommandId);
        Assert.Equal(OpStatus.Ok, pending.Status);
        Assert.Equal(ChannelOperationState.Pending, pending.State);
        Assert.Equal(zaloAccountId, pending.AccountId);

        time.Advance(TimeSpan.FromMinutes(3));
        ChannelOperationOutcome expired = await service.GetOperationResultAsync(ctx, queued.CommandId);
        Assert.Equal(OpStatus.Ok, expired.Status);
        Assert.Equal(ChannelOperationState.Expired, expired.State);
        Assert.Equal(ConnectorCommandReasons.Expired, expired.FailureReason);

        ConnectorCommandRecord? stored = await store.GetConnectorCommandAsync(s_organizationA, queued.CommandId);
        Assert.NotNull(stored);
        Assert.Equal(ConnectorCommandState.Expired, stored.State);
    }

    [Fact]
    public async Task RunAccountAndWorkspaceOperations_EnforceCapabilitiesAndPermissions()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
        InMemoryOmnichannelStore store = new(time);
        InMemoryIdentityStore identity = new();
        await identity.CreateProvisionedMemberAsync(
            s_organizationA,
            new MemberRecord
            {
                OrganizationId = s_organizationA,
                Id = s_memberA,
                DisplayName = "Agent",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = s_organizationA,
                Id = Guid.CreateVersion7(),
                ActorMemberId = s_memberA,
                TargetMemberId = s_memberA,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = time.GetUtcNow(),
            });

        Guid zaloAccountId = Guid.CreateVersion7();
        _ = await store.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = s_organizationA,
            Id = zaloAccountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo 1",
            ExternalAccountUid = "zalo-uid-1",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_memberA,
        });

        Guid fbAccountId = Guid.CreateVersion7();
        _ = await store.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = s_organizationA,
            Id = fbAccountId,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "FB 1",
            ExternalAccountUid = "123456",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_memberA,
        });

        Guid conversationId = Guid.CreateVersion7();
        store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organizationA,
                Id = conversationId,
                ChannelAccountId = zaloAccountId,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread-1",
                Kind = ChannelConversationKind.Group,
                State = ConversationState.Open,
            },
            "Group 1");

        ChannelOperationService service = new(store, store, store, new CallerAccessGuard(identity, store), time);

        ChannelOperationOutcome fbAcct = await service.RunAccountOperationAsync(
            ContextWith(Permissions.OmnichannelChannelAccountManage),
            new RunAccountOperationInput(fbAccountId, ChannelAccountOperationKind.FetchAccountInfo, "", "", "", 0, false, Guid.Empty, []));
        Assert.Equal(OpStatus.Invalid, fbAcct.Status);

        ChannelOperationOutcome zaloAcct = await service.RunAccountOperationAsync(
            ContextWith(Permissions.OmnichannelChannelAccountManage),
            new RunAccountOperationInput(zaloAccountId, ChannelAccountOperationKind.FetchAccountInfo, "", "", "", 0, false, Guid.Empty, []));
        Assert.Equal(OpStatus.Ok, zaloAcct.Status);
        Assert.Equal(ChannelOperationState.Pending, zaloAcct.State);

        // Mutating workspace op requires OmnichannelConversationHandle; read-only allows OmnichannelConversationRead.
        ChannelOperationOutcome readOnlyMutate = await service.RunWorkspaceOperationAsync(
            ContextWith(Permissions.OmnichannelConversationRead),
            new RunWorkspaceOperationInput(conversationId, Guid.Empty, Guid.Empty, ChannelWorkspaceOperationKind.ChangeGroupName, "", "", "New Name", 0, 0, false, Guid.Empty, []));
        Assert.Equal(OpStatus.Forbidden, readOnlyMutate.Status);

        ChannelOperationOutcome readOnlyList = await service.RunWorkspaceOperationAsync(
            ContextWith(Permissions.OmnichannelConversationRead),
            new RunWorkspaceOperationInput(conversationId, Guid.Empty, Guid.Empty, ChannelWorkspaceOperationKind.GetGroupInfo, "", "", "", 0, 0, false, Guid.Empty, []));
        Assert.Equal(OpStatus.Ok, readOnlyList.Status);

        OpStatus typing = await service.SendConversationTypingAsync(ContextWith(Permissions.OmnichannelConversationHandle), conversationId, true);
        Assert.Equal(OpStatus.Ok, typing);

        Guid pollMessageId = Guid.CreateVersion7();
        _ = store.SeedMessage(
            new ChannelMessageRecord
            {
                OrganizationId = s_organizationA,
                Id = pollMessageId,
                ConversationId = conversationId,
                Direction = MessageDirection.Inbound,
                Body = "Poll?",
                CreatedAt = time.GetUtcNow(),
                ProviderMessageId = "msg-poll-1",
                Poll = new ChannelPollRecord
                {
                    ProviderPollId = 987654321L,
                },
            });

        ChannelOperationOutcome sharePoll = await service.RunWorkspaceOperationAsync(
            ContextWith(Permissions.OmnichannelConversationHandle),
            new RunWorkspaceOperationInput(conversationId, Guid.Empty, pollMessageId, ChannelWorkspaceOperationKind.SharePoll, "", "", "", 0, 0, false, Guid.Empty, []));
        Assert.Equal(OpStatus.Ok, sharePoll.Status);
        ConnectorCommandRecord? shareCmd = await store.GetConnectorCommandAsync(s_organizationA, sharePoll.CommandId);
        Assert.NotNull(shareCmd);
        ChannelWorkspaceCommandRequest? sharePayload = JsonSerializer.Deserialize(shareCmd.PayloadJson, ConnectorCommandJsonContext.Default.ChannelWorkspaceCommandRequest);
        Assert.NotNull(sharePayload);
        Assert.Equal(987654321L, sharePayload.NumberValue);
    }

    private static RequestContext ContextWith(string permission, MemberId? memberId = null)
        => new()
        {
            OrganizationId = s_organizationA,
            MemberId = memberId ?? s_memberA,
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
                    Permissions = [permission],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };
}
