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
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Platform;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.Tests.Timeline;

/// <summary>
/// A workspace over a substitute session with one open conversation, its rows mapped by the shell's mappers, and every
/// picture download counted.
/// </summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources; the view host disposes the view model.")]
internal sealed class CustomerRowsScene
{
    public static readonly Guid Colleague = Guid.Parse("01930000-0000-7000-8000-00000000f101");
    public static readonly Guid Picture = Guid.Parse("01930000-0000-7000-8000-00000000f901");
    public static readonly DateTimeOffset Start = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private CustomerRowsScene(IWorkspaceSession session, WorkspaceViewModel workspace, LocalizationService loc, List<Guid> openedProfiles)
    {
        this.Session = session;
        this.Workspace = workspace;
        this.Loc = loc;
        this.OpenedProfiles = openedProfiles;
    }

    public IWorkspaceSession Session { get; }

    public WorkspaceViewModel Workspace { get; }

    public LocalizationService Loc { get; }

    /// <summary>The members whose profile a click asked for.</summary>
    public List<Guid> OpenedProfiles { get; }

    public IReadOnlyList<MessageEntryViewModel> Rows
        => [.. this.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];

    public static ConversationRoomItem Customer(string name, Guid avatar = default, bool group = false, LocalizationService? loc = null)
        => OmnichannelModelMapper.MapConversation(
            Conversation(name, avatar, group),
            new Dictionary<Guid, string>(),
            loc ?? new LocalizationService(),
            sendUnavailable: false);

    public static ConversationSnapshot Conversation(string name, Guid avatar = default, bool group = false, string preview = "")
        => new(
            ChannelVmFixture.Room,
            Guid.Parse("01930000-0000-7000-8000-00000000f902"),
            ChannelKind.ZaloPersonal,
            ChannelVmFixture.Contact,
            name,
            avatar,
            9,
            9,
            0,
            Start.ToUnixTimeMilliseconds(),
            preview,
            [],
            [],
            group ? ChannelConversationKind.Group : ChannelConversationKind.Direct,
            group ? 3 : 0);

    public static ChatMessageItem Map(
        ConversationRoomItem room,
        long seq,
        string body,
        MessageDirection direction,
        Guid sender = default,
        int minute = -1,
        LocalizationService? loc = null,
        string providerSender = "")
        => OmnichannelModelMapper.MapMessage(
            new ChannelMessageSnapshot(
                Guid.Parse(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-0000000fa{seq:x3}")),
                room.RoomId,
                seq,
                direction,
                sender,
                Guid.Empty,
                body,
                Guid.Empty,
                string.Empty,
                string.Empty,
                0,
                DeliveryState.Sent,
                Start.AddMinutes(minute < 0 ? seq * 10 : minute).ToUnixTimeMilliseconds(),
                Guid.Empty,
                false,
                Reaction.None,
                Reaction.None,
                providerSender,
                providerSender),
            room,
            ChannelSessionFixture.Me,
            "Tôi",
            new Dictionary<Guid, string> { [Colleague] = "Bình Trần" },
            loc ?? new LocalizationService());

    public static async Task<CustomerRowsScene> OpenAsync(
        ConversationRoomItem room,
        IReadOnlyList<ChatMessageItem> messages,
        IReadOnlyList<ConversationMemberItem>? members = null,
        Func<Task<byte[]?>>? download = null,
        LocalizationService? localization = null)
    {
        LocalizationService loc = localization ?? new LocalizationService();
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(room.RoomId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(messages));
        _ = session.LoadMembersAsync(room.RoomId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(members ?? []));
        _ = session.Presence.Returns(Substitute.For<IRoomPresenceSource>());
        _ = session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => download?.Invoke() ?? Task.FromResult<byte[]?>(null));
        List<Guid> opened = [];
        WorkspaceViewModel workspace = new(
            session,
            new UIDispatcher(),
            loc,
            new InMemoryFilePickerService(),
            new FakeTimeProvider(Start.AddHours(3)),
            onOpenMemberProfile: id =>
            {
                opened.Add(id);
                return Task.CompletedTask;
            });
        await workspace.InitializeAsync().ConfigureAwait(true);
        if (room.Section == WorkspaceSection.Omnichannel)
        {
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        }

        await workspace.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
        return new CustomerRowsScene(session, workspace, loc, opened);
    }

    public void PushConversation(ConversationRoomItem room)
        => this.Session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(room);
}
