// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed class MemberDialogGateTests
{
    [Fact]
    public async Task SendAsync_Ok_ReturnsSucceededAndReleasesGate()
    {
        MemberDialogGate gate = new(static () => Substitute.For<IIdentitySocketClient>());

        MemberDialogOutcome outcome = await gate.SendAsync(static _ => Task.FromResult(OpStatus.Ok));

        Assert.True(outcome.Succeeded);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task SendAsync_Conflict_UsesConflictKeyWhenGiven_ElseGenericKey()
    {
        MemberDialogGate gate = new(static () => Substitute.For<IIdentitySocketClient>());

        MemberDialogOutcome withKey = await gate.SendAsync(static _ => Task.FromResult(OpStatus.Conflict), "Custom_Key");
        MemberDialogOutcome withoutKey = await gate.SendAsync(static _ => Task.FromResult(OpStatus.Conflict));

        Assert.True(withKey.Sent);
        Assert.Equal("Custom_Key", withKey.ErrorKey);
        Assert.Equal("Error_Conflict", withoutKey.ErrorKey);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task SendAsync_TransportException_ReturnsNetworkKeyAndReleasesGate()
    {
        MemberDialogGate gate = new(static () => Substitute.For<IIdentitySocketClient>());

        MemberDialogOutcome outcome = await gate.SendAsync(static _ => throw new IOException("down"));

        Assert.True(outcome.Sent);
        Assert.Equal(ScreenErrors.Network, outcome.ErrorKey);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task SendAsync_Cancellation_Propagates_AndReleasesGate()
    {
        MemberDialogGate gate = new(static () => Substitute.For<IIdentitySocketClient>());

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => gate.SendAsync(static _ => throw new OperationCanceledException()));

        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task SendAsync_WhileBusy_DoesNotCallClient()
    {
        MemberDialogGate gate = new(static () => Substitute.For<IIdentitySocketClient>());
        TaskCompletionSource<OpStatus> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        Task<MemberDialogOutcome> first = gate.SendAsync(_ =>
        {
            calls++;
            return pending.Task;
        });
        Assert.True(gate.IsBusy);
        Assert.False(gate.IsAvailable);

        MemberDialogOutcome second = await gate.SendAsync(_ =>
        {
            calls++;
            return Task.FromResult(OpStatus.Ok);
        });
        pending.SetResult(OpStatus.Ok);
        MemberDialogOutcome firstOutcome = await first.ConfigureAwait(true);

        Assert.False(second.Sent);
        Assert.True(firstOutcome.Succeeded);
        Assert.Equal(1, calls);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task SendAsync_NoClient_ReturnsNotSent()
    {
        MemberDialogGate gate = new(static () => null);
        int calls = 0;

        MemberDialogOutcome outcome = await gate.SendAsync(_ =>
        {
            calls++;
            return Task.FromResult(OpStatus.Ok);
        });

        Assert.False(outcome.Sent);
        Assert.False(outcome.Succeeded);
        Assert.Null(outcome.ErrorKey);
        Assert.Equal(0, calls);
        Assert.False(gate.IsAvailable);
    }
}
