// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed class FacebookPageConnectFlowTests
{
    private const string Token = "EAAB.tok_en-1~secretvalue";

    private static (FacebookPageConnectFlow Flow, IOmnichannelSocketClient Client, int[] Reloads) New(OpStatus status = OpStatus.Ok)
    {
        IOmnichannelSocketClient client = ChannelTestSupport.ClientWithAccounts();
        _ = client.ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(status));
        int[] reloads = [0];
        FacebookPageConnectFlow flow = new(() => client, () =>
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
        (FacebookPageConnectFlow flow, IOmnichannelSocketClient client, _) = New();
        flow.OpenNew();

        bool ok = await flow.SubmitAsync(" 123456789 ", " Cửa hàng A ", " " + Token + " ");

        Assert.True(ok);
        _ = await client.Received(1).ConnectFacebookPageAsync(Guid.Empty, "123456789", "Cửa hàng A", Token, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OpenUpdate_Submit_SendsRowIdAndEmptyPageId()
    {
        (FacebookPageConnectFlow flow, IOmnichannelSocketClient client, _) = New();
        ChannelAccountSnapshot row = FbRow();
        flow.OpenUpdate(row);

        bool ok = await flow.SubmitAsync(string.Empty, string.Empty, Token);

        Assert.True(ok);
        _ = await client.Received(1).ConnectFacebookPageAsync(row.ChannelAccountId, string.Empty, string.Empty, Token, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void OpenUpdate_NonFacebookRow_StaysClosed()
    {
        (FacebookPageConnectFlow flow, _, _) = New();

        flow.OpenUpdate(ChannelTestSupport.Account("Z", ChannelAccountState.Active));

        Assert.Equal(FacebookPagePhase.Closed, flow.Phase);
    }

    [Fact]
    public async Task Submit_Ok_ClosesPhaseDoneAndReloadsOnce()
    {
        (FacebookPageConnectFlow flow, _, int[] reloads) = New();
        flow.OpenNew();

        _ = await flow.SubmitAsync("1", "A", Token);

        Assert.Equal(FacebookPagePhase.Done, flow.Phase);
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
        (FacebookPageConnectFlow flow, _, int[] reloads) = New(status);
        flow.OpenNew();

        bool ok = await flow.SubmitAsync("1", "A", Token);

        Assert.False(ok);
        Assert.Equal(key, flow.ErrorKey);
        Assert.Equal(FacebookPagePhase.Editing, flow.Phase);
        Assert.Equal(0, reloads[0]);
    }

    [Fact]
    public async Task Submit_TransportException_IsNetworkError_AndNeverReadsExceptionMessage()
    {
        (FacebookPageConnectFlow flow, IOmnichannelSocketClient client, _) = New();
        _ = client.ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<OpStatus>>(_ => throw new InvalidOperationException(Token));
        flow.OpenNew();

        bool ok = await flow.SubmitAsync("1", "A", Token);

        Assert.False(ok);
        Assert.Equal("Error_Network", flow.ErrorKey);
        Assert.Equal(FacebookPagePhase.Editing, flow.Phase);
        AssertNoToken(flow);
    }

    private static (FacebookPageConnectFlow Flow, TaskCompletionSource<OpStatus> Reply, int[] Reloads) Pending()
    {
        IOmnichannelSocketClient client = ChannelTestSupport.ClientWithAccounts();
        TaskCompletionSource<OpStatus> reply = new();
        _ = client.ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(reply.Task);
        int[] reloads = [0];
        FacebookPageConnectFlow flow = new(() => client, () =>
        {
            reloads[0]++;
            return Task.CompletedTask;
        });
        return (flow, reply, reloads);
    }

    [Fact]
    public async Task Submit_OkAfterDialogClosedWhileSending_ReloadsOnceAndReturnsTrue()
    {
        (FacebookPageConnectFlow flow, TaskCompletionSource<OpStatus> reply, int[] reloads) = Pending();
        flow.OpenNew();
        Task<bool> submit = flow.SubmitAsync("1", "A", Token);

        flow.Close();
        reply.SetResult(OpStatus.Ok);
        bool ok = await submit.ConfigureAwait(true);

        Assert.True(ok);
        Assert.Equal(1, reloads[0]);
        Assert.Equal(FacebookPagePhase.Closed, flow.Phase);
    }

    [Fact]
    public async Task Submit_OkAfterConnectionReplacedWhileSending_ReloadsOnce()
    {
        (FacebookPageConnectFlow flow, TaskCompletionSource<OpStatus> reply, int[] reloads) = Pending();
        flow.OpenNew();
        Task<bool> submit = flow.SubmitAsync("1", "A", Token);

        flow.OnConnectionReplaced();
        reply.SetResult(OpStatus.Ok);
        bool ok = await submit.ConfigureAwait(true);

        Assert.True(ok);
        Assert.Equal(1, reloads[0]);
        Assert.Equal(FacebookPagePhase.Editing, flow.Phase);
    }

    [Fact]
    public async Task Submit_FailureAfterDialogClosed_DoesNotReloadOrReopen()
    {
        (FacebookPageConnectFlow flow, TaskCompletionSource<OpStatus> reply, int[] reloads) = Pending();
        flow.OpenNew();
        Task<bool> submit = flow.SubmitAsync("1", "A", Token);

        flow.Close();
        reply.SetResult(OpStatus.Conflict);
        bool ok = await submit.ConfigureAwait(true);

        Assert.False(ok);
        Assert.Equal(0, reloads[0]);
        Assert.Equal(FacebookPagePhase.Closed, flow.Phase);
    }

    [Fact]
    public async Task Submit_OkReloadThrowsTransport_StillReturnsTrue()
    {
        IOmnichannelSocketClient client = ChannelTestSupport.ClientWithAccounts();
        _ = client.ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        using FacebookPageConnectFlow flow = new(() => client, () => throw new InvalidOperationException("reload"));
        flow.OpenNew();

        bool ok = await flow.SubmitAsync("1", "A", Token);

        Assert.True(ok);
        Assert.Equal(FacebookPagePhase.Done, flow.Phase);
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
    public async Task Submit_InvalidFields_SendsNothing(string pageId, string name, string token)
    {
        (FacebookPageConnectFlow flow, IOmnichannelSocketClient client, _) = New();
        flow.OpenNew();

        bool ok = await flow.SubmitAsync(pageId, name, token);

        Assert.False(ok);
        Assert.NotEqual(FacebookPageField.None, flow.FieldInError);
        Assert.NotNull(flow.FieldErrorKey);
        _ = await client.DidNotReceive().ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_LengthBoundaries()
    {
        (FacebookPageConnectFlow flow, IOmnichannelSocketClient client, _) = New();
        flow.OpenNew();
        Assert.False(await flow.SubmitAsync(new string('1', 33), "A", Token));
        Assert.Equal(FacebookPageField.PageId, flow.FieldInError);
        Assert.False(await flow.SubmitAsync("1", new string('n', 101), Token));
        Assert.Equal(FacebookPageField.DisplayName, flow.FieldInError);
        Assert.False(await flow.SubmitAsync("1", "A", new string('t', 513)));
        Assert.Equal(FacebookPageField.Token, flow.FieldInError);
        _ = await client.DidNotReceive().ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        Assert.True(await flow.SubmitAsync(new string('1', 32), new string('n', 100), new string('t', 512)));
    }

    [Fact]
    public async Task Submit_UpdateWithPageId_SendsNothing()
    {
        (FacebookPageConnectFlow flow, IOmnichannelSocketClient client, _) = New();
        flow.OpenUpdate(FbRow());

        bool ok = await flow.SubmitAsync("123", string.Empty, Token);

        Assert.False(ok);
        Assert.Equal(FacebookPageField.PageId, flow.FieldInError);
        _ = await client.DidNotReceive().ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_WhileSending_IsIgnored()
    {
        (FacebookPageConnectFlow flow, IOmnichannelSocketClient client, _) = New();
        TaskCompletionSource<OpStatus> gate = new();
        _ = client.ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(gate.Task);
        flow.OpenNew();

        Task<bool> first = flow.SubmitAsync("1", "A", Token);
        bool second = await flow.SubmitAsync("1", "A", Token);
        gate.SetResult(OpStatus.Ok);

        Assert.False(second);
        Assert.True(await first.ConfigureAwait(true));
        _ = await client.Received(1).ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_NullClient_IsNetworkError()
    {
        using FacebookPageConnectFlow flow = new(() => null, () => Task.CompletedTask);
        flow.OpenNew();

        bool ok = await flow.SubmitAsync("1", "A", Token);

        Assert.False(ok);
        Assert.Equal("Error_Network", flow.ErrorKey);
        Assert.Equal(FacebookPagePhase.Editing, flow.Phase);
    }

    [Fact]
    public async Task Flow_NeverRetainsTheToken()
    {
        foreach (OpStatus status in new[] { OpStatus.Ok, OpStatus.Invalid, OpStatus.Conflict, OpStatus.Unavailable, OpStatus.Fault })
        {
            (FacebookPageConnectFlow flow, _, _) = New(status);
            flow.OpenNew();
            _ = await flow.SubmitAsync("1", "A", Token);
            AssertNoToken(flow);
            flow.Close();
            AssertNoToken(flow);
        }

        using FacebookPageConnectFlow bad = new(() => null, () => Task.CompletedTask);
        bad.OpenNew();
        _ = await bad.SubmitAsync("1", "A", Token);
        AssertNoToken(bad);
        _ = await bad.SubmitAsync("1", "A", "bad token");
        AssertNoToken(bad);
    }

    [Fact]
    public async Task OnConnectionReplaced_WhileSending_ReturnsToEditingWithNetworkError()
    {
        (FacebookPageConnectFlow flow, IOmnichannelSocketClient client, _) = New();
        TaskCompletionSource<OpStatus> gate = new();
        _ = client.ConnectFacebookPageAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(gate.Task);
        flow.OpenNew();
        Task<bool> pending = flow.SubmitAsync("1", "A", Token);

        flow.OnConnectionReplaced();

        Assert.Equal(FacebookPagePhase.Editing, flow.Phase);
        Assert.Equal("Error_Network", flow.ErrorKey);
        gate.SetResult(OpStatus.Ok);
        _ = await pending.ConfigureAwait(true);
    }

    private static void AssertNoToken(FacebookPageConnectFlow flow)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        List<object?> values = [];
        foreach (FieldInfo f in typeof(FacebookPageConnectFlow).GetFields(all))
        {
            values.Add(f.GetValue(flow));
        }

        foreach (PropertyInfo p in typeof(FacebookPageConnectFlow).GetProperties(all))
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
