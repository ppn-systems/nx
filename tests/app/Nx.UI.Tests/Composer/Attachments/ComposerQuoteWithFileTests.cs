// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Contacts;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>
/// No platform takes a quote and a file in one message, so the composer of a customer conversation holds them back and
/// says why, instead of failing the message after the input is gone.
/// </summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ComposerQuoteWithFileTests
{
    private static readonly Guid s_internal = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_customer = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 13, 15, 0, TimeSpan.Zero);
    private static readonly QuoteReplyPreview s_quote = new(Guid.Parse("01930000-0000-7000-8000-00000000e003"), "Lan", "giá bao nhiêu");

    public enum Source
    {
        Picker,
        Paste,
        Drop,
    }

    [Theory]
    [InlineData(Source.Picker, false)]
    [InlineData(Source.Paste, false)]
    [InlineData(Source.Drop, false)]
    [InlineData(Source.Picker, true)]
    [InlineData(Source.Paste, true)]
    [InlineData(Source.Drop, true)]
    public Task ACustomerConversation_HoldsBoth_InEitherOrder(Source source, bool quoteFirst) => RunAsync(async h =>
    {
        MessageComposerViewModel composer = h.Vm.MessageComposer;
        composer.ComposerText = "gửi bạn";
        if (quoteFirst)
        {
            composer.ActiveQuoteReply = s_quote;
            await h.AddAsync(source).ConfigureAwait(true);
        }
        else
        {
            await h.AddAsync(source).ConfigureAwait(true);
            Assert.True(composer.CanSendMessage);
            h.Changed.Clear();
            composer.ActiveQuoteReply = s_quote;
            Assert.Contains(nameof(MessageComposerViewModel.IsSendBlocked), h.Changed);
            Assert.Contains(nameof(MessageComposerViewModel.SendUnavailableText), h.Changed);
            Assert.Contains(nameof(MessageComposerViewModel.CanSendMessage), h.Changed);
            Assert.Contains(nameof(MessageComposerViewModel.CanSubmitComposer), h.Changed);
        }

        Assert.True(composer.IsSendBlocked);
        Assert.False(composer.CanSendMessage);
        Assert.False(composer.CanSubmitComposer);
        Assert.True(composer.IsComposerInputEnabled);
        Assert.Equal(h.Loc.Get("OmnichannelQuoteWithFileText"), composer.SendUnavailableText);

        await composer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal("gửi bạn", composer.ComposerText);
        Assert.Equal(s_quote, composer.ActiveQuoteReply);
        Assert.True(composer.Attachments.HasPendingAttachment);
        _ = await h.Session.Attachments.DidNotReceiveWithAnyArgs().SendAttachmentMessageAsync(default, default, default!, default!, default, default!, default).ConfigureAwait(true);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RemovingEitherOne_FreesSending(bool removeTheFile) => RunAsync(async h =>
    {
        MessageComposerViewModel composer = h.Vm.MessageComposer;
        composer.ComposerText = "gửi bạn";
        composer.ActiveQuoteReply = s_quote;
        await h.AddAsync(Source.Picker).ConfigureAwait(true);
        h.Changed.Clear();

        if (removeTheFile)
        {
            composer.Attachments.ClearPendingAttachmentCommand.Execute(null);
        }
        else
        {
            composer.CancelQuoteReplyCommand.Execute(null);
        }

        Assert.Contains(nameof(MessageComposerViewModel.IsSendBlocked), h.Changed);
        Assert.False(composer.IsSendBlocked);
        Assert.True(composer.CanSendMessage);
    });

    [Fact]
    public Task AnInternalRoom_IsNeverHeld() => RunAsync(async h =>
    {
        await h.Vm.SelectRoomAsync(s_internal).ConfigureAwait(true);
        MessageComposerViewModel composer = h.Vm.MessageComposer;
        composer.ActiveQuoteReply = s_quote;
        await h.AddAsync(Source.Picker).ConfigureAwait(true);

        Assert.False(composer.IsSendBlocked);
        Assert.True(composer.CanSendMessage);
    });

    [Fact]
    public Task ADraftThatComesBack_IsHeldInTheCustomerConversation_AndNotInAnInternalRoom() => RunAsync(async h =>
    {
        MessageComposerViewModel composer = h.Vm.MessageComposer;
        composer.ComposerText = "gửi bạn";
        composer.ActiveQuoteReply = s_quote;
        await h.AddAsync(Source.Picker).ConfigureAwait(true);

        await h.Vm.SelectRoomAsync(s_internal).ConfigureAwait(true);
        Assert.False(composer.IsSendBlocked);
        composer.ComposerText = "nội bộ";
        composer.ActiveQuoteReply = s_quote;
        await h.AddAsync(Source.Picker).ConfigureAwait(true);
        Assert.True(composer.CanSendMessage);

        await h.Vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
        Assert.Equal("gửi bạn", composer.ComposerText);
        Assert.Equal(s_quote, composer.ActiveQuoteReply);
        Assert.True(composer.Attachments.HasPendingAttachment);
        Assert.True(composer.IsSendBlocked);
        Assert.False(composer.CanSendMessage);
        Assert.False(composer.CanSubmitComposer);
        Assert.Equal(h.Loc.Get("OmnichannelQuoteWithFileText"), composer.SendUnavailableText);

        await h.Vm.SelectRoomAsync(s_internal).ConfigureAwait(true);
        Assert.Equal("nội bộ", composer.ComposerText);
        Assert.Equal(s_quote, composer.ActiveQuoteReply);
        Assert.True(composer.Attachments.HasPendingAttachment);
        Assert.False(composer.IsSendBlocked);
        Assert.True(composer.CanSendMessage);
    });

    [Fact]
    public Task ANote_IsNotTold() => RunAsync(async h =>
    {
        MessageComposerViewModel composer = h.Vm.MessageComposer;
        composer.ActiveQuoteReply = s_quote;
        await h.AddAsync(Source.Picker).ConfigureAwait(true);

        composer.SetInternalNoteModeCommand.Execute(null);

        Assert.False(composer.IsSendBlocked);
    });

    [Fact]
    public Task AnAccountThatCannotSend_StaysTheReasonShown() => RunAsync(async h =>
    {
        MessageComposerViewModel composer = h.Vm.MessageComposer;
        composer.ActiveQuoteReply = s_quote;
        await h.AddAsync(Source.Picker).ConfigureAwait(true);

        Assert.Equal(h.Loc.Get("OmnichannelSendUnavailableText"), composer.SendUnavailableText);
    }, room => room with { IsExternalSendUnavailable = true });

    [Fact]
    public Task AClosedReplyWindow_StaysTheReasonShown() => RunAsync(async h =>
    {
        MessageComposerViewModel composer = h.Vm.MessageComposer;
        composer.ActiveQuoteReply = s_quote;
        await h.AddAsync(Source.Picker).ConfigureAwait(true);

        Assert.Equal(h.Loc.Get("OmnichannelReplyWindowClosedText"), composer.SendUnavailableText);
    }, room => room with { ReplyDeadlineUtc = s_now.AddMinutes(-1) });

    private static async Task RunAsync(Func<Harness, Task> body, Func<ConversationRoomItem, ConversationRoomItem>? customer = null)
    {
        Harness harness = new(customer ?? (static room => room));
        WorkspaceViewModel vm = harness.Vm;
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
            vm.MessageComposer.PropertyChanged += harness.OnChanged;
            await body(harness).ConfigureAwait(true);
        }
    }

    private sealed class Harness
    {
        private readonly FakeFilePickerService _picker = new();
        public Harness(Func<ConversationRoomItem, ConversationRoomItem> change)
        {
            ConversationRoomItem internalRoom = new()
            {
                RoomId = s_internal,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "Nhóm",
                LastSeq = 1,
                LastActivityAtUtc = s_now,
            };
            ConversationRoomItem customerRoom = new()
            {
                RoomId = s_customer,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = ChannelKind.FacebookPage,
                Title = "Lan",
                LastSeq = 1,
                LastActivityAtUtc = s_now,
            };

            this.Session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
            IReadOnlyList<ConversationRoomItem> rooms = [internalRoom, change(customerRoom)];
            _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = this.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            _ = this.Session.Presence.Returns(Substitute.For<IRoomPresenceSource>());
            this.Vm = new WorkspaceViewModel(
                this.Session,
                new FakeSynchronousUIDispatcher(),
                this.Loc,
                _picker,
                new FakeTimeProvider(s_now),
                clipboardMediaProvider: () => Task.FromResult<IReadOnlyList<PickedMediaFile>>([Photo()]));
        }

        public IWorkspaceSession Session { get; }

        public WorkspaceViewModel Vm { get; }

        public LocalizationService Loc { get; } = new();

        public List<string> Changed { get; } = [];

        public void OnChanged(object? sender, PropertyChangedEventArgs e) => this.Changed.Add(e.PropertyName!);

        public async Task AddAsync(Source source)
        {
            ComposerAttachmentTrayViewModel tray = this.Vm.MessageComposer.Attachments;
            switch (source)
            {
                case Source.Picker:
                    _picker.NextFiles.Clear();
                    _picker.NextFiles.Add(Photo());
                    await tray.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
                    break;
                case Source.Paste:
                    _ = await tray.TryPasteMediaFromClipboardAsync().ConfigureAwait(true);
                    break;
                case Source.Drop:
                    _ = await tray.TryAttachAsync(() => Task.FromResult<IReadOnlyList<PickedMediaFile>>([Photo()])).ConfigureAwait(true);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(source));
            }

            Assert.True(tray.HasPendingAttachment);
        }

        private static PickedMediaFile Photo() => ContactAndManagementBehaviourTests.File("a.png", "image/png");
    }
}
