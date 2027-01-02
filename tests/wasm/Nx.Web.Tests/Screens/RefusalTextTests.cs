// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Routing;
using Nx.Web.Tests.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.AuditLog;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Nx.Web.ViewModels.Screens.Organization;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.Screens;

/// <summary>
/// A rejection means the server answered and said no: every screen gives the text of its status. Only a request that
/// got no answer gives the network text.
/// </summary>
public sealed class RefusalTextTests
{
    public static TheoryData<ProtocolReason, string> Refusals => new()
    {
        { ProtocolReason.FORBIDDEN, "Error_Forbidden" },
        { ProtocolReason.UNAUTHORIZED, "Error_Forbidden" },
        { ProtocolReason.UNAUTHENTICATED, "Error_Unauthorized" },
        { ProtocolReason.RATE_LIMITED, "Error_RateLimited" },
        { ProtocolReason.SERVICE_UNAVAILABLE, "Error_Unavailable" },
    };

    // ScreenErrors maps a reason once; every row of it is proved on the command and the list load above. A screen with its
    // own branch for a forbidden answer is asked about that one and another.

    private static RequestRejectedException Refusal(ProtocolReason reason)
        => new(reason, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0);

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task Command_Refused_ShowsTheStatusText(ProtocolReason reason, string expected)
    {
        string? error = null;

        bool ok = await new ScreenCommand().RunAsync(() => throw Refusal(reason), k => error = k, CancellationToken.None);

        Assert.False(ok);
        Assert.Equal(expected, error);
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task ListLoad_Refused_ShowsTheStatusText(ProtocolReason reason, string expected)
    {
        string? error = null;

        await new LoadSequence().RunAsync(_ => { }, k => error = k, _ => throw Refusal(reason), CancellationToken.None);

        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(System.IO.IOException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task Command_NotAnswered_ShowsTheNetworkText(Type type)
    {
        Exception failure = (Exception)Activator.CreateInstance(type!)!;
        string? error = null;

        _ = await new ScreenCommand().RunAsync(() => Task.FromException<OpStatus>(failure), k => error = k, CancellationToken.None);

        Assert.Equal(ScreenErrors.Network, error);
    }

    [Fact]
    public async Task Command_CancelledByTheCaller_ShowsNothing()
    {
        string? error = null;
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => new ScreenCommand()
            .RunAsync(() => throw new OperationCanceledException(cts.Token), k => error = k, cts.Token));

        Assert.Null(error);
    }

    [Theory]
    [InlineData(ProtocolReason.FORBIDDEN, "Error_Forbidden")]
    [InlineData(ProtocolReason.RATE_LIMITED, "Error_RateLimited")]
    public async Task AuditLog_Refused_ShowsTheStatusText(ProtocolReason reason, string expected)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.Compliance.ReadAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(reason));
        AuditLogScreen screen = new(() => client.Compliance, () => client.Members, static _ => true, new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 8, 0, 0, TimeSpan.Zero)), TimeZoneInfo.Utc);

        await screen.ShowAsync("audit");

        Assert.Equal(expected, screen.ErrorKey);
    }

    [Theory]
    [InlineData(ProtocolReason.FORBIDDEN, "Error_Forbidden")]
    [InlineData(ProtocolReason.RATE_LIMITED, "Error_RateLimited")]
    public async Task GroupSenderAccounts_Refused_ShowsTheStatusText(ProtocolReason reason, string expected)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(reason));
        using DataRequestsScreen screen = new(() => client.Compliance, () => client.Members, () => client.ChannelAccounts, static _ => true, new FakeTimeProvider());

        await screen.OpenGroupSenderAsync();

        Assert.Equal(expected, screen.GroupSender.ErrorKey);
    }

    [Theory]
    [InlineData(ProtocolReason.FORBIDDEN, "Error_Forbidden")]
    [InlineData(ProtocolReason.RATE_LIMITED, "Error_RateLimited")]
    public async Task Routing_Refused_ShowsTheStatusText(ProtocolReason reason, string expected)
    {
        IRoutingSocketClient omni = Substitute.For<IRoutingSocketClient>();
        _ = omni.GetRoutingSettingsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(reason));
        using RoutingScreen screen = new(() => omni, () => null, Guid.CreateVersion7());

        await screen.LoadAsync();

        Assert.Equal(expected, screen.ErrorKey);
    }

    [Theory]
    [InlineData(ProtocolReason.FORBIDDEN, true, null)] // Disables the add control, as a failed status does.
    [InlineData(ProtocolReason.RATE_LIMITED, false, "Error_RateLimited")]
    public async Task Routing_MemberListRefused_DisablesTheAddControlOrShowsTheStatusText(ProtocolReason reason, bool unavailable, string? expected)
    {
        IRoutingSocketClient omni = Substitute.For<IRoutingSocketClient>();
        _ = omni.GetRoutingSettingsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GetRoutingSettingsOutcome(OpStatus.Ok, new RoutingSettingsSnapshot())));
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        _ = identity.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(reason));
        using RoutingScreen screen = new(() => omni, () => identity, Guid.CreateVersion7());

        await screen.LoadAsync();

        Assert.Equal(unavailable, screen.MembersUnavailable);
        Assert.Equal(expected, screen.ErrorKey);
    }

    [Fact]
    public async Task Members_AdminListRefused_FallsBackToTheDirectory()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(ProtocolReason.FORBIDDEN));
        IReadOnlyList<OrganizationMemberSnapshot> directory = [new(Guid.CreateVersion7(), "An", "an@example.test")];
        FakeMemberDirectory.Serve(client.Members, directory);
        _ = client.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(ProtocolReason.FORBIDDEN));
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true);

        await screen.LoadAsync();

        Assert.False(screen.IsAdminList);
        _ = Assert.Single(screen.Visible);
        Assert.Null(screen.ListErrorKey);
    }

    [Theory]
    [InlineData(ProtocolReason.RATE_LIMITED, "Error_RateLimited")]
    [InlineData(ProtocolReason.SERVICE_UNAVAILABLE, "Error_Unavailable")]
    public async Task Members_AdminListRefusedForNow_ShowsTheStatusText(ProtocolReason reason, string expected)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(reason));
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true);

        await screen.LoadAsync();

        Assert.Equal(expected, screen.ListErrorKey);
    }

    [Theory]
    [InlineData(ProtocolReason.RATE_LIMITED, "Error_RateLimited")]
    [InlineData(ProtocolReason.SERVICE_UNAVAILABLE, "Error_Unavailable")]
    public async Task Members_RoleListRefusedForNow_ShowsTheStatusText(ProtocolReason reason, string expected)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)[])));
        _ = client.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(reason));
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true);

        await screen.LoadAsync();

        Assert.Equal(expected, screen.ListErrorKey);
    }

    [Theory]
    [InlineData(OpStatus.RateLimited, OpStatus.Ok, "Error_RateLimited")]
    [InlineData(OpStatus.Ok, OpStatus.Unavailable, "Error_Unavailable")]
    [InlineData(OpStatus.Ok, OpStatus.Forbidden, null)]
    public async Task Members_FailedStatus_IsSilentOnlyWhenForbidden(OpStatus admin, OpStatus roles, string? expected)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((admin, (IReadOnlyList<AdminMemberSnapshot>)[])));
        _ = client.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((roles, Array.Empty<OrganizationRoleDefinitionWire>())));
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true);

        await screen.LoadAsync();

        Assert.Equal(expected, screen.ListErrorKey);
    }

    [Theory]
    [InlineData(ProtocolReason.FORBIDDEN, null)]
    [InlineData(ProtocolReason.RATE_LIMITED, "Error_RateLimited")]
    public async Task DataRequests_NameLookupRefused_IsSilentOnlyWhenForbidden(ProtocolReason reason, string? expected)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<DataSubjectRequestSnapshot> page =
        [
            new(Guid.CreateVersion7(), DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, Guid.CreateVersion7(), 1, 2, 3, 0, false),
        ];
        _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, page)));
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(reason));
        using DataRequestsScreen screen = new(() => client.Compliance, () => client.Members, () => client.ChannelAccounts, static _ => true, new FakeTimeProvider());

        await screen.LoadAsync();

        _ = Assert.Single(screen.Items);
        Assert.Equal(expected, screen.ErrorKey);
    }

    [Theory]
    [InlineData(ProtocolReason.FORBIDDEN, "Error_Forbidden")]
    [InlineData(ProtocolReason.RATE_LIMITED, "Error_RateLimited")]
    public async Task ChannelAccounts_Refused_ShowsTheStatusTextAndForbiddenState(ProtocolReason reason, string expected)
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts();
        _ = client.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(reason));
        using ChannelAccountsScreen screen = new(() => client, static _ => true, new FakeTimeProvider());

        await screen.SyncAsync();

        Assert.Equal(expected, screen.ErrorKey);
        Assert.Equal(expected == "Error_Forbidden", screen.IsForbidden);
    }

    [Fact]
    public async Task AccessToken_Refused_ShowsTheStatusText()
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts();
        _ = client.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(Refusal(ProtocolReason.RATE_LIMITED));
        using AccessTokenConnectFlow flow = new(() => client, static () => Task.CompletedTask);
        flow.OpenNew(ChannelKind.FacebookPage);

        bool ok = await flow.SubmitAsync("123456789", "Page A", "synthetic-token-1");

        Assert.False(ok);
        Assert.Equal("Error_RateLimited", flow.ErrorKey);
    }

    [Fact]
    public async Task QrLogin_Refused_ShowsTheStatusText()
    {
        IChannelAccountSocketClient client = Substitute.For<IChannelAccountSocketClient>();
        _ = client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(ProtocolReason.RATE_LIMITED));
        _ = client.ListEgressProxiesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListEgressProxiesOutcome(OpStatus.Ok, [], true)));
        using QrLoginFlow flow = new(() => client, new FakeTimeProvider(), static () => Task.CompletedTask);
        flow.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        flow.Acknowledged = true;

        await flow.StartAsync();

        Assert.Equal(QrLoginPhase.Failed, flow.Phase);
        Assert.Equal("Error_RateLimited", flow.ErrorKey);
    }
}
