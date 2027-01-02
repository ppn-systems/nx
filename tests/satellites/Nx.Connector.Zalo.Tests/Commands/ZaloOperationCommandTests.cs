// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Xunit;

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
}
