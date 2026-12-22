// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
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

    [Fact]
    public async Task Provision_WhileBusy_KeepsTypedPassword()
    {
        IIdentitySocketClient client = NewClient();
        TaskCompletionSource<OpStatus> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(pending.Task);
        MembersScreen screen = await LoadedAsync(client);
        screen.Lock.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.Provision.Open();
        screen.Provision.Draft.InitialPassword = "secret-pw";
        Task<bool> lockRequest = screen.Lock.ConfirmAsync();

        Assert.False(await screen.Provision.SubmitAsync());

        Assert.Equal("secret-pw", screen.Provision.Draft.InitialPassword);
        pending.SetResult(OpStatus.Ok);
        Assert.True(await lockRequest.ConfigureAwait(true));
    }

    [Fact]
    public async Task Provision_NoClient_KeepsTypedPassword()
    {
        IIdentitySocketClient? live = NewClient();
        MembersScreen screen = new(() => live, static _ => true, static () => s_self);
        await screen.LoadAsync().ConfigureAwait(true);
        live = null;
        screen.Provision.Open();
        screen.Provision.Draft.InitialPassword = "secret-pw";

        Assert.False(await screen.Provision.SubmitAsync());

        Assert.Equal("secret-pw", screen.Provision.Draft.InitialPassword);
    }

    [Fact]
    public async Task Lock_StaleErrorKey_IsClearedAtSendStart()
    {
        IIdentitySocketClient client = NewClient();
        TaskCompletionSource<OpStatus> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Forbidden), pending.Task);
        MembersScreen screen = await LoadedAsync(client);
        screen.Lock.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        Assert.False(await screen.Lock.ConfirmAsync());
        Assert.NotNull(screen.Lock.ErrorKey);

        Task<bool> second = screen.Lock.ConfirmAsync();

        Assert.True(screen.IsBusy);
        Assert.Null(screen.Lock.ErrorKey);
        pending.SetResult(OpStatus.Ok);
        Assert.True(await second.ConfigureAwait(true));
    }

    [Fact]
    public async Task Erase_PreCancelledToken_StillClearsDraftAndReleasesGate()
    {
        IIdentitySocketClient client = NewClient();
        _ = client.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<(OpStatus, Guid)>>(static _ => throw new OperationCanceledException());
        MembersScreen screen = await LoadedAsync(client);
        screen.Erase.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));
        screen.Erase.Draft.Confirmation = "an@acme.vn";
        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => screen.Erase.ConfirmAsync(cts.Token));

        Assert.Equal(string.Empty, screen.Erase.Draft.Confirmation);
        Assert.False(screen.IsBusy);
    }

    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_other = Guid.CreateVersion7();

    private static IIdentitySocketClient NewClient()
    {
        IIdentitySocketClient client = Substitute.For<IIdentitySocketClient>();
        IReadOnlyList<AdminMemberSnapshot> members =
        [
            new(s_self, "Owner", "owner@acme.vn", MemberStatus.Active, false, ["owner"], 1000, 1, 1),
            new(s_other, "An", "an@acme.vn", MemberStatus.Active, false, ["support"], 2000, 2, 3),
        ];
        _ = client.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        return client;
    }

    private static async Task<MembersScreen> LoadedAsync(IIdentitySocketClient client)
    {
        MembersScreen screen = new(() => client, static _ => true, static () => s_self);
        await screen.LoadAsync().ConfigureAwait(true);
        return screen;
    }
}
