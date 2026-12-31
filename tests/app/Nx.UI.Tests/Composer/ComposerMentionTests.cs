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
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Storage.LocalStore;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>Composer <c>@</c> mention resolution, autocomplete and send flow (prompt 169).</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class ComposerMentionTests
{
    internal static readonly Guid Me = Guid.Parse("01930000-0000-7000-8000-00000000a100");
    internal static readonly Guid Room = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    internal static readonly Guid OtherRoom = Guid.Parse("01930000-0000-7000-8000-00000000a002");
    internal static readonly DateTimeOffset Now = new(2026, 12, 19, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PickedMemberWithTokenKept_PickedMemberWithTokenDeleted_IsDropped()
    {
        ConversationMemberItem a = Member(1, "Nguyễn Văn A");
        ConversationMemberItem b = Member(2, "Đinh Văn B");
        MentionHarness h = await MentionHarness.CreateAsync(members: [a, b]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@Nguyễn";
            h.Vm.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(h.Vm.MessageComposer.Autocomplete.Suggestions.Single(s => s.TargetMemberId == a.MemberId));
            h.Vm.MessageComposer.ComposerText += "@";
            h.Vm.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(h.Vm.MessageComposer.Autocomplete.Suggestions.Single(s => s.TargetMemberId == b.MemberId));
            Assert.Equal("@Nguyễn Văn A @Đinh Văn B ", h.Vm.MessageComposer.ComposerText);

            h.Vm.MessageComposer.ComposerText = "@Nguyễn Văn A xin chào";
            await h.SendAsync().ConfigureAwait(true);

            Assert.Equal([a.MemberId], h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task ReplyToAMember_WritesTheirNameAndLeavesNoListOpen()
    {
        ConversationMemberItem a = Member(1, "Nguyễn Văn A");
        ChatMessageItem theirs = new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = Room,
            RoomSeq = 4,
            ClientMessageId = Guid.CreateVersion7(),
            SenderId = a.MemberId,
            SenderName = a.DisplayName,
            Body = "xin chào",
            CreatedAtUtc = Now,
        };
        MentionHarness h = await MentionHarness.CreateAsync(members: [a, Member(2, "Đinh Văn B")], messages: [theirs]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single().ReplyCommand.Execute(null);

            Assert.Equal("@Nguyễn Văn A ", h.Vm.MessageComposer.ComposerText);
            Assert.False(h.Vm.MessageComposer.Autocomplete.HasSuggestions);
            Assert.Empty(h.Vm.MessageComposer.Autocomplete.Suggestions);
            await h.SendAsync().ConfigureAwait(true);
            Assert.Equal([a.MemberId], h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task StalePickedShortToken_DoesNotMatchAsPrefixOfLongerMembersToken()
    {
        ConversationMemberItem shortName = Member(1, "Anh");
        ConversationMemberItem longName = Member(2, "Anh Tuấn");
        MentionHarness h = await MentionHarness.CreateAsync(members: [shortName, longName]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@Anh";
            h.Vm.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(h.Vm.MessageComposer.Autocomplete.Suggestions.Single(s => s.TargetMemberId == shortName.MemberId));
            h.Vm.MessageComposer.ComposerText = "@A";
            h.Vm.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(h.Vm.MessageComposer.Autocomplete.Suggestions.Single(s => s.TargetMemberId == longName.MemberId));
            Assert.Equal("@Anh Tuấn ", h.Vm.MessageComposer.ComposerText);
            await h.SendAsync().ConfigureAwait(true);

            Assert.Equal([longName.MemberId], h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task DecomposedVietnameseText_StillResolvesTheNfcDisplayName()
    {
        ConversationMemberItem a = Member(1, "Nguyễn Văn A");
        MentionHarness h = await MentionHarness.CreateAsync(members: [a]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@Nguyễn Văn A".Normalize(System.Text.NormalizationForm.FormD);
            await h.SendAsync().ConfigureAwait(true);

            Assert.Equal([a.MemberId], h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task TypedFullNameWithoutPicking_ResolvesWhenUnique()
    {
        ConversationMemberItem a = Member(1, "Nguyễn Văn A");
        MentionHarness h = await MentionHarness.CreateAsync(members: [a, Member(2, "Đinh Văn B")]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "Chào @nguyễn văn a, họp nhé";
            await h.SendAsync().ConfigureAwait(true);

            Assert.Equal([a.MemberId], h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task TypedAmbiguousDisplayName_ResolvesNobody()
    {
        MentionHarness h = await MentionHarness.CreateAsync(members: [Member(1, "Anh"), Member(2, "Anh")]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@Anh ơi";
            await h.SendAsync().ConfigureAwait(true);

            Assert.Empty(h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task ShortNameDoesNotMentionLongerNamedMember()
    {
        ConversationMemberItem longName = Member(2, "Anh Tuấn");
        MentionHarness h = await MentionHarness.CreateAsync(members: [Member(1, "Anh"), longName]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@Anh Tuấn nhé";
            await h.SendAsync().ConfigureAwait(true);

            Assert.Equal([longName.MemberId], h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task TwoMembersSameNameOnlyPickedOneIsSent()
    {
        ConversationMemberItem first = Member(1, "Minh");
        MentionHarness h = await MentionHarness.CreateAsync(members: [first, Member(2, "Minh")]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@m";
            h.Vm.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(h.Vm.MessageComposer.Autocomplete.Suggestions.First(s => s.TargetMemberId == first.MemberId));
            await h.SendAsync().ConfigureAwait(true);

            Assert.Equal([first.MemberId], h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task AtAllToken_SetsMentionAllInGroupRoom_NotInDirectOrOmnichannelRoom()
    {
        MentionHarness group = await MentionHarness.CreateAsync(members: [Member(1, "Lan")]).ConfigureAwait(true);
        await using (group.Vm.ConfigureAwait(true))
        {
            group.Vm.MessageComposer.ComposerText = "@all họp lúc 9h";
            await group.SendAsync().ConfigureAwait(true);
            Assert.True(group.Sent.Single().MentionAll);
        }

        MentionHarness direct = await MentionHarness.CreateAsync(ConversationKind.Direct, members: [Member(1, "Lan")]).ConfigureAwait(true);
        await using (direct.Vm.ConfigureAwait(true))
        {
            direct.Vm.MessageComposer.ComposerText = "@all họp lúc 9h";
            await direct.SendAsync().ConfigureAwait(true);
            Assert.False(direct.Sent.Single().MentionAll);
        }

        MentionHarness omni = await MentionHarness.CreateAsync(members: [Member(1, "Lan")]).ConfigureAwait(true);
        await using (omni.Vm.ConfigureAwait(true))
        {
            omni.Vm.Room.IsOmnichannelRoom = true;
            omni.Vm.MessageComposer.ComposerText = "@all họp lúc 9h";
            await omni.SendAsync().ConfigureAwait(true);
            Assert.False(omni.Sent.Single().MentionAll);
        }
    }

    private static List<ConversationMemberItem> Roster(int count)
        => [.. Enumerable.Range(1, count).Select(i => Member(i, "Tên" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)))];

    private static string Tokens(IEnumerable<ConversationMemberItem> members) => string.Join(' ', members.Select(m => "@" + m.DisplayName));

    [Fact]
    public async Task ExactlyFiftyMentions_Send_AllFiftyIdsInOrder()
    {
        List<ConversationMemberItem> members = Roster(60);
        MentionHarness h = await MentionHarness.CreateAsync(members: members).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = Tokens(members.Take(50));
            Assert.True(h.Vm.MessageComposer.CanSendMessage);
            Assert.Equal(string.Empty, h.Vm.MessageComposer.Autocomplete.MentionLimitText);
            await h.SendAsync().ConfigureAwait(true);

            Assert.Equal(members.Take(50).Select(m => m.MemberId), h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task FiftyOneMentions_SendIsRefused_DraftKept_NoticeShown()
    {
        List<ConversationMemberItem> members = Roster(60);
        MentionHarness h = await MentionHarness.CreateAsync(members: members).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            string draft = Tokens(members.Take(51));
            List<string?> raised = [];
            h.Vm.MessageComposer.Autocomplete.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
            h.Vm.MessageComposer.ComposerText = draft;
            Assert.Contains("MentionLimitText", raised);
            await h.SendAsync().ConfigureAwait(true);

            Assert.Empty(h.Sent);
            Assert.Equal(draft, h.Vm.MessageComposer.ComposerText);
            Assert.False(h.Vm.MessageComposer.CanSendMessage);
            Assert.Equal(new LocalizationService().Format("MentionLimitExceededFormat", 50), h.Vm.MessageComposer.Autocomplete.MentionLimitText);
        }
    }

    [Fact]
    public async Task FiftyOneMentions_RemovingOneToken_ClearsNoticeAndEnablesSend()
    {
        List<ConversationMemberItem> members = Roster(60);
        MentionHarness h = await MentionHarness.CreateAsync(members: members).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = Tokens(members.Take(51));
            Assert.False(h.Vm.MessageComposer.CanSendMessage);

            h.Vm.MessageComposer.ComposerText = Tokens(members.Take(50));
            Assert.Equal(string.Empty, h.Vm.MessageComposer.Autocomplete.MentionLimitText);
            Assert.True(h.Vm.MessageComposer.CanSendMessage);
            await h.SendAsync().ConfigureAwait(true);
            Assert.Equal(50, h.Sent.Single().MentionIds.Count);
        }
    }

    [Fact]
    public async Task DuplicateAndSelfMentions_DoNotCountTowardTheCap()
    {
        List<ConversationMemberItem> members = Roster(60);
        MentionHarness h = await MentionHarness.CreateAsync(members: [.. members, new ConversationMemberItem { MemberId = Me, DisplayName = "Tôi" }]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = Tokens(members.Take(50)) + " " + Tokens(members.Take(5)) + " @Tôi";
            Assert.Equal(string.Empty, h.Vm.MessageComposer.Autocomplete.MentionLimitText);
            Assert.True(h.Vm.MessageComposer.CanSendMessage);
            await h.SendAsync().ConfigureAwait(true);

            Assert.Equal(members.Take(50).Select(m => m.MemberId), h.Sent.Single().MentionIds);
        }
    }

    [Fact]
    public async Task OmnichannelRoom_MentionLimit_StillEvaluatedLikeSend()
    {
        List<ConversationMemberItem> members = Roster(60);
        MentionHarness h = await MentionHarness.CreateAsync(members: members).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.Room.IsOmnichannelRoom = true;
            h.Vm.MessageComposer.ComposerText = Tokens(members.Take(51));

            Assert.False(h.Vm.MessageComposer.CanSendMessage);
            Assert.NotEqual(string.Empty, h.Vm.MessageComposer.Autocomplete.MentionLimitText);
        }
    }

    [Fact]
    public async Task SendFlow_PassesIdsAndMentionAllToSession()
    {
        ConversationMemberItem lan = Member(1, "Lan");
        MentionHarness h = await MentionHarness.CreateAsync(members: [lan, Member(2, "Mai")]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@a";
            ComposerSuggestionItemViewModel first = h.Vm.MessageComposer.Autocomplete.Suggestions.First();
            Assert.Equal(ComposerSuggestionKind.MentionAll, first.Kind);
            h.Vm.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(first);
            Assert.Equal("@all ", h.Vm.MessageComposer.ComposerText);
            h.Vm.MessageComposer.ComposerText += "@La";
            h.Vm.MessageComposer.Autocomplete.ApplySuggestionCommand.Execute(h.Vm.MessageComposer.Autocomplete.Suggestions.Single());
            await h.SendAsync().ConfigureAwait(true);

            SentCall call = h.Sent.Single();
            Assert.True(call.MentionAll);
            Assert.Equal([lan.MemberId], call.MentionIds);
        }
    }

    [Fact]
    public async Task SocketSession_ForwardsMentionAllToSocket()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Guid clientId = Guid.NewGuid();
        _ = socket.Messages.SendMessageAsync(default, default, default!, default, default, default, default, default)
            .ReturnsForAnyArgs(new SendMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 7, 1_700_000_000_000));
        SocketWorkspaceSession session = new(
            new ServerAccountDescriptor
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
                MemberId = Me,
                DisplayName = "Tôi",
            },
            socket,
            localStore: new InMemoryLocalWorkspaceStore("0123456789abcdef"));
        await using (session.ConfigureAwait(true))
        {
            Guid mentioned = Guid.NewGuid();
            ChatMessageItem sent = await session.SendMessageAsync(Room, clientId, "@all @x", null, false, [mentioned], true, []).ConfigureAwait(true);

            Assert.True(sent.MentionAll);
            Assert.Equal([mentioned], sent.MentionedMemberIds);
            _ = await socket.Messages.Received(1).SendMessageAsync(
                Room, clientId, "@all @x", null, Arg.Is<Guid[]?>(g => g != null && g.Length == 1 && g[0] == mentioned), true, Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Autocomplete_Unaccented_ngu_MatchesNguyen_AndDj_MatchesDinhViaDStroke()
    {
        MentionHarness h = await MentionHarness.CreateAsync(members: [Member(1, "Nguyễn Văn A"), Member(2, "Đinh Văn B"), Member(3, "Lê Hoa")]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@ngu";
            Assert.Equal("Nguyễn Văn A", h.Vm.MessageComposer.Autocomplete.Suggestions.First().Title);

            h.Vm.MessageComposer.ComposerText = "@dinh";
            Assert.Equal("Đinh Văn B", h.Vm.MessageComposer.Autocomplete.Suggestions.First().Title);
        }
    }

    [Fact]
    public async Task Autocomplete_WordPrefixOnly_AnDoesNotMatchMiddleOfVan()
    {
        MentionHarness h = await MentionHarness.CreateAsync(members: [Member(1, "Nguyễn Văn Bình")]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@an";
            Assert.DoesNotContain(h.Vm.MessageComposer.Autocomplete.Suggestions, static s => s.Kind == ComposerSuggestionKind.Mention);

            h.Vm.MessageComposer.ComposerText = "@van";
            Assert.Contains(h.Vm.MessageComposer.Autocomplete.Suggestions, static s => s.Kind == ComposerSuggestionKind.Mention);
        }
    }

    [Fact]
    public async Task Autocomplete_OrdersWholeNamePrefixBeforeWordPrefix_CapsAtEight_ExcludesSelf()
    {
        List<ConversationMemberItem> members =
        [
            Member(1, "Hoàng Bình"),
            Member(2, "Bình An"),
            .. Enumerable.Range(3, 12).Select(i => Member(i, "Bình " + (char)('A' + i))),
            new() { MemberId = Me, DisplayName = "Bình Tôi" },
        ];
        MentionHarness h = await MentionHarness.CreateAsync(members: members).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "@binh";
            Assert.Equal(8, h.Vm.MessageComposer.Autocomplete.Suggestions.Count(static s => s.Kind == ComposerSuggestionKind.Mention));
            Assert.DoesNotContain(h.Vm.MessageComposer.Autocomplete.Suggestions, static s => s.TargetMemberId == Me);
            Assert.DoesNotContain(h.Vm.MessageComposer.Autocomplete.Suggestions, static s => s.Title == "Hoàng Bình");
            Assert.Equal("Bình An", h.Vm.MessageComposer.Autocomplete.Suggestions.First().Title);

            h.Vm.MessageComposer.ComposerText = "@hoang";
            Assert.Equal("Hoàng Bình", h.Vm.MessageComposer.Autocomplete.Suggestions.Single().Title);

            // a word-prefix match ranks after a whole-name prefix
            h.Vm.MessageComposer.ComposerText = "@b";
            string[] titles = [.. h.Vm.MessageComposer.Autocomplete.Suggestions.Select(static s => s.Title)];
            Assert.StartsWith("Bình", titles[0], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Autocomplete_AtAllOfferedInGroupRoom_NotInDirectRoom_AndAppliesAsMentionAllSuggestion()
    {
        MentionHarness group = await MentionHarness.CreateAsync(members: [Member(1, "Lan")]).ConfigureAwait(true);
        await using (group.Vm.ConfigureAwait(true))
        {
            group.Vm.MessageComposer.ComposerText = "@a";
            ComposerSuggestionItemViewModel all = group.Vm.MessageComposer.Autocomplete.Suggestions.First();
            Assert.Equal(ComposerSuggestionKind.MentionAll, all.Kind);
            Assert.Equal("@all", all.ReplacementText);
            group.Vm.MessageComposer.ComposerText = "@";
            Assert.Equal(ComposerSuggestionKind.MentionAll, group.Vm.MessageComposer.Autocomplete.Suggestions.First().Kind);
            group.Vm.MessageComposer.ComposerText = "@l";
            Assert.DoesNotContain(group.Vm.MessageComposer.Autocomplete.Suggestions, static s => s.Kind == ComposerSuggestionKind.MentionAll);
        }

        MentionHarness direct = await MentionHarness.CreateAsync(ConversationKind.Direct, members: [Member(1, "Alan")]).ConfigureAwait(true);
        await using (direct.Vm.ConfigureAwait(true))
        {
            direct.Vm.MessageComposer.ComposerText = "@a";
            Assert.DoesNotContain(direct.Vm.MessageComposer.Autocomplete.Suggestions, static s => s.Kind == ComposerSuggestionKind.MentionAll);
        }
    }

    [Fact]
    public async Task Autocomplete_EmailLikeTextBeforeAt_DoesNotTrigger()
    {
        MentionHarness h = await MentionHarness.CreateAsync(members: [Member(1, "Bình")]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "a@b";
            Assert.False(h.Vm.MessageComposer.Autocomplete.HasSuggestions);
        }
    }

    [Fact]
    public async Task Autocomplete_DisabledByPreference_ReturnsNothing()
    {
        MentionHarness h = await MentionHarness.CreateAsync(members: [Member(1, "Bình")]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.ApplyPreferences(new UserPreferences { EnableMentionSuggestions = false });
            h.Vm.MessageComposer.ComposerText = "@b";
            Assert.False(h.Vm.MessageComposer.Autocomplete.HasSuggestions);
        }
    }

    internal static ConversationMemberItem Member(int n, string name)
        => new() { MemberId = Guid.Parse($"01930000-0000-7000-8000-{n:x12}"), DisplayName = name };

    internal sealed record SentCall(IReadOnlyList<Guid> MentionIds, bool MentionAll);

    internal sealed class MentionHarness
    {
        private MentionHarness(IWorkspaceSession session, WorkspaceViewModel vm, List<SentCall> sent, Action<ChatMessageItem> raise)
        {
            this.Session = session;
            this.Vm = vm;
            this.Sent = sent;
            this.Raise = raise;
        }

        public IWorkspaceSession Session { get; }

        public WorkspaceViewModel Vm { get; }

        public List<SentCall> Sent { get; }

        public Action<ChatMessageItem> Raise { get; }

        public Task SendAsync() => this.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);

        public static async Task<MentionHarness> CreateAsync(
            ConversationKind kind = ConversationKind.PublicChannel,
            IReadOnlyList<ConversationMemberItem>? members = null,
            IReadOnlyList<ChatMessageItem>? messages = null,
            IReadOnlyList<ConversationRoomItem>? extraRooms = null,
            WorkspaceSection section = WorkspaceSection.InternalChat,
            bool muted = false,
            long lastSeq = 4)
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
                MemberId = Me,
                DisplayName = "Tôi",
            });
            ConversationRoomItem room = new()
            {
                RoomId = Room,
                Section = section,
                Kind = kind,
                Title = "kênh",
                LastSeq = lastSeq,
                LastReadSeq = lastSeq,
                IsMuted = muted,
                LastActivityAtUtc = Now,
            };
            List<ConversationRoomItem> rooms = [room, .. extraRooms ?? []];
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
            _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(messages ?? []));
            _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(members ?? []));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));

            List<SentCall> sent = [];
            _ = session.SendMessageAsync(
                    Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(),
                    Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    sent.Add(new SentCall([.. ci.ArgAt<IReadOnlyList<Guid>>(5)], ci.ArgAt<bool>(6)));
                    return Task.FromResult(new ChatMessageItem
                    {
                        MessageId = Guid.NewGuid(),
                        RoomId = ci.ArgAt<Guid>(0),
                        RoomSeq = 100 + sent.Count,
                        ClientMessageId = ci.ArgAt<Guid>(1),
                        SenderId = Me,
                        SenderName = "Tôi",
                        IsMine = true,
                        Body = ci.ArgAt<string>(2),
                        CreatedAtUtc = Now,
                    });
                });

            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), new FakeTimeProvider(Now));
            await vm.InitializeAsync().ConfigureAwait(true);
            return new MentionHarness(session, vm, sent, m => session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(m));
        }
    }
}
