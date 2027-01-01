// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Xunit;

namespace Nx.Web.Tests.Omnichannel.Linking;

public sealed class ChannelLinkingSelectionTests
{
    private const ChannelKind Undefined = (ChannelKind)99;

    private static ChannelAccountSnapshot Row(ChannelKind kind, ChannelAccountState state)
        => ChannelTestSupport.Account("A", state, kind: kind);

    [Fact]
    public void PresentationTable_EveryDefinedKind_HasItsOwnRow()
    {
        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            Assert.Equal(kind, ChannelPresentationTable.For(kind).Kind);
        }
    }

    [Fact]
    public void QrKind_SelectsQrFlow()
    {
        foreach (ChannelAccountState state in Enum.GetValues<ChannelAccountState>())
        {
            ChannelAccountSnapshot row = Row(ChannelKind.ZaloPersonal, state);
            bool needsLogin = state is ChannelAccountState.NeedsRelogin or ChannelAccountState.Disabled;

            Assert.Equal(AccountLinking.QrLogin, ChannelAccountsScreen.LinkingOf(row));
            Assert.Equal(needsLogin, ChannelAccountsScreen.CanRelogin(row));
            Assert.Equal(state == ChannelAccountState.Degraded, ChannelAccountsScreen.CanReconnect(row));
            Assert.False(ChannelAccountsScreen.CanUpdateToken(row));
            Assert.False(ChannelAccountsScreen.ShowsTokenRejectedHint(row));
            Assert.Null(ChannelAccountsScreen.DisconnectNoteKey(row));
        }
    }

    [Fact]
    public void AccessTokenKind_SelectsPageTokenFlow()
    {
        foreach (ChannelAccountState state in Enum.GetValues<ChannelAccountState>())
        {
            ChannelAccountSnapshot row = Row(ChannelKind.FacebookPage, state);

            Assert.Equal(AccountLinking.AccessToken, ChannelAccountsScreen.LinkingOf(row));
            Assert.True(ChannelAccountsScreen.CanUpdateToken(row));
            Assert.False(ChannelAccountsScreen.CanRelogin(row));
            Assert.False(ChannelAccountsScreen.CanReconnect(row));
            Assert.Equal(state == ChannelAccountState.NeedsRelogin, ChannelAccountsScreen.ShowsTokenRejectedHint(row));
            Assert.Equal("Channels_Fb_Disconnect_Note", ChannelAccountsScreen.DisconnectNoteKey(row));
        }
    }

    [Fact]
    public void UndefinedKind_OffersNoLinkingAction()
    {
        foreach (ChannelAccountState state in Enum.GetValues<ChannelAccountState>())
        {
            ChannelAccountSnapshot row = Row(Undefined, state);

            Assert.Equal(AccountLinking.None, ChannelAccountsScreen.LinkingOf(row));
            Assert.False(ChannelAccountsScreen.CanRelogin(row));
            Assert.False(ChannelAccountsScreen.CanReconnect(row));
            Assert.False(ChannelAccountsScreen.CanUpdateToken(row));
            Assert.False(ChannelAccountsScreen.ShowsTokenRejectedHint(row));
            Assert.Null(ChannelAccountsScreen.DisconnectNoteKey(row));
        }

        Assert.True(ChannelAccountsScreen.CanDisconnect(Row(Undefined, ChannelAccountState.Active)));
        Assert.False(ChannelAccountsScreen.CanDisconnect(Row(Undefined, ChannelAccountState.Disabled)));
    }

    [Fact]
    public void AccessTokenConnectFlow_OpenUpdate_IgnoresAnUndefinedKindAndAZaloRow()
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts();
        _ = client.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        using AccessTokenConnectFlow flow = new(() => client, () => Task.CompletedTask);

        flow.OpenUpdate(Row(ChannelKind.ZaloPersonal, ChannelAccountState.Active));
        Assert.False(flow.IsOpen);

        flow.OpenUpdate(Row(Undefined, ChannelAccountState.Active));
        Assert.False(flow.IsOpen);

        ChannelAccountSnapshot facebook = Row(ChannelKind.FacebookPage, ChannelAccountState.Active);
        flow.OpenUpdate(facebook);
        Assert.True(flow.IsOpen);
        Assert.Equal(facebook.ChannelAccountId, flow.TargetAccountId);
    }

    [Fact]
    public void ChannelPresentationTable_HasAddButtonAndDialogKeys_ForEveryLinkablePlatform()
    {
        foreach (ChannelCapabilities row in ChannelCapabilitiesTable.All)
        {
            ChannelPresentation presentation = ChannelPresentationTable.For(row.Kind);

            Assert.Equal(row.Linking != AccountLinking.None, presentation.AddLabelKey.Length > 0);
            Assert.Equal(row.Linking == AccountLinking.QrLogin, presentation.QrLogin is not null);
        }

        Assert.Equal(["Channels_AddZalo", "Channels_AddFacebook"], ChannelPresentationTable.All.Select(static p => p.AddLabelKey));
    }

    [Fact]
    public void QrLoginFlow_Open_IgnoresAPlatformNotLinkedByQrCode()
    {
        using QrLoginFlow flow = new(static () => null, TimeProvider.System, static () => Task.CompletedTask);

        flow.Open(ChannelKind.FacebookPage, Guid.Empty, string.Empty);
        flow.Open(Undefined, Guid.Empty, string.Empty);

        Assert.False(flow.IsOpen);
    }

    [Fact]
    public void ChannelPresentationTable_NamesEveryCapabilityRow_AndFallsBackForUnknown()
    {
        foreach (ChannelCapabilities row in ChannelCapabilitiesTable.All)
        {
            ChannelPresentation presentation = ChannelPresentationTable.For(row.Kind);

            Assert.NotSame(ChannelPresentationTable.Unknown, presentation);
            Assert.False(string.IsNullOrEmpty(presentation.KindLabelKey));
        }

        ChannelPresentation unknown = ChannelPresentationTable.For(Undefined);
        Assert.Same(ChannelPresentationTable.Unknown, unknown);
        Assert.Equal("Channels_Kind_Unknown", unknown.KindLabelKey);
        Assert.Equal("Channels_Kind_Zalo", ChannelPresentationTable.For(ChannelKind.ZaloPersonal).KindLabelKey);
        Assert.Equal("Channels_Kind_Messenger", ChannelPresentationTable.For(ChannelKind.FacebookPage).KindLabelKey);
    }
}
