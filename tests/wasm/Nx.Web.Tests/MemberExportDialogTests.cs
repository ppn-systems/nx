// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net.Http;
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

public sealed class MemberExportDialogTests
{
    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_other = Guid.CreateVersion7();

    [Fact]
    public async Task Export_Ok_QueuesExportAndCloses()
    {
        ISocketSession client = NewClient();
        _ = client.Compliance.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, Guid.CreateVersion7())));
        MembersScreen screen = await LoadedAsync(client);
        screen.Export.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));

        bool queued = await screen.Export.ConfirmAsync();

        Assert.True(queued);
        _ = await client.Compliance.Received(1).CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, s_other, Guid.Empty, string.Empty, Arg.Any<CancellationToken>());
        Assert.Null(screen.Export.Target);
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public async Task Export_Forbidden_KeepsDialogOpenWithErrorKey()
    {
        ISocketSession client = NewClient();
        _ = client.Compliance.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, Guid.Empty)));
        MembersScreen screen = await LoadedAsync(client);
        screen.Export.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));

        Assert.False(await screen.Export.ConfirmAsync());

        Assert.NotNull(screen.Export.Target);
        Assert.Equal(ScreenErrors.ForStatus(OpStatus.Forbidden), screen.Export.ErrorKey);
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public async Task Export_TransportFailure_ShowsNetworkKey()
    {
        ISocketSession client = NewClient();
        _ = client.Compliance.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<(OpStatus, Guid)>>(_ => throw new HttpRequestException("down"));
        MembersScreen screen = await LoadedAsync(client);
        screen.Export.Open(Assert.Single(screen.Visible, r => r.MemberId == s_other));

        Assert.False(await screen.Export.ConfirmAsync());

        Assert.Equal(ScreenErrors.Network, screen.Export.ErrorKey);
        Assert.NotNull(screen.Export.Target);
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public async Task Export_WhileAnotherDialogBusy_SendsNothing()
    {
        ISocketSession client = NewClient();
        TaskCompletionSource<OpStatus> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(pending.Task);
        MembersScreen screen = await LoadedAsync(client);
        MemberRow other = Assert.Single(screen.Visible, r => r.MemberId == s_other);
        screen.Lock.Open(other);
        screen.Export.Open(other);
        Task<bool> lockRequest = screen.Lock.ConfirmAsync();
        Assert.True(screen.IsBusy);

        bool queued = await screen.Export.ConfirmAsync();

        Assert.False(queued);
        _ = await client.Compliance.DidNotReceiveWithAnyArgs().CreateDataSubjectRequestAsync(default, default, default, string.Empty, default);
        Assert.NotNull(screen.Export.Target);

        pending.SetResult(OpStatus.Ok);
        Assert.True(await lockRequest.ConfigureAwait(true));
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public async Task HasOpenDialog_FalseAfterEveryDialogCloses()
    {
        MembersScreen screen = await LoadedAsync(NewClient());
        MemberRow other = Assert.Single(screen.Visible, r => r.MemberId == s_other);
        Assert.False(screen.HasOpenDialog);

        Check(screen, screen.Provision.Open, screen.Provision.Close);
        Check(screen, () => screen.RoleAssignment.Open(other), screen.RoleAssignment.Close);
        Check(screen, () => screen.Lock.Open(other), screen.Lock.Close);
        Check(screen, () => screen.Edit.Open(other), screen.Edit.Close);
        Check(screen, () => screen.Reset.Open(other), screen.Reset.Close);
        Check(screen, () => screen.Export.Open(other), screen.Export.Close);
        Check(screen, () => screen.Erase.Open(other), screen.Erase.Close);
    }

    private static void Check(MembersScreen screen, Action open, Action close)
    {
        open();
        Assert.True(screen.HasOpenDialog);
        close();
        Assert.False(screen.HasOpenDialog);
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
        await screen.LoadAsync().ConfigureAwait(false);
        return screen;
    }
}
