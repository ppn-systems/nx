// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using SkiaSharp;

namespace Nx.UI.Tests.Timeline;

/// <summary>A conversation that holds one message of every kind that has to fit a phone, in both directions.</summary>
internal static class PhoneRoom
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000a1");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-0000000000a2");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-0000000000a3");
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

    private const string Unbroken = "https://example.test/thu-muc/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string LongName = "Ke_hoach_giang_day_hoc_ky_mot_nam_hoc_2026_2027_ban_chinh_thuc_da_duyet.pdf";

    private static readonly string[] s_emojis = ["👍", "❤️", "😂", "😮", "😢", "😡"];
    private static readonly string[] s_themeFiles = ["ThemeResources", "Icons"];
    private static readonly bool[] s_directions = [false, true];

    /// <summary>The room that is shown.</summary>
    public static Guid Room => s_room;

    /// <summary>The signed-in member.</summary>
    public static Guid Me => s_me;

    /// <summary>The messages, oldest first. <paramref name="kinds"/> narrows them to the named ones.</summary>
    public static IReadOnlyList<ChatMessageItem> Messages(params string[] kinds)
    {
        string prose = string.Concat(Enumerable.Repeat("Chiều nay cả nhóm họp ở phòng 204 nhé. ", 8));
        List<(string Kind, ChatMessageItem Item)> all = [];
        foreach (bool mine in s_directions)
        {
            all.Add(("unbroken", Message(mine) with { Body = Unbroken }));
            all.Add(("prose", Message(mine) with { Body = prose }));
            all.Add(("picture", Message(mine) with { Attachment = File("anh.png", "image/png", isImage: true) }));
            all.Add(("video", Message(mine) with { Attachment = File("phim.mp4", "video/mp4", isImage: false) with { IsVideo = true } }));
            all.Add(("file", Message(mine) with { Attachment = File(LongName, "application/pdf", isImage: false) }));
            all.Add(("quote", Message(mine) with
            {
                Body = "Đồng ý",
                QuoteReply = new QuoteReplyPreview(Guid.CreateVersion7(), "Nguyễn Thị Minh Khai — Phòng Đào tạo và Công tác sinh viên", prose),
            }));
            all.Add(("reactions", Message(mine) with
            {
                Body = "Tuyệt",
                Reactions = [.. s_emojis.Select(static e => new ReactionSummaryItem(e, 12, false))],
            }));
        }

        foreach (bool mine in s_directions)
        {
            all.Add(("poll", Message(mine) with { Body = "Trưa nay ăn gì?", Poll = Asked(["Phở bò", "Cơm tấm", "Bún chả"], [12_045, 312, 0], mine: 1) }));
            all.Add(("pollLong", Message(mine) with { Body = prose, Poll = Asked([new string('a', 120), .. Enumerable.Range(2, 9).Select(static i => $"Phương án số {i} của buổi liên hoan")], [.. Enumerable.Repeat(1, 10)], mine: 3) with { Multiple = true, ClosesAtUtc = s_now.AddDays(1) } }));
            all.Add(("pollEnded", Message(mine) with { Body = "Liên hoan ở đâu?", Poll = Asked(["Thứ Sáu, sau giờ làm", "Sáng thứ Bảy"], [4, 4], mine: 1) with { ClosedAtUtc = s_now } }));
        }

        all.Add(("system", Message(mine: false) with { IsSystem = true, Body = "Nguyễn Thị Minh Khai đã thêm Trần Hoàng Phương Thảo vào phòng làm việc chung" }));
        all.Add(("failed", Message(mine: true) with
        {
            Body = "Gửi giúp mình",
            IsKept = true,
            DeliveryState = MessageDeliveryState.Failed,
            FailureReason = MessageFailureReason.Throttled,
            IsRefusalTransient = true,
        }));
        return [.. all.Where(e => kinds.Length == 0 || kinds.Contains(e.Kind)).Select(static (e, i) => e.Item with { RoomSeq = i + 1 })];
    }

    private static PollItem Asked(string[] options, int[] counts, int mine) => new()
    {
        Options = options,
        Counts = counts,
        VoterCount = counts.Max(),
        ViewerMask = mine,
        Version = 1,
    };

    /// <summary>A workspace that shows the room in the phone layout when <paramref name="compact"/> is set.</summary>
    /// <remarks>
    /// Called on the thread the workspace lives on, as in the app: the test's own thread under
    /// <see cref="SingleThreadFactAttribute"/>, and otherwise the headless UI thread, in the same dispatch that shows its
    /// views (<see cref="ConversationViewHost.RunAsync(Func{Task{WorkspaceViewModel}}, Func{ConversationViewHost, Task}, int)"/>).
    /// A later dispatch has a new dispatcher, so what is read in the background for this one would never arrive there.
    /// The task ends when the pictures of the messages are in the rows. A test that decides when a download ends
    /// passes <paramref name="download"/>.
    /// </remarks>
    public static Task<WorkspaceViewModel> OpenAsync(
        IReadOnlyList<ChatMessageItem> messages,
        bool compact = true,
        IWorkspaceSession? session = null,
        Func<ConversationRoomItem, ConversationRoomItem>? shape = null,
        FakeTimeProvider? time = null,
        Task<byte[]?>? download = null,
        ConversationRoomItem? also = null)
        => OpenOnThisThreadAsync(UIThreadDispatcher(), messages, compact, session, shape, time, download, also);

    /// <summary>The dispatcher of the thread this is called on, which must be the UI thread of the test.</summary>
    public static IUIDispatcher UIThreadDispatcher()
    {
        if (SingleThreadContext.OfCurrentThread is not null)
        {
            return new SingleThreadUIDispatcher();
        }

        // Asked of the synchronization context: reading Dispatcher.UIThread elsewhere is what this has to prevent.
        return SynchronizationContext.Current is AvaloniaSynchronizationContext
            ? new HeadlessUIDispatcher()
            : throw new InvalidOperationException("Call this in a dispatch of the headless session, or under [SingleThreadFact].");
    }

    private static async Task<WorkspaceViewModel> OpenOnThisThreadAsync(
        IUIDispatcher dispatcher,
        IReadOnlyList<ChatMessageItem> messages,
        bool compact,
        IWorkspaceSession? session,
        Func<ConversationRoomItem, ConversationRoomItem>? shape,
        FakeTimeProvider? time,
        Task<byte[]?>? download,
        ConversationRoomItem? also = null)
    {
        session ??= Substitute.For<IWorkspaceSession>();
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
        ConversationRoomItem room = new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "Phòng chung",
            LastSeq = messages.Count,
            LastReadSeq = messages.Count,
            LastActivityAtUtc = s_now,
        };
        room = shape?.Invoke(room) ?? room;
        byte[] picture = Picture();
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(also is null ? [room] : [room, also]));
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. messages.Where(static m => !m.IsKept)]));
        // A message that was not sent is held on the device, not in the history.
        _ = session.LoadKeptMessagesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KeptMessage>>(
                [.. messages.Where(static m => m.IsKept).Select(static m => new KeptMessage(new OutgoingMessage(s_room, m.ClientMessageId, m.Body), m, 1))]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        _ = session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(download ?? Task.FromResult<byte[]?>(picture));
        WorkspaceViewModel vm = new(session, dispatcher, new LocalizationService(), new InMemoryFilePickerService(), time ?? new FakeTimeProvider(s_now));
        await vm.InitializeAsync().ConfigureAwait(true);
        vm.Navigation.IsCompactLayout = compact;
        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);

        // They are read on the pool and posted back; a view shown before that has no picture to lay out.
        using CancellationTokenSource bound = new(TimeSpan.FromSeconds(30));
        while (vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()
                   .Any(static e => e.Message.Attachment is { IsImage: true, ImageBytes: null } && !e.ShowsFailedPicture()))
        {
            await Task.Delay(5, bound.Token).ConfigureAwait(true);
        }

        return vm;
    }

    // A download that failed brings no bytes, ever.
    private static bool ShowsFailedPicture(this MessageEntryViewModel entry)
        => entry is { ShowRenderedImagePreview: true, ShowsPhotoAlone: false };

    /// <summary>Gives a test window the palette and icons the application shell gives the workspace.</summary>
    public static void AddTheme(Window window)
    {
        foreach (string file in s_themeFiles)
        {
            Uri source = new($"avares://Nx.UI.Components/Themes/{file}.axaml");
            window.Resources.MergedDictionaries.Add(new ResourceInclude(source) { Source = source });
        }
    }

    // The headless UI thread: a post from it runs at once, a post from background work waits for that thread. The
    // dispatcher is taken where this is made, on that thread: a pool thread that reads Dispatcher.UIThread between two
    // dispatches of the session makes itself the UI thread.
    private sealed class HeadlessUIDispatcher : IUIDispatcher
    {
        private readonly Dispatcher _ui = Dispatcher.UIThread;

        public void Post(Action action)
        {
            if (_ui.CheckAccess())
            {
                action();
            }
            else
            {
                _ui.Post(action);
            }
        }
    }

    private static ChatMessageItem Message(bool mine) => new()
    {
        MessageId = Guid.CreateVersion7(),
        ClientMessageId = Guid.CreateVersion7(),
        RoomId = s_room,
        RoomSeq = 1,
        SenderId = mine ? s_me : s_peer,
        SenderName = mine ? "Tôi" : "Nguyễn Thị Minh Khai — Phòng Đào tạo và Công tác sinh viên",
        IsMine = mine,
        CreatedAtUtc = s_now,
    };

    private static ChatAttachmentPreview File(string name, string contentType, bool isImage)
        => ChatAttachmentPreview.Create(Guid.CreateVersion7(), name, contentType, 12_582_912) with { IsImage = isImage };

    private static byte[] Picture()
    {
        using SKBitmap bitmap = new(1200, 700);
        using (SKCanvas canvas = new(bitmap))
        {
            canvas.Clear(SKColors.SteelBlue);
        }

        using SKData data = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}
