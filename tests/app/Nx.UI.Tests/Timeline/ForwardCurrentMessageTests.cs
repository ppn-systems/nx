// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Forwarding sends the message as the client holds it when it goes out, not as it was when the dialog opened.</summary>
/// <remarks>
/// A test that moves the clock runs on one thread: the timeline's sweep, posted from background work, then waits for the
/// test to await, so an ended row is still on the screen when the member acts on it.
/// </remarks>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class ForwardCurrentMessageTests
{
    private const string GoneKey = "ForwardSourceGoneNotice";
    private const string StoppedKey = "ForwardStoppedNotice";

    private static readonly Guid s_source = Guid.Parse("01930000-0000-7000-8000-00000000f001");
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000f002");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000f003");
    private static readonly Guid s_customer = Guid.Parse("01930000-0000-7000-8000-00000000f004");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000f100");
    private static readonly Guid s_page = Guid.Parse("01930000-0000-7000-8000-00000000f005");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000f200");
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RecalledWhileOpen_ClosesTheDialogAndSendsNothingToTheCustomer()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_customer);
            h.Modal.DescriptionText = "note";

            h.Push(h.Source with { IsRecalled = true, Body = string.Empty, ModSeq = 2 });

            Assert.False(h.Modal.IsOpen);
            Assert.Equal(string.Empty, h.Modal.SourcePreviewText);
            Assert.Equal(h.Loc.Get(GoneKey), h.Vm.ActionBanner.Text);
            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);
            Assert.Empty(h.Sent);
        }
    }

    [Fact]
    public async Task DeletedForMeWhileOpen_ClosesTheDialogAndSendsNothing()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);

            h.Entry.DeleteForMeCommand.Execute(null);

            Assert.False(h.Modal.IsOpen);
            Assert.Equal(h.Loc.Get(GoneKey), h.Vm.ActionBanner.Text);
            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);
            Assert.Empty(h.Sent);
        }
    }

    [SingleThreadFact]
    public async Task ExpiredWhileOpen_ClosesTheDialogAndSendsNothing()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(expiresAtUtc: s_now.AddMinutes(1)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);

            h.Time.Advance(TimeSpan.FromMinutes(2));

            Assert.False(h.Modal.IsOpen);
            Assert.Equal(h.Loc.Get(GoneKey), h.Vm.ActionBanner.Text);
            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);
            Assert.Empty(h.Sent);
        }
    }

    [SingleThreadFact]
    public async Task OwnDisappearingMessageWithoutAToldEnd_EndsByTheRoomSettingWhileOpen()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(disappearingSeconds: 60).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);

            h.Time.Advance(TimeSpan.FromMinutes(2));

            Assert.False(h.Modal.IsOpen);
            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);
            Assert.Empty(h.Sent);
        }
    }

    [SingleThreadFact]
    public async Task OwnDisappearingMessageAlreadyEnded_OpensNoDialogAndSendsNothingToTheCustomer()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(disappearingSeconds: 60).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Time.Advance(TimeSpan.FromMinutes(5));

            h.OpenShare();

            Assert.False(h.Modal.IsOpen);
            Assert.Equal(h.Loc.Get(GoneKey), h.Vm.ActionBanner.Text);
            h.Select(s_customer);
            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);
            Assert.Empty(h.Sent);
        }
    }

    [Fact]
    public async Task EditedWhileOpen_SendsTheCurrentText()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_customer);

            h.Push(h.Source with { Body = "corrected", IsEdited = true, ModSeq = 2 });

            Assert.True(h.Modal.IsOpen);
            Assert.Equal("corrected", h.Modal.SourcePreviewText);
            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);
            Assert.Equal([(s_customer, "corrected")], h.Sent);
        }
    }

    [Fact]
    public async Task RecalledBetweenTargets_StopsAndSaysSomeAlreadyHaveIt()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Select(s_second);
            h.AfterFirstSend = () => h.Push(h.Source with { IsRecalled = true, Body = string.Empty, ModSeq = 2 });

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal("original", Assert.Single(h.Sent).Body);
            Assert.False(h.Modal.IsOpen);
            Assert.Equal(h.Loc.Get(StoppedKey), h.Vm.ActionBanner.Text);
        }
    }

    [Fact]
    public async Task SharingBlockedBetweenTargets_Stops()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Select(s_second);
            h.AfterFirstSend = h.BlockSharing;

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            _ = Assert.Single(h.Sent);
            Assert.Equal(h.Loc.Get("SharingBlockedBanner"), h.Vm.ActionBanner.Text);
        }
    }

    [Fact]
    public async Task SourceRoomDroppedFromTheCache_SendsNothingAndSaysWhy()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);

            // Another room is open when the workspace is loaded again: the source room keeps no rows.
            await h.Vm.SelectRoomAsync(s_second, timeout.Token).ConfigureAwait(true);
            await h.Vm.SyncWorkspaceAsync(timeout.Token).ConfigureAwait(true);
            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Empty(h.Sent);
            Assert.False(h.Modal.IsOpen);
            Assert.Equal(h.Loc.Get(GoneKey), h.Vm.ActionBanner.Text);
        }
    }

    public static TheoryData<AppLocale> Languages => [AppLocale.Vietnamese, AppLocale.English];

    [Theory]
    [MemberData(nameof(Languages))]
    public async Task ContactCard_WithACustomerAmongTheTargets_SendsNothingAndSaysWhy(AppLocale cardLanguage)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(body: Card(cardLanguage)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Select(s_customer);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Empty(h.Sent);
            Assert.True(h.Modal.IsOpen);
            Assert.Equal("Chưa chuyển tiếp được vì danh thiếp đồng nghiệp không gửi cho khách hàng.", h.Vm.ActionBanner.Text);
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public async Task ContactCard_ToAnInternalRoomAlone_IsSent(AppLocale cardLanguage)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(body: Card(cardLanguage)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal([(s_first, Card(cardLanguage))], h.Sent);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task InternalNote_WithACustomerAmongTheTargets_SendsNothingAndSaysWhy(bool toAnotherCustomer, bool withAttachment)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(noteInACustomerConversation: true, withAttachment: withAttachment).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Select(toAnotherCustomer ? s_customer : s_source);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Empty(h.Sent);
            Assert.True(h.Modal.IsOpen);
            Assert.Equal("Chưa chuyển tiếp được vì ghi chú nội bộ không gửi cho khách hàng.", h.Vm.ActionBanner.Text);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InternalNote_ToAnInternalRoomAlone_IsSent(bool withAttachment)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(noteInACustomerConversation: true, withAttachment: withAttachment).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal([(s_first, "original")], h.Sent);
        }
    }

    [Fact]
    public async Task ContactCard_ForATargetThatLeftTheCache_SendsNothingAndSaysWhy()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(body: Card(AppLocale.Vietnamese)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Remove(s_first);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Empty(h.Sent);
            Assert.Equal("Chưa chuyển tiếp được vì danh thiếp đồng nghiệp không gửi cho khách hàng.", h.Vm.ActionBanner.Text);
        }
    }

    [Fact]
    public async Task EditedIntoACardBetweenTargets_StopsBeforeTheCustomer()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Select(s_customer);
            h.AfterFirstSend = () => h.Push(h.Source with { Body = Card(AppLocale.Vietnamese), IsEdited = true, ModSeq = 2 });

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal([(s_first, "original")], h.Sent);
            Assert.Equal("Chưa chuyển tiếp được vì danh thiếp đồng nghiệp không gửi cho khách hàng.", h.Vm.ActionBanner.Text);
        }
    }

    [Theory]
    [InlineData(2001, 4)]
    [InlineData(4, 2001)]
    public async Task TooLongForOneCustomer_SendsNothingToAnyoneAndKeepsTheDialog(int typed, int source)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(body: new string('s', source)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Select(s_customer);
            h.Select(s_page);
            h.Modal.DescriptionText = new string('t', typed);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Empty(h.Sent);
            Assert.True(h.Modal.IsOpen);
            Assert.Equal(new string('t', typed), h.Modal.DescriptionText);
            Assert.Equal("Tin nhắn quá dài: tối đa 2000 ký tự.", h.Vm.ActionBanner.Text);
        }
    }

    [Fact]
    public async Task ExactlyAtTheLimit_IsSent()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        string source = new('s', 2000);
        string typed = new('t', 2000);
        Harness h = await Harness.CreateAsync(body: source).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_page);
            h.Modal.DescriptionText = typed;

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal([(s_page, source), (s_page, typed)], h.Sent);
            Assert.False(h.Modal.IsOpen);
        }
    }

    [Theory]
    [InlineData(4000, true)]
    [InlineData(4001, false)]
    public async Task APlatformWithoutACapOfItsOwn_TakesTheGeneralLimit(int length, bool sent)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_customer);
            h.Modal.DescriptionText = new string('t', length);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal(sent ? 2 : 0, h.Sent.Count);
            Assert.Equal(sent ? string.Empty : "Tin nhắn quá dài: tối đa 4000 ký tự.", h.Vm.ActionBanner.Text);
        }
    }

    [Fact]
    public async Task DecomposedVietnamese_IsCountedAndSentComposed()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        string decomposed = string.Concat(Enumerable.Repeat("a\u0301", 2000));
        Harness h = await Harness.CreateAsync(body: decomposed).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_page);
            h.Modal.DescriptionText = decomposed;

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            string composed = new('\u00E1', 2000);
            Assert.Equal([(s_page, composed), (s_page, composed)], h.Sent);
        }
    }

    [Fact]
    public async Task ACustomerThatLeftTheCache_IsHeldToTheSmallestLimit()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_customer);
            h.Modal.DescriptionText = new string('t', 2001);
            h.Remove(s_customer);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Empty(h.Sent);
            Assert.Equal("Tin nhắn quá dài: tối đa 2000 ký tự.", h.Vm.ActionBanner.Text);
        }
    }

    [Theory]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    public async Task ATypedTextForAnInternalRoom_TakesTheChatLimit(int length, bool sent)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Modal.DescriptionText = new string('t', length);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal(sent ? 2 : 0, h.Sent.Count);
            Assert.Equal(!sent, h.Modal.IsOpen);
            Assert.Equal(sent ? string.Empty : "Lời nhắn quá dài nên chưa chuyển tiếp được.", h.Vm.ActionBanner.Text);
        }
    }

    [Fact]
    public async Task EditedTooLongBetweenTargets_StopsBeforeTheCustomer()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Select(s_page);
            h.AfterFirstSend = () => h.Push(h.Source with { Body = new string('s', 2001), IsEdited = true, ModSeq = 2 });

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal([(s_first, "original")], h.Sent);
            Assert.Equal("Tin nhắn quá dài: tối đa 2000 ký tự.", h.Vm.ActionBanner.Text);
        }
    }

    public static TheoryData<string> Tokens =>
    [
        "[call.missed]", "[call.answered]", "[unsupported]", "[chat.photo]", "[chat.gif]", "[chat.video.msg]", "[share.file]",
        "[chat.voice]", "[sticker]", "[link]",
    ];

    [Theory]
    [MemberData(nameof(Tokens))]
    public async Task APlaceholderWithoutAFile_OffersNoForwarding_AndNoDialogOpens(string token)
    {
        Harness h = await Harness.CreateAsync(body: token, fromACustomerConversation: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry.CanShare);

            h.OpenShare();

            Assert.False(h.Modal.IsOpen);
        }
    }

    [Fact]
    public async Task APlaceholderWithAStoredFile_OffersNoForwarding_AndNoDialogOpens()
    {
        Harness h = await Harness.CreateAsync(body: "[share.file]", fromACustomerConversation: true, storedFile: s_page).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry.CanShare);

            h.OpenShare();

            Assert.False(h.Modal.IsOpen);
        }
    }

    [Fact]
    public async Task ATokenTypedInAnInternalRoom_IsForwardedAsTyped()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(body: "[unsupported]").ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal([(s_first, "[unsupported]")], h.Sent);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BecomingAPlaceholderWhileOpen_SendsNothingAndSaysWhy(bool toACustomer)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(fromACustomerConversation: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(toACustomer ? s_customer : s_first);
            h.Modal.DescriptionText = "note";
            h.Push(h.Source with { Body = "[unsupported]", IsEdited = true, ModSeq = 2 });

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Empty(h.Sent);
            Assert.True(h.Modal.IsOpen);
            Assert.Equal("Chưa chuyển tiếp được vì tin này không có nội dung để gửi đi.", h.Vm.ActionBanner.Text);
        }
    }

    [Fact]
    public async Task BecomingAPlaceholderBetweenTargets_Stops()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        Harness h = await Harness.CreateAsync(fromACustomerConversation: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenShare();
            h.Select(s_first);
            h.Select(s_second);
            h.AfterFirstSend = () => h.Push(h.Source with { Body = "[unsupported]", IsEdited = true, ModSeq = 2 });

            await h.ConfirmAsync(timeout.Token).ConfigureAwait(true);

            Assert.Equal([(s_first, "original")], h.Sent);
            // The first target has the message, so "not forwarded" would be untrue.
            Assert.Equal(h.Loc.Get(StoppedKey), h.Vm.ActionBanner.Text);
        }
    }

    private static string Card(AppLocale language)
        => new LocalizationService { Locale = language }.ContactCardPrefix + " Tùng (tung@truong.example)";

    private static ConversationRoomItem Room(Guid id, string title, ChannelKind? channel = null, int disappearingSeconds = 0)
        => new()
        {
            RoomId = id,
            Section = channel is null ? WorkspaceSection.InternalChat : WorkspaceSection.Omnichannel,
            Kind = channel is null ? ConversationKind.PublicChannel : ConversationKind.ExternalCustomer,
            ExternalChannel = channel,
            Title = title,
            MyRole = RoomMemberRole.Owner,
            LastActivityAtUtc = s_now,
            DisappearingSeconds = disappearingSeconds,
        };

    private sealed class Harness
    {
        private readonly IWorkspaceSession _session;

        private Harness(IWorkspaceSession session, WorkspaceViewModel vm, FakeTimeProvider time, LocalizationService loc, ChatMessageItem source)
        {
            _session = session;
            this.Vm = vm;
            this.Time = time;
            this.Loc = loc;
            this.Source = source;
        }

        public WorkspaceViewModel Vm { get; }

        public FakeTimeProvider Time { get; }

        public LocalizationService Loc { get; }

        public ChatMessageItem Source { get; }

        public List<(Guid RoomId, string Body)> Sent { get; } = [];

        public Action? AfterFirstSend { get; set; }

        public ShareMessageModalViewModel Modal => this.Vm.MessageTimeline.ShareModal;

        public MessageEntryViewModel Entry
            => this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == s_message);

        public void OpenShare() => this.Entry.ShareCommand.Execute(null);

        public void Select(Guid roomId) => this.Modal.FilteredTargets.Single(t => t.RoomId == roomId).IsSelected = true;

        public Task ConfirmAsync(CancellationToken ct) => this.Modal.ConfirmShareCommand.ExecuteAsync(null).WaitAsync(ct);

        public void Remove(Guid roomId) => _session.RoomRemoved += Raise.Event<Action<Guid, bool>>(roomId, false);

        public void Push(ChatMessageItem message) => _session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message);

        public void BlockSharing()
        {
            IReadOnlyList<ConversationRoomItem> blocked = [Room(s_source, "source") with { IsSharingBlocked = true }];
            _session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(blocked);
        }

        public static async Task<Harness> CreateAsync(
            DateTimeOffset? expiresAtUtc = null,
            int disappearingSeconds = 0,
            string body = "original",
            bool noteInACustomerConversation = false,
            bool withAttachment = false,
            bool fromACustomerConversation = false,
            Guid storedFile = default)
        {
            IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
            _ = session.Account.Returns(new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
                OrganizationName = "Organization",
                OrganizationSlug = "organization",
                MemberId = s_me,
                DisplayName = "Tôi",
            });
            ChatMessageItem source = new()
            {
                MessageId = s_message,
                RoomId = s_source,
                RoomSeq = 1,
                SenderId = s_me,
                SenderName = "Tôi",
                IsMine = true,
                Body = body,
                IsInternalNote = noteInACustomerConversation,
                Attachment = withAttachment || storedFile != Guid.Empty
                    ? new ChatAttachmentPreview { ObjectId = storedFile, FileName = "a.txt", FileSizeLabel = "1 KB", PreviewTitle = "a.txt", PreviewSummary = "a.txt" }
                    : null,
                CreatedAtUtc = s_now,
                ExpiresAtUtc = expiresAtUtc,
                ModSeq = 1,
            };
            List<ConversationRoomItem> rooms =
            [
                Room(s_source, "source", noteInACustomerConversation || fromACustomerConversation ? ChannelKind.ZaloPersonal : null, disappearingSeconds) with { LastSeq = 1, LastReadSeq = 1 },
                Room(s_first, "first"),
                Room(s_second, "second"),
                Room(s_customer, "customer", ChannelKind.ZaloPersonal),
                Room(s_page, "page", ChannelKind.FacebookPage),
            ];
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
            _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>(call.ArgAt<Guid>(0) == s_source ? [source] : []));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            _ = session.HideMessageForMeAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
            FakeTimeProvider time = new(s_now);
            LocalizationService loc = new();
            IUIDispatcher dispatcher = SingleThreadContext.OfCurrentThread is null ? new SynchronousUIDispatcher() : new SingleThreadUIDispatcher();
            WorkspaceViewModel vm = new(session, dispatcher, loc, Substitute.For<IFilePickerService>(), time);
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_source).ConfigureAwait(true);
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            Harness harness = new(session, vm, time, loc, source);
            _ = session.SendMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>())
                .Returns(call =>
                {
                    harness.Sent.Add((call.ArgAt<Guid>(0), call.ArgAt<string>(2)));
                    if (harness.Sent.Count == 1)
                    {
                        harness.AfterFirstSend?.Invoke();
                    }

                    return Task.FromResult(source with
                    {
                        MessageId = Guid.CreateVersion7(),
                        ClientMessageId = call.ArgAt<Guid>(1),
                        RoomId = call.ArgAt<Guid>(0),
                        Body = call.ArgAt<string>(2),
                        ExpiresAtUtc = null,
                    });
                });
            return harness;
        }
    }
}
