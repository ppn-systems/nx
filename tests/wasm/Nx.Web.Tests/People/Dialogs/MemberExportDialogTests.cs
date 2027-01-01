// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Socket.Connection.Abstractions;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.People;
using Xunit;
using static Nx.Web.Tests.People.MembersTestSupport;

namespace Nx.Web.Tests.People.Dialogs;

public sealed class MemberExportDialogTests
{
    [Fact]
    public async Task Export_Ok_QueuesExportAndCloses()
    {
        ISocketSession client = OwnerAndAn();
        _ = client.Compliance.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, Guid.CreateVersion7())));
        MembersScreen screen = await LoadedAsync(client);
        screen.Export.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));

        bool queued = await screen.Export.ConfirmAsync();

        Assert.True(queued);
        _ = await client.Compliance.Received(1).CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, Other, Guid.Empty, string.Empty, Arg.Any<CancellationToken>());
        Assert.Null(screen.Export.Target);
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public async Task Export_Forbidden_KeepsDialogOpenWithErrorKey()
    {
        ISocketSession client = OwnerAndAn();
        _ = client.Compliance.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, Guid.Empty)));
        MembersScreen screen = await LoadedAsync(client);
        screen.Export.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));

        Assert.False(await screen.Export.ConfirmAsync());

        Assert.NotNull(screen.Export.Target);
        Assert.Equal(ScreenErrors.ForStatus(OpStatus.Forbidden), screen.Export.ErrorKey);
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public async Task Export_TransportFailure_ShowsNetworkKey()
    {
        ISocketSession client = OwnerAndAn();
        _ = client.Compliance.CreateDataSubjectRequestAsync(Arg.Any<DataSubjectRequestKind>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<(OpStatus, Guid)>>(_ => throw new HttpRequestException("down"));
        MembersScreen screen = await LoadedAsync(client);
        screen.Export.Open(Assert.Single(screen.Visible, r => r.MemberId == Other));

        Assert.False(await screen.Export.ConfirmAsync());

        Assert.Equal(ScreenErrors.Network, screen.Export.ErrorKey);
        Assert.NotNull(screen.Export.Target);
        Assert.False(screen.IsBusy);
    }

    [Fact]
    public async Task Export_WhileAnotherDialogBusy_SendsNothing()
    {
        ISocketSession client = OwnerAndAn();
        TaskCompletionSource<OpStatus> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(pending.Task);
        MembersScreen screen = await LoadedAsync(client);
        MemberRow other = Assert.Single(screen.Visible, r => r.MemberId == Other);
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
        MembersScreen screen = await LoadedAsync(OwnerAndAn());
        MemberRow other = Assert.Single(screen.Visible, r => r.MemberId == Other);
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

}
