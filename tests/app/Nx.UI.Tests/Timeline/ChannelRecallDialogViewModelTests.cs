// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Routing of the recall confirmation to the channel packet and the failure feedback.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ChannelRecallDialogViewModelTests
{
    private static readonly Guid s_zalo = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_internal = Guid.Parse("01930000-0000-7000-8000-00000000d002");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000d101");

    [Fact]
    public async Task ZaloRoomConfirm_CallsOnlyTheChannelSession()
    {
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, Task.FromResult(true));
        f.Vm.BeginRecall(s_message);

        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await f.Channel.Received(1).RecallChannelMessageAsync(s_zalo, s_message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Chat.DidNotReceiveWithAnyArgs().RecallMessageAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task InternalRoomConfirm_CallsOnlyTheChatSession()
    {
        Fixture f = Fixture.Create(s_internal, OpStatus.Ok, Task.FromResult(true));
        _ = f.Chat.RecallMessageAsync(s_internal, s_message, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        f.Vm.BeginRecall(s_message);

        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await f.Chat.Received(1).RecallMessageAsync(s_internal, s_message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Channel.DidNotReceiveWithAnyArgs().RecallChannelMessageAsync(default, default, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden)]
    [InlineData(OpStatus.Conflict)]
    public async Task RefusedStatus_KeepsDialogOpenWithError(OpStatus status)
    {
        Fixture f = Fixture.Create(s_zalo, status, Task.FromResult(false));
        f.Vm.BeginRecall(s_message);

        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(f.Vm.IsRecallOpen);
        Assert.Equal(status == OpStatus.Forbidden ? f.Loc.OmnichannelErrorNoPermission : f.Loc.Get("MessageActionFailed"), f.Vm.Error);
        Assert.Equal(string.Empty, f.Vm.Notice);
    }

    [Fact]
    public async Task OkAndConfirmed_ClosesDialogWithoutNotice()
    {
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, Task.FromResult(true));
        f.Vm.BeginRecall(s_message);

        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(f.Vm.IsRecallOpen);
        Assert.Equal(string.Empty, f.Vm.Notice);
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public async Task OkButUnconfirmed_ClosesDialogAndShowsNotice_UntilDismissed(AppLocale locale)
    {
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, Task.FromResult(false));
        f.Loc.Locale = locale;
        f.Vm.BeginRecall(s_message);

        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(f.Vm.IsRecallOpen);
        Assert.Equal(f.Loc.Get("ChannelRecallNotConfirmed"), f.Vm.Notice);
        Assert.NotEqual("ChannelRecallNotConfirmed", f.Vm.Notice);
        f.Vm.DismissNoticeCommand.Execute(null);
        Assert.Equal(string.Empty, f.Vm.Notice);
    }

    [Fact]
    public async Task BeginRecall_ClearsStaleNotice()
    {
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, Task.FromResult(false));
        f.Vm.BeginRecall(s_message);
        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.NotEqual(string.Empty, f.Vm.Notice);

        f.Vm.BeginRecall(s_message);

        Assert.Equal(string.Empty, f.Vm.Notice);
    }

    [Fact]
    public async Task Command_Completes_BeforeConfirmationArrives()
    {
        TaskCompletionSource<bool> confirmed = new();
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, confirmed.Task);
        f.Vm.BeginRecall(s_message);

        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(f.Vm.IsRecallOpen);
        Assert.Equal(string.Empty, f.Vm.Notice);
        confirmed.SetResult(false);
        Assert.Equal(f.Loc.Get("ChannelRecallNotConfirmed"), f.Vm.Notice);
    }

    [Fact]
    public async Task LateNotice_AfterNewRecallDialogOpened_IsDropped()
    {
        TaskCompletionSource<bool> confirmed = new();
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, confirmed.Task);
        f.Vm.BeginRecall(s_message);
        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        f.Vm.BeginRecall(Guid.Parse("01930000-0000-7000-8000-00000000d102"));
        confirmed.SetResult(false);

        Assert.Equal(string.Empty, f.Vm.Notice);
    }

    [Fact]
    public async Task LateNotice_AfterDismiss_IsDropped()
    {
        TaskCompletionSource<bool> confirmed = new();
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, confirmed.Task);
        f.Vm.BeginRecall(s_message);
        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        f.Vm.DismissNoticeCommand.Execute(null);
        confirmed.SetResult(false);

        Assert.Equal(string.Empty, f.Vm.Notice);
    }

    [Fact]
    public async Task LateNotice_AfterRoomSwitch_IsDropped()
    {
        TaskCompletionSource<bool> confirmed = new();
        Guid active = s_zalo;
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, confirmed.Task, () => active);
        f.Vm.BeginRecall(s_message);
        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        active = s_internal;
        confirmed.SetResult(false);

        Assert.Equal(string.Empty, f.Vm.Notice);
    }

    [Fact]
    public async Task LateNotice_DialogReplacedWhileRequestPending_IsDropped()
    {
        TaskCompletionSource<ChannelRecallResult> reply = new();
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, Task.FromResult(false), pending: reply.Task);
        f.Vm.BeginRecall(s_message);
        Task running = f.Vm.ConfirmRecallCommand.ExecuteAsync(null);

        f.Vm.BeginRecall(Guid.Parse("01930000-0000-7000-8000-00000000d102"));
        reply.SetResult(new ChannelRecallResult(OpStatus.Ok, Task.FromResult(false)));
        await running.ConfigureAwait(true);

        Assert.Equal(string.Empty, f.Vm.Notice);
    }

    [Fact]
    public async Task Notice_ForCurrentMessage_StillShown()
    {
        TaskCompletionSource<bool> confirmed = new();
        Fixture f = Fixture.Create(s_zalo, OpStatus.Ok, confirmed.Task);
        f.Vm.BeginRecall(s_message);
        await f.Vm.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        confirmed.SetResult(false);

        Assert.Equal(f.Loc.Get("ChannelRecallNotConfirmed"), f.Vm.Notice);
    }

    private sealed class Fixture
    {
        private Fixture(MessageActionsViewModel vm, IChatMessageActionWorkspaceSession chat, IChannelMessageRecallWorkspaceSession channel, LocalizationService loc)
        {
            this.Vm = vm;
            this.Chat = chat;
            this.Channel = channel;
            this.Loc = loc;
        }

        public MessageActionsViewModel Vm { get; }

        public IChatMessageActionWorkspaceSession Chat { get; }

        public IChannelMessageRecallWorkspaceSession Channel { get; }

        public LocalizationService Loc { get; }

        public static Fixture Create(Guid room, OpStatus status, Task<bool> confirmed, Func<Guid>? activeRoom = null, Task<ChannelRecallResult>? pending = null)
        {
            IChatMessageActionWorkspaceSession chat = Substitute.For<IChatMessageActionWorkspaceSession>();
            IChannelMessageRecallWorkspaceSession channel = Substitute.For<IChannelMessageRecallWorkspaceSession>();
            _ = channel.RecallChannelMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(pending ?? Task.FromResult(new ChannelRecallResult(status, confirmed)));
            LocalizationService loc = new();
            MessageActionsViewModel vm = new(chat, channel, loc, activeRoom ?? (() => room), id => id == s_zalo);
            return new Fixture(vm, chat, channel, loc);
        }
    }
}
