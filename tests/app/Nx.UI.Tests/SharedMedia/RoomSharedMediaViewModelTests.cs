// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

public sealed class RoomSharedMediaViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000f0ff");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public List<ChatMessageItem>? Messages { get; set; }

        public bool Blocked { get; set; }

        public List<string> Opened { get; } = [];

        public List<Guid> Previews { get; } = [];

        public List<Guid> Jumps { get; } = [];

        public RoomSharedMediaViewModel Vm { get; }

        public Harness()
        {
            this.Vm = new RoomSharedMediaViewModel(
                new LocalizationService(),
                new FakeTimeProvider(s_now),
                roomId => roomId == s_roomId ? this.Messages : null,
                this.Jumps.Add,
                NoOpDownload,
                this.Previews.Add,
                this.Opened.Add,
                () => this.Blocked);
        }
    }

    private static void NoOpJump(Guid messageId) => _ = messageId;

    private static Task<bool> NoOpDownload(Guid objectId, string fileName)
    {
        _ = objectId;
        _ = fileName;
        return Task.FromResult(true);
    }

    private static ChatMessageItem Msg(int seq, string body = "", ChatAttachmentPreview? att = null, bool recalled = false)
        => new()
        {
            MessageId = Guid.NewGuid(),
            RoomId = s_roomId,
            RoomSeq = seq,
            SenderId = Guid.NewGuid(),
            SenderName = "Lan",
            Body = body,
            Attachment = att,
            IsRecalled = recalled,
            CreatedAtUtc = s_now.AddMinutes(-seq),
        };

    private static ChatAttachmentPreview Att(string name, bool image, string contentType = "")
        => new()
        {
            ObjectId = Guid.NewGuid(),
            FileName = name,
            FileSizeLabel = "1 KB",
            PreviewTitle = name,
            PreviewSummary = string.Empty,
            IsImage = image,
            ContentType = contentType,
        };

    [Fact]
    public void AFileRowAndALinkRow_CarryWhatTheirMessageSays()
    {
        ChatMessageItem message = Msg(1, "xem https://vi-du.test/a", Att("a.pdf", false, "application/pdf")) with
        {
            IsMine = true,
            SenderColorIndex = 3,
        };
        Harness h = new() { Messages = [message] };
        h.Vm.Rebuild(s_roomId);

        SharedMediaEntryViewModel file = Assert.Single(h.Vm.Files);
        SharedMediaEntryViewModel link = Assert.Single(h.Vm.Links);
        foreach (SharedMediaEntryViewModel row in new[] { file, link })
        {
            Assert.Equal(message.MessageId, row.MessageId);
            Assert.Equal(message.SenderId, row.SenderId);
            Assert.Equal("Lan", row.SenderName);
            Assert.True(row.IsMine);
            Assert.Equal(message.CreatedAtUtc, row.CreatedAtUtc);
            Assert.Equal(3, row.SenderColorIndex);
            Assert.NotEmpty(row.TimestampText);
        }

        Assert.Equal((message.Attachment!.ObjectId, "a.pdf", "1 KB", false), (file.ObjectId, file.FileName, file.SizeLabel, file.IsLink));
        Assert.Equal(SharedMediaKind.Pdf, file.Kind);
        Assert.Equal((Guid.Empty, "https://vi-du.test/a", "vi-du.test", true), (link.ObjectId, link.FileName, link.SizeLabel, link.IsLink));
        Assert.Equal(SharedMediaKind.Other, link.Kind);
    }

    [Fact]
    public void AnImageRow_CarriesTheBytesTheMessageHolds_AndEveryRowJumpsToItsMessage()
    {
        byte[] bytes = [1, 2, 3];
        ChatMessageItem message = Msg(1, "xem https://vi-du.test/a", Att("a.png", true, "image/png") with { ImageBytes = bytes });
        Harness h = new() { Messages = [message] };
        h.Vm.Rebuild(s_roomId);

        SharedMediaEntryViewModel photo = Assert.Single(h.Vm.PhotosVideos);
        Assert.Same(bytes, photo.ThumbnailBytes);

        photo.JumpToMessageCommand.Execute(null);
        Assert.Single(h.Vm.Links).JumpToMessageCommand.Execute(null);

        Assert.Equal([message.MessageId, message.MessageId], h.Jumps);
    }

    [Fact]
    public void ABodyReadOnce_IsNotReadForLinksAgain_AndANewOneIsNotReadWhileNothingShowsLinks()
    {
        bool shows = true;
        List<ChatMessageItem> messages = [Msg(1, "xem https://vi-du.test/a")];
        RoomSharedMediaViewModel media = new(
            new LocalizationService(),
            new FakeTimeProvider(s_now),
            _ => messages,
            NoOpJump,
            NoOpDownload,
            static _ => { },
            static _ => { },
            showsLinks: () => shows);
        media.Rebuild(s_roomId);
        string first = Assert.Single(media.Links).FileName;

        shows = false;
        messages.Add(Msg(2, "và https://vi-du.test/b"));
        media.Rebuild(s_roomId);

        // The link found before is the very same text, not one read again.
        Assert.Same(first, Assert.Single(media.Links).FileName);
    }

    [Fact]
    public void ALinkEditedInABody_TakesTheOldOnesPlace()
    {
        Harness h = new() { Messages = [Msg(1, "xem https://vi-du.test/a")] };
        h.Vm.Rebuild(s_roomId);

        h.Messages = [h.Messages[0] with { Body = "xem https://vi-du.test/b" }];
        h.Vm.Rebuild(s_roomId);

        Assert.Equal("https://vi-du.test/b", Assert.Single(h.Vm.Links).FileName);
    }

    [Fact]
    public void Rebuild_WithNoMessages_EmptiesEverything()
    {
        Harness h = new() { Messages = [Msg(1, att: Att("a.png", true))] };
        h.Vm.Rebuild(s_roomId);
        Assert.True(h.Vm.HasPhotosVideos);

        h.Messages = null;
        h.Vm.Rebuild(s_roomId);

        Assert.Empty(h.Vm.PhotosVideos);
        Assert.Empty(h.Vm.PhotosVideosPreview);
        Assert.Empty(h.Vm.Files);
        Assert.Empty(h.Vm.FilesPreview);
        Assert.Empty(h.Vm.Links);
        Assert.Empty(h.Vm.LinksPreview);
        Assert.False(h.Vm.HasPhotosVideos);
        Assert.False(h.Vm.HasFiles);
        Assert.False(h.Vm.HasLinks);
    }

    [Fact]
    public void Rebuild_SplitsImagesAndFilesNewestFirst()
    {
        Harness h = new() { Messages = [Msg(1, att: Att("old.png", true)), Msg(2, att: Att("doc.pdf", false)), Msg(3, att: Att("new.png", true))] };
        h.Vm.Rebuild(s_roomId);

        Assert.Equal(["new.png", "old.png"], h.Vm.PhotosVideos.Select(p => p.FileName));
        Assert.Equal(["doc.pdf"], h.Vm.Files.Select(p => p.FileName));
    }

    [Fact]
    public void Rebuild_SkipsRecalledMessages()
    {
        Harness h = new() { Messages = [Msg(1, "https://example.com", recalled: true), Msg(2, att: Att("a.png", true), recalled: true)] };
        h.Vm.Rebuild(s_roomId);

        Assert.Empty(h.Vm.Links);
        Assert.Empty(h.Vm.PhotosVideos);
    }

    [Fact]
    public void Rebuild_ExtractsHttpLinksAndIgnoresUnsupportedSchemes()
    {
        Harness h = new() { Messages = [Msg(1, "xem https://example.com/a và ftp://example.com/b")] };
        h.Vm.Rebuild(s_roomId);

        SharedMediaEntryViewModel link = Assert.Single(h.Vm.Links);
        Assert.StartsWith("https://example.com/a", link.FileName, StringComparison.Ordinal);
    }

    [Fact]
    public void Rebuild_CapsPreviewsAtEightThreeAndThree()
    {
        List<ChatMessageItem> all = [];
        for (int i = 1; i <= 10; i++)
        {
            all.Add(Msg(i, att: Att($"p{i}.png", true)));
            all.Add(Msg(100 + i, att: Att($"f{i}.pdf", false)));
            all.Add(Msg(200 + i, $"https://example.com/{i}"));
        }

        Harness h = new() { Messages = all };
        h.Vm.Rebuild(s_roomId);

        Assert.Equal(10, h.Vm.PhotosVideos.Count);
        Assert.Equal(8, h.Vm.PhotosVideosPreview.Count);
        Assert.Equal(10, h.Vm.Files.Count);
        Assert.Equal(3, h.Vm.FilesPreview.Count);
        Assert.Equal(10, h.Vm.Links.Count);
        Assert.Equal(3, h.Vm.LinksPreview.Count);
    }

    [Fact]
    public void Rebuild_SetsTheThreeHasFlags()
    {
        Harness h = new() { Messages = [Msg(1, att: Att("a.png", true)), Msg(2, att: Att("a.pdf", false)), Msg(3, "https://example.com")] };
        h.Vm.Rebuild(s_roomId);

        Assert.True(h.Vm.HasPhotosVideos);
        Assert.True(h.Vm.HasFiles);
        Assert.True(h.Vm.HasLinks);
    }

    [Fact]
    public void LinkEntry_OpenExternalLink_InvokesCallbackWithTheUrl()
    {
        Harness h = new() { Messages = [Msg(1, "https://example.com/x")] };
        h.Vm.Rebuild(s_roomId);

        h.Vm.Links[0].OpenExternalLinkCommand.Execute(null);

        Assert.Equal(["https://example.com/x"], h.Opened);
    }

    [Fact]
    public void ImageEntry_OpenItem_InvokesOpenImagePreviewWithTheMessageId()
    {
        ChatMessageItem m = Msg(1, att: Att("a.png", true));
        Harness h = new() { Messages = [m] };
        h.Vm.Rebuild(s_roomId);

        h.Vm.PhotosVideos[0].OpenItemCommand.Execute(null);

        Assert.Equal([m.MessageId], h.Previews);
    }

    [Fact]
    public void Rebuild_FillsTheThreeTabsFromTheSameEntryInstances()
    {
        Harness h = new() { Messages = [Msg(1, att: Att("a.png", true)), Msg(2, att: Att("b.pdf", false)), Msg(3, "see https://example.com/x")] };

        h.Vm.Rebuild(s_roomId);

        Assert.Same(h.Vm.PhotosVideos[0], h.Vm.PhotosVideosTab.Groups[0].Items[0]);
        Assert.Same(h.Vm.Files[0], h.Vm.FilesTab.Groups[0].Items[0]);
        Assert.Same(h.Vm.Links[0], h.Vm.LinksTab.Groups[0].Items[0]);
        Assert.False(h.Vm.PhotosVideosTab.SupportsSearch);
        Assert.True(h.Vm.FilesTab.SupportsSearch);
        Assert.True(h.Vm.LinksTab.SupportsSearch);
    }

    [Fact]
    public void Rebuild_SameRoomKeepsFilters_OtherRoomResetsThem()
    {
        Guid otherRoom = Guid.NewGuid();
        Harness h = new() { Messages = [Msg(1, att: Att("a.pdf", false))] };
        h.Vm.Rebuild(s_roomId);
        h.Vm.FilesTab.Query = "a";

        h.Vm.Rebuild(s_roomId);
        Assert.Equal("a", h.Vm.FilesTab.Query);

        h.Vm.Rebuild(otherRoom);
        Assert.Equal(string.Empty, h.Vm.FilesTab.Query);
    }

    [Fact]
    public void NotifySharingBlockedChanged_ReachesEntriesInsideTheGroupedTabs()
    {
        Harness h = new() { Messages = [Msg(1, att: Att("a.pdf", false))] };
        h.Vm.Rebuild(s_roomId);
        SharedMediaEntryViewModel entry = h.Vm.FilesTab.Groups[0].Items[0];
        List<string?> raised = [];
        entry.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.True(entry.CanDownload);

        h.Blocked = true;
        h.Vm.NotifySharingBlockedChanged();

        Assert.False(entry.CanDownload);
        Assert.Contains(nameof(SharedMediaEntryViewModel.CanDownload), raised);
    }

    [Theory]
    [InlineData("video/mp4", "a.bin")]
    [InlineData("", "clip.MOV")]
    [InlineData("video/webm", "x")]
    public void Rebuild_VideoAttachments_LandInPhotosVideos_NotFiles(string contentType, string fileName)
    {
        Harness h = new() { Messages = [Msg(1, att: Att(fileName, false, contentType))] };

        h.Vm.Rebuild(s_roomId);

        SharedMediaEntryViewModel entry = Assert.Single(h.Vm.PhotosVideos);
        Assert.Empty(h.Vm.Files);
        Assert.True(h.Vm.HasPhotosVideos);
        Assert.False(h.Vm.HasFiles);
        Assert.Same(entry, h.Vm.PhotosVideosTab.Groups[0].Items[0]);
        Assert.Equal(SharedMediaKind.Video, entry.Kind);
        Assert.True(entry.IsVideo);
        Assert.False(entry.ShowImagePlaceholder);
    }

    [Fact]
    public void Rebuild_VideoEntry_OpenItem_DoesNotOpenTheImagePreview()
    {
        Harness h = new() { Messages = [Msg(1, att: Att("clip.mp4", false, "video/mp4"))] };
        h.Vm.Rebuild(s_roomId);

        h.Vm.PhotosVideos[0].OpenItemCommand.Execute(null);

        Assert.Empty(h.Previews);
    }

    [Fact]
    public void Rebuild_DocumentAttachments_StayInFiles_WithTheirKind()
    {
        Harness h = new()
        {
            Messages =
            [
                Msg(1, att: Att("a.pdf", false)), Msg(2, att: Att("b.docx", false)), Msg(3, att: Att("c.pptx", false)),
                Msg(4, att: Att("d.xlsx", false)), Msg(5, att: Att("e.zip", false)),
            ],
        };

        h.Vm.Rebuild(s_roomId);

        Assert.Empty(h.Vm.PhotosVideos);
        Assert.Equal(
            [SharedMediaKind.Other, SharedMediaKind.Excel, SharedMediaKind.PowerPoint, SharedMediaKind.Word, SharedMediaKind.Pdf],
            h.Vm.Files.Select(f => f.Kind).ToArray());
    }

    [Fact]
    public void Rebuild_ImagesAndVideos_ShareOnePhotosVideosListNewestFirst()
    {
        Harness h = new() { Messages = [Msg(1, att: Att("old.png", true)), Msg(2, att: Att("mid.mp4", false, "video/mp4")), Msg(3, att: Att("new.png", true))] };

        h.Vm.Rebuild(s_roomId);

        Assert.Equal(["new.png", "mid.mp4", "old.png"], h.Vm.PhotosVideos.Select(p => p.FileName));
        Assert.Equal(3, h.Vm.PhotosVideosPreview.Count);
    }

    [Fact]
    public void FilesTab_TypeFilter_KeepsTheSameEntryInstances_SoSharingBlockedStillReachesThem()
    {
        Harness h = new() { Messages = [Msg(1, att: Att("a.pdf", false)), Msg(2, att: Att("b.docx", false))] };
        h.Vm.Rebuild(s_roomId);
        h.Vm.FilesTab.SelectedType = h.Vm.FilesTab.TypeOptions.Single(o => o.Kind == SharedMediaKind.Pdf);
        SharedMediaEntryViewModel visible = Assert.Single(h.Vm.FilesTab.Groups.SelectMany(g => g.Items));
        List<string?> raised = [];
        visible.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.True(visible.CanDownload);

        h.Blocked = true;
        h.Vm.NotifySharingBlockedChanged();

        Assert.False(visible.CanDownload);
        Assert.Contains(nameof(SharedMediaEntryViewModel.CanDownload), raised);
    }

    [Fact]
    public void Rebuild_OtherRoom_ResetsTypeCustomRangeAndSenderQuery()
    {
        Harness h = new() { Messages = [Msg(1, att: Att("a.pdf", false))] };
        h.Vm.Rebuild(s_roomId);
        h.Vm.FilesTab.SelectedType = h.Vm.FilesTab.TypeOptions[1];
        h.Vm.FilesTab.SelectedTime = h.Vm.FilesTab.TimeOptions[^1];
        h.Vm.FilesTab.CustomFrom = new DateTime(2026, 12, 1);
        h.Vm.FilesTab.SenderQuery = "x";

        h.Vm.Rebuild(Guid.NewGuid());

        Assert.Same(h.Vm.FilesTab.TypeOptions[0], h.Vm.FilesTab.SelectedType);
        Assert.Null(h.Vm.FilesTab.CustomFrom);
        Assert.Equal(string.Empty, h.Vm.FilesTab.SenderQuery);
        Assert.False(h.Vm.FilesTab.IsCustomRange);
    }
}
