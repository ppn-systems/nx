// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Xunit;

namespace Nx.Web.Tests.Omnichannel.Linking;

public sealed class AccessTokenConnectFlowTests
{
    private const string Token = "EAAB.tok_en-1~secretvalue";

    private static (AccessTokenConnectFlow Flow, IChannelAccountSocketClient Client, int[] Reloads) New(OpStatus status = OpStatus.Ok)
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts();
        _ = client.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(status));
        int[] reloads = [0];
        AccessTokenConnectFlow flow = new(() => client, () =>
        {
            reloads[0]++;
            return Task.CompletedTask;
        });
        return (flow, client, reloads);
    }

    private static ChannelAccountSnapshot FbRow() => ChannelTestSupport.Account("Page A", ChannelAccountState.Active, kind: ChannelKind.FacebookPage);

    [Fact]
    public async Task OpenNew_Submit_SendsEmptyAccountIdAndTrimmedFields()
    {
        (AccessTokenConnectFlow flow, IChannelAccountSocketClient client, _) = New();
        flow.OpenNew(ChannelKind.FacebookPage);

        bool ok = await flow.SubmitAsync(" 123456789 ", " Cửa hàng A ", " " + Token + " ");

        Assert.True(ok);
        _ = await client.Received(1).ConnectAccessTokenAccountAsync(ChannelKind.FacebookPage, Guid.Empty, "123456789", "Cửa hàng A", Token, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OpenUpdate_Submit_SendsRowIdAndEmptyExternalId()
    {
        (AccessTokenConnectFlow flow, IChannelAccountSocketClient client, _) = New();
        ChannelAccountSnapshot row = FbRow();
        flow.OpenUpdate(row);

        bool ok = await flow.SubmitAsync(string.Empty, string.Empty, Token);

        Assert.True(ok);
        _ = await client.Received(1).ConnectAccessTokenAccountAsync(ChannelKind.FacebookPage, row.ChannelAccountId, string.Empty, string.Empty, Token, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void OpenUpdate_RowNotLinkedByToken_StaysClosed()
    {
        (AccessTokenConnectFlow flow, _, _) = New();

        flow.OpenUpdate(ChannelTestSupport.Account("Z", ChannelAccountState.Active));

        Assert.Equal(AccessTokenConnectPhase.Closed, flow.Phase);
    }

    [Theory]
    [InlineData(ChannelKind.ZaloPersonal)]
    [InlineData((ChannelKind)99)]
    public void OpenNew_KindNotLinkedByToken_StaysClosed(ChannelKind kind)
    {
        (AccessTokenConnectFlow flow, _, _) = New();

        flow.OpenNew(kind);

        Assert.Equal(AccessTokenConnectPhase.Closed, flow.Phase);
    }

    [Fact]
    public async Task Submit_Ok_ClosesPhaseDoneAndReloadsOnce()
    {
        (AccessTokenConnectFlow flow, _, int[] reloads) = New();
        flow.OpenNew(ChannelKind.FacebookPage);

        _ = await flow.SubmitAsync("1", "A", Token);

        Assert.Equal(AccessTokenConnectPhase.Done, flow.Phase);
        Assert.Equal(1, reloads[0]);
    }

    [Theory]
    [InlineData(OpStatus.Invalid, "Channels_Fb_Err_Invalid")]
    [InlineData(OpStatus.Conflict, "Channels_Fb_Err_Conflict")]
    [InlineData(OpStatus.Unavailable, "Channels_Fb_Err_NotConfigured")]
    [InlineData(OpStatus.Forbidden, "Channels_Fb_Err_NoPermission")]
    [InlineData(OpStatus.Unauthorized, "Channels_Fb_Err_NoPermission")]
    [InlineData(OpStatus.NotFound, "Channels_Fb_Err_NotFound")]
    [InlineData(OpStatus.RateLimited, "Error_RateLimited")]
    [InlineData(OpStatus.Fault, "Error_Generic")]
    public async Task Submit_Failure_MapsStatusStaysEditingAndDoesNotReload(OpStatus status, string key)
    {
        (AccessTokenConnectFlow flow, _, int[] reloads) = New(status);
        flow.OpenNew(ChannelKind.FacebookPage);

        bool ok = await flow.SubmitAsync("1", "A", Token);

        Assert.False(ok);
        Assert.Equal(key, flow.ErrorKey);
        Assert.Equal(AccessTokenConnectPhase.Editing, flow.Phase);
        Assert.Equal(0, reloads[0]);
    }

    [Fact]
    public async Task Submit_TransportException_IsNetworkError_AndNeverReadsExceptionMessage()
    {
        (AccessTokenConnectFlow flow, IChannelAccountSocketClient client, _) = New();
        _ = client.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<OpStatus>>(_ => throw new InvalidOperationException(Token));
        flow.OpenNew(ChannelKind.FacebookPage);

        bool ok = await flow.SubmitAsync("1", "A", Token);

        Assert.False(ok);
        Assert.Equal("Error_Network", flow.ErrorKey);
        Assert.Equal(AccessTokenConnectPhase.Editing, flow.Phase);
        AssertNoToken(flow);
    }

    private static (AccessTokenConnectFlow Flow, TaskCompletionSource<OpStatus> Reply, int[] Reloads) Pending()
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts();
        TaskCompletionSource<OpStatus> reply = new();
        _ = client.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(reply.Task);
        int[] reloads = [0];
        AccessTokenConnectFlow flow = new(() => client, () =>
        {
            reloads[0]++;
            return Task.CompletedTask;
        });
        return (flow, reply, reloads);
    }

    [Fact]
    public async Task Submit_OkAfterDialogClosedWhileSending_ReloadsOnceAndReturnsTrue()
    {
        (AccessTokenConnectFlow flow, TaskCompletionSource<OpStatus> reply, int[] reloads) = Pending();
        flow.OpenNew(ChannelKind.FacebookPage);
        Task<bool> submit = flow.SubmitAsync("1", "A", Token);

        flow.Close();
        reply.SetResult(OpStatus.Ok);
        bool ok = await submit.ConfigureAwait(true);

        Assert.True(ok);
        Assert.Equal(1, reloads[0]);
        Assert.Equal(AccessTokenConnectPhase.Closed, flow.Phase);
    }

    [Fact]
    public async Task Submit_OkAfterConnectionReplacedWhileSending_ReloadsOnce()
    {
        (AccessTokenConnectFlow flow, TaskCompletionSource<OpStatus> reply, int[] reloads) = Pending();
        flow.OpenNew(ChannelKind.FacebookPage);
        Task<bool> submit = flow.SubmitAsync("1", "A", Token);

        flow.OnConnectionReplaced();
        reply.SetResult(OpStatus.Ok);
        bool ok = await submit.ConfigureAwait(true);

        Assert.True(ok);
        Assert.Equal(1, reloads[0]);
        Assert.Equal(AccessTokenConnectPhase.Editing, flow.Phase);
    }

    [Fact]
    public async Task Submit_FailureAfterDialogClosed_DoesNotReloadOrReopen()
    {
        (AccessTokenConnectFlow flow, TaskCompletionSource<OpStatus> reply, int[] reloads) = Pending();
        flow.OpenNew(ChannelKind.FacebookPage);
        Task<bool> submit = flow.SubmitAsync("1", "A", Token);

        flow.Close();
        reply.SetResult(OpStatus.Conflict);
        bool ok = await submit.ConfigureAwait(true);

        Assert.False(ok);
        Assert.Equal(0, reloads[0]);
        Assert.Equal(AccessTokenConnectPhase.Closed, flow.Phase);
    }

    [Fact]
    public async Task Submit_OkReloadThrowsTransport_StillReturnsTrue()
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts();
        _ = client.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        using AccessTokenConnectFlow flow = new(() => client, () => throw new InvalidOperationException("reload"));
        flow.OpenNew(ChannelKind.FacebookPage);

        bool ok = await flow.SubmitAsync("1", "A", Token);

        Assert.True(ok);
        Assert.Equal(AccessTokenConnectPhase.Done, flow.Phase);
    }

    [Theory]
    [InlineData("12a", "A", Token)]
    [InlineData("", "A", Token)]
    [InlineData("123456789012345678901234567890123", "A", Token)]
    [InlineData("1", "A", "")]
    [InlineData("1", "A", "a b")]
    [InlineData("1", "A", "a;b")]
    [InlineData("1", "", Token)]
    [InlineData("1", "a\nb", Token)]
    public async Task Submit_InvalidFields_SendsNothing(string externalId, string name, string token)
    {
        (AccessTokenConnectFlow flow, IChannelAccountSocketClient client, _) = New();
        flow.OpenNew(ChannelKind.FacebookPage);

        bool ok = await flow.SubmitAsync(externalId, name, token);

        Assert.False(ok);
        Assert.NotEqual(AccessTokenConnectField.None, flow.FieldInError);
        Assert.NotNull(flow.FieldErrorKey);
        _ = await client.DidNotReceive().ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_LengthBoundaries()
    {
        (AccessTokenConnectFlow flow, IChannelAccountSocketClient client, _) = New();
        flow.OpenNew(ChannelKind.FacebookPage);
        Assert.False(await flow.SubmitAsync(new string('1', 33), "A", Token));
        Assert.Equal(AccessTokenConnectField.ExternalId, flow.FieldInError);
        Assert.False(await flow.SubmitAsync("1", new string('n', 101), Token));
        Assert.Equal(AccessTokenConnectField.DisplayName, flow.FieldInError);
        Assert.False(await flow.SubmitAsync("1", "A", new string('t', 513)));
        Assert.Equal(AccessTokenConnectField.Token, flow.FieldInError);
        _ = await client.DidNotReceive().ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        Assert.True(await flow.SubmitAsync(new string('1', 32), new string('n', 100), new string('t', 512)));
    }

    [Fact]
    public async Task Submit_UpdateWithExternalId_SendsNothing()
    {
        (AccessTokenConnectFlow flow, IChannelAccountSocketClient client, _) = New();
        flow.OpenUpdate(FbRow());

        bool ok = await flow.SubmitAsync("123", string.Empty, Token);

        Assert.False(ok);
        Assert.Equal(AccessTokenConnectField.ExternalId, flow.FieldInError);
        _ = await client.DidNotReceive().ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_WhileSending_IsIgnored()
    {
        (AccessTokenConnectFlow flow, IChannelAccountSocketClient client, _) = New();
        TaskCompletionSource<OpStatus> gate = new();
        _ = client.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(gate.Task);
        flow.OpenNew(ChannelKind.FacebookPage);

        Task<bool> first = flow.SubmitAsync("1", "A", Token);
        bool second = await flow.SubmitAsync("1", "A", Token);
        gate.SetResult(OpStatus.Ok);

        Assert.False(second);
        Assert.True(await first.ConfigureAwait(true));
        _ = await client.Received(1).ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_NullClient_IsNetworkError()
    {
        using AccessTokenConnectFlow flow = new(() => null, () => Task.CompletedTask);
        flow.OpenNew(ChannelKind.FacebookPage);

        bool ok = await flow.SubmitAsync("1", "A", Token);

        Assert.False(ok);
        Assert.Equal("Error_Network", flow.ErrorKey);
        Assert.Equal(AccessTokenConnectPhase.Editing, flow.Phase);
    }

    [Fact]
    public async Task Flow_NeverRetainsTheToken()
    {
        foreach (OpStatus status in new[] { OpStatus.Ok, OpStatus.Invalid, OpStatus.Conflict, OpStatus.Unavailable, OpStatus.Fault })
        {
            (AccessTokenConnectFlow flow, _, _) = New(status);
            flow.OpenNew(ChannelKind.FacebookPage);
            _ = await flow.SubmitAsync("1", "A", Token);
            AssertNoToken(flow);
            flow.Close();
            AssertNoToken(flow);
        }

        using AccessTokenConnectFlow bad = new(() => null, () => Task.CompletedTask);
        bad.OpenNew(ChannelKind.FacebookPage);
        _ = await bad.SubmitAsync("1", "A", Token);
        AssertNoToken(bad);
        _ = await bad.SubmitAsync("1", "A", "bad token");
        AssertNoToken(bad);
    }

    [Fact]
    public async Task OnConnectionReplaced_WhileSending_ReturnsToEditingWithNetworkError()
    {
        (AccessTokenConnectFlow flow, IChannelAccountSocketClient client, _) = New();
        TaskCompletionSource<OpStatus> gate = new();
        _ = client.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(gate.Task);
        flow.OpenNew(ChannelKind.FacebookPage);
        Task<bool> pending = flow.SubmitAsync("1", "A", Token);

        flow.OnConnectionReplaced();

        Assert.Equal(AccessTokenConnectPhase.Editing, flow.Phase);
        Assert.Equal("Error_Network", flow.ErrorKey);
        gate.SetResult(OpStatus.Ok);
        _ = await pending.ConfigureAwait(true);
    }

    private static void AssertNoToken(AccessTokenConnectFlow flow)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        List<object?> values = [];
        foreach (FieldInfo f in typeof(AccessTokenConnectFlow).GetFields(all))
        {
            values.Add(f.GetValue(flow));
        }

        foreach (PropertyInfo p in typeof(AccessTokenConnectFlow).GetProperties(all))
        {
            if (p.GetIndexParameters().Length == 0)
            {
                values.Add(p.GetValue(flow));
            }
        }

        foreach (object? v in values)
        {
            Assert.False(v is string s && s.Contains(Token, StringComparison.Ordinal), "the flow retained the token");
        }
    }
}
