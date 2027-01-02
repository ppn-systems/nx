// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Commands.Account;
using Nx.Connector.Zalo.Commands.Groups;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests.Commands;

public sealed class ZaloOperationCommandTests
{
    [Fact]
    public void MaskPhone_And_ThreadTypeOf_FormatExpectedValues()
    {
        Assert.Equal(string.Empty, ZaloOperationCommandSupport.MaskPhone(null));
        Assert.Equal("***", ZaloOperationCommandSupport.MaskPhone("12"));
        Assert.Equal("***5678", ZaloOperationCommandSupport.MaskPhone("+84901235678"));
        Assert.Equal(global::Zalo.Net.Contracts.ZaloThreadType.Group, ZaloOperationCommandSupport.ThreadTypeOf(true));
        Assert.Equal(global::Zalo.Net.Contracts.ZaloThreadType.User, ZaloOperationCommandSupport.ThreadTypeOf(false));
    }

    [Fact]
    public async Task AccountControlHandler_FailsCleanly_WhenAccountIsNotActive()
    {
        OrganizationId organizationId = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
        Guid accountId = Guid.CreateVersion7();
        Guid commandId = Guid.CreateVersion7();

        IChannelAccountStore accounts = Substitute.For<IChannelAccountStore>();
        _ = accounts.GetChannelAccountAsync(organizationId, accountId, Arg.Any<CancellationToken>())
            .Returns(new ChannelAccountRecord
            {
                OrganizationId = organizationId,
                Id = accountId,
                Kind = ChannelKind.ZaloPersonal,
                DisplayName = "Zalo",
                ExternalAccountUid = "uid-1",
                State = ChannelAccountState.NeedsRelogin,
                CreatedByMemberId = new MemberId(Guid.CreateVersion7()),
            });

        IConnectorCommandStore commands = Substitute.For<IConnectorCommandStore>();
        IZaloSessionProvider sessions = Substitute.For<IZaloSessionProvider>();
        FakeTimeProvider time = new();
        ZaloOperationCommandSupport support = new(accounts, commands, sessions, null, null, time, TimeSpan.FromSeconds(5), NullLogger.Instance);
        ZaloAccountControlCommandHandler handler = new(Substitute.For<IZaloAccountControlApi>(), support);

        ConnectorCommandRecord record = new()
        {
            OrganizationId = organizationId,
            Id = commandId,
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = accountId,
            Kind = ConnectorCommandKind.RunAccountOperation,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = new MemberId(Guid.CreateVersion7()),
            PayloadJson = "{\"operation\":1}",
            ExpiresAt = time.GetUtcNow().AddMinutes(1),
        };

        await handler.RunAsync(record, CancellationToken.None);

        await commands.Received(1).UpdateConnectorCommandAsync(
            organizationId,
            commandId,
            ConnectorCommandState.Failed,
            Arg.Is<string>(s => s.Contains(ConnectorCommandReasons.AccountNotActive, StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GroupManagementHandler_PacksSettingsRoleSortsRoster_AndResolvesPendingNames()
    {
        OrganizationId organizationId = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
        Guid accountId = Guid.CreateVersion7();
        Guid commandId = Guid.CreateVersion7();

        IChannelAccountStore accounts = Substitute.For<IChannelAccountStore>();
        IConnectorCommandStore commands = Substitute.For<IConnectorCommandStore>();
        IZaloSessionProvider sessions = Substitute.For<IZaloSessionProvider>();
        FakeTimeProvider time = new();
        ZaloOperationCommandSupport support = new(accounts, commands, sessions, null, null, time, TimeSpan.FromSeconds(5), NullLogger.Instance);

        IZaloGroupManagementApi groupApi = Substitute.For<IZaloGroupManagementApi>();
        IZaloDirectoryAndVoipApi directoryApi = Substitute.For<IZaloDirectoryAndVoipApi>();
        ZaloGroupManagementCommandHandler handler = new(groupApi, support, directoryApi);

        ZaloSession session = new(
            new ZaloSessionMaterial("{}", "secret-1", "imei-1", "uid-deputy", "ua-1", "VI"),
            "0",
            [],
            new Dictionary<string, string[]>(),
            0,
            null);
        ConnectorCommandRecord record = new()
        {
            OrganizationId = organizationId,
            Id = commandId,
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = accountId,
            Kind = ConnectorCommandKind.RunWorkspaceOperation,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = new MemberId(Guid.CreateVersion7()),
            PayloadJson = "{}",
            ExpiresAt = time.GetUtcNow().AddMinutes(1),
        };

        _ = groupApi.GetGroupInfoAsync(session, "grp-1", Arg.Any<CancellationToken>())
            .Returns(new ZaloGroupDetail(
                "grp-1",
                "Nhóm Test",
                "Mô tả",
                string.Empty,
                12,
                "uid-owner",
                ["uid-deputy"],
                [],
                "global-1",
                new ZaloGroupSettingsOptions(true, false, true, false, true, false, false, true, false),
                true));

        ChannelOperationCommandResult infoResult = await handler.ExecuteAsync(
            record,
            session,
            ChannelWorkspaceOperationKind.GetGroupInfo,
            new ChannelWorkspaceCommandRequest((int)ChannelWorkspaceOperationKind.GetGroupInfo, "grp-1", true),
            CancellationToken.None);

        Assert.Equal(ConnectorCommandStatuses.Completed, infoResult.Status);
        Assert.Equal(1 | 4 | 16 | 128, infoResult.NumberResult);
        ChannelOperationItemPayload infoItem = Assert.Single(infoResult.Items!);
        Assert.Equal("Deputy", infoItem.Badge);
        Assert.Equal(12, infoItem.Count);

        _ = groupApi.GetGroupMembersAsync(session, "grp-1", Arg.Any<CancellationToken>())
            .Returns(
            [
                new ZaloGroupMember("uid-member", "Bình", "Bình", string.Empty, ZaloGroupMemberRole.Member),
                new ZaloGroupMember("uid-deputy", "An Phó", "An", string.Empty, ZaloGroupMemberRole.Deputy),
                new ZaloGroupMember("uid-owner", "Chủ Nhóm", "Chủ", string.Empty, ZaloGroupMemberRole.Owner),
            ]);

        ChannelOperationCommandResult rosterResult = await handler.ExecuteAsync(
            record,
            session,
            ChannelWorkspaceOperationKind.ListGroupMembers,
            new ChannelWorkspaceCommandRequest((int)ChannelWorkspaceOperationKind.ListGroupMembers, "grp-1", true),
            CancellationToken.None);

        Assert.NotNull(rosterResult.Items);
        Assert.Equal(["uid-owner", "uid-deputy", "uid-member"], [rosterResult.Items[0].Id, rosterResult.Items[1].Id, rosterResult.Items[2].Id]);
        Assert.True(rosterResult.Items[1].Enabled);

        _ = groupApi.GetPendingGroupMembersAsync(session, "grp-1", Arg.Any<CancellationToken>())
            .Returns(["uid-p1", "uid-p2"]);
        _ = directoryApi.GetMiniProfilesAsync(session, Arg.Any<string[]>(), Arg.Any<CancellationToken>())
            .Returns([new ZaloUserProfile("uid-p1", "Người Chờ 1", string.Empty)]);

        ChannelOperationCommandResult pendingResult = await handler.ExecuteAsync(
            record,
            session,
            ChannelWorkspaceOperationKind.ListPendingGroupMembers,
            new ChannelWorkspaceCommandRequest((int)ChannelWorkspaceOperationKind.ListPendingGroupMembers, "grp-1", true),
            CancellationToken.None);

        Assert.Equal(["Người Chờ 1", "uid-p2"], [pendingResult.Items![0].Title, pendingResult.Items[1].Title]);
    }
}
