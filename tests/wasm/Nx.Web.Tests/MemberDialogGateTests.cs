// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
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
        MemberDialogGate gate = new();
        Func<IMemberSocketClient?> client = Connected();

        MemberDialogOutcome outcome = await gate.SendAsync(client, static _ => Task.FromResult(OpStatus.Ok));

        Assert.True(outcome.Succeeded);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task SendAsync_Conflict_UsesConflictKeyWhenGiven_ElseGenericKey()
    {
        MemberDialogGate gate = new();
        Func<IMemberSocketClient?> client = Connected();

        MemberDialogOutcome withKey = await gate.SendAsync(client, static _ => Task.FromResult(OpStatus.Conflict), "Custom_Key");
        MemberDialogOutcome withoutKey = await gate.SendAsync(client, static _ => Task.FromResult(OpStatus.Conflict));

        Assert.True(withKey.Sent);
        Assert.Equal("Custom_Key", withKey.ErrorKey);
        Assert.Equal("Error_Conflict", withoutKey.ErrorKey);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task SendAsync_TransportException_ReturnsNetworkKeyAndReleasesGate()
    {
        MemberDialogGate gate = new();
        Func<IMemberSocketClient?> client = Connected();

        MemberDialogOutcome outcome = await gate.SendAsync(client, static _ => throw new IOException("down"));

        Assert.True(outcome.Sent);
        Assert.Equal(ScreenErrors.Network, outcome.ErrorKey);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task SendAsync_Cancellation_Propagates_AndReleasesGate()
    {
        MemberDialogGate gate = new();
        Func<IMemberSocketClient?> client = Connected();

        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => gate.SendAsync(client, static _ => throw new OperationCanceledException(), ct: cts.Token));

        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task SendAsync_WhileBusy_DoesNotCallClient()
    {
        MemberDialogGate gate = new();
        Func<IMemberSocketClient?> client = Connected();
        TaskCompletionSource<OpStatus> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        Task<MemberDialogOutcome> first = gate.SendAsync(client, _ =>
        {
            calls++;
            return pending.Task;
        });
        Assert.True(gate.IsBusy);
        Assert.False(gate.IsAvailable(client));

        MemberDialogOutcome second = await gate.SendAsync(client, _ =>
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
        MemberDialogGate gate = new();
        static IMemberSocketClient? client() => null;
        int calls = 0;

        MemberDialogOutcome outcome = await gate.SendAsync(client, _ =>
        {
            calls++;
            return Task.FromResult(OpStatus.Ok);
        });

        Assert.False(outcome.Sent);
        Assert.False(outcome.Succeeded);
        Assert.Null(outcome.ErrorKey);
        Assert.Equal(0, calls);
        Assert.False(gate.IsAvailable(client));
    }

    [Fact]
    public async Task Provision_WhileBusy_KeepsTypedPassword()
    {
        ISocketSession client = NewClient();
        TaskCompletionSource<OpStatus> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(pending.Task);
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
        ISocketSession client = NewClient();
        IMemberSocketClient? live = client.Members;
        MembersScreen screen = new(() => live, () => client.Roles, () => client.Compliance, static _ => true, static () => s_self);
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
        ISocketSession client = NewClient();
        TaskCompletionSource<OpStatus> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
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
        ISocketSession client = NewClient();
        _ = client.Compliance.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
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

    private static Func<IMemberSocketClient?> Connected()
    {
        IMemberSocketClient members = Substitute.For<IMemberSocketClient>();
        return () => members;
    }

    private static ISocketSession NewClient()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        IReadOnlyList<AdminMemberSnapshot> members =
        [
            new(s_self, "Owner", "owner@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("owner")], 1000, 1, 1),
            new(s_other, "An", "an@acme.vn", MemberStatus.Active, false, [RoleGrantWire.Permanent("support")], 2000, 2, 3),
        ];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        return client;
    }

    private static async Task<MembersScreen> LoadedAsync(ISocketSession client)
    {
        MembersScreen screen = new(() => client.Members, () => client.Roles, () => client.Compliance, static _ => true, static () => s_self);
        await screen.LoadAsync().ConfigureAwait(true);
        return screen;
    }
}
