// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Proxies.C2S;
using Nx.Contracts.Omnichannel.Proxies.S2C;
using Nx.Domain.Identifiers;
using Nx.Handlers.Omnichannel;
using Nx.Host.Composition;
using Nx.Host.Tests.Fixtures;
using Nx.Host.Tests.Realtime;
using Xunit;

namespace Nx.Host.Tests.Configuration;

public sealed class ServerCountryTests
{
    [Theory]
    [InlineData("VN", "VN")]
    [InlineData("us", "US")]
    [InlineData(" Sg ", "SG")]
    public void TwoLetters_AreKeptInUpperCase_AndNothingIsLogged(string raw, string expected)
    {
        CapturingLogger logger = new();

        Assert.Equal(expected, OmnichannelComposition.ResolveServerCountry(raw, logger));
        Assert.Empty(logger.Entries);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("V")]
    [InlineData("VNM")]
    [InlineData("V1")]
    [InlineData("Đ1")]
    public void AnythingElse_IsUnknown_WithOneLogLineWithoutTheValue(string? raw)
    {
        CapturingLogger logger = new();

        Assert.Equal(string.Empty, OmnichannelComposition.ResolveServerCountry(raw, logger));

        string line = Assert.Single(logger.Entries);
        Assert.Contains("NX_SERVER_COUNTRY", line, StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(raw) && raw.Length > 1)
        {
            Assert.DoesNotContain(raw, line, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(OpStatus.Ok, "US")]
    [InlineData(OpStatus.Unauthorized, "")]
    [InlineData(OpStatus.Fault, "")]
    public async Task TheReply_CarriesTheCountry_OnlyWithTheList(OpStatus status, string expected)
    {
        RealtimeTestKit kit = new();
        TestConnection connection = kit.Connect(OrganizationId.NewVersion7(), MemberId.NewVersion7());
        IEgressProxyService service = Substitute.For<IEgressProxyService>();
        _ = service.ListAsync(default!, default).ReturnsForAnyArgs(new ListEgressProxiesResult(status, [], false, "US"));
        EgressProxyHandlers handlers = new(service, kit.Registry);

        string? sent = null;
        IPacketSender sender = Substitute.For<IPacketSender>();
        sender.WhenForAnyArgs(s => _ = s.ReplyAsync(default(ListEgressProxiesReply)!, default).AsTask()).Do(ci => sent = ((ListEgressProxiesReply)ci[0]).ServerCountry);
        using ListEgressProxies request = new();
        IPacketContext<ListEgressProxies> context = Substitute.For<IPacketContext<ListEgressProxies>>();
        _ = context.Sender.Returns(sender);
        _ = context.Connection.Returns(connection.Connection);
        _ = context.CancellationToken.Returns(CancellationToken.None);
        _ = context.Packet.Returns(request);

        await handlers.HandleListEgressProxiesAsync(context).ConfigureAwait(true);

        Assert.Equal(expected, sent);
    }
}
