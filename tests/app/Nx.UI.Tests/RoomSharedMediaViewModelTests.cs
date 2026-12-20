// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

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

        public RoomSharedMediaViewModel Vm { get; }

        public Harness()
        {
            this.Vm = new RoomSharedMediaViewModel(
                new LocalizationService(),
                new FakeTimeProvider(s_now),
                roomId => roomId == s_roomId ? this.Messages : null,
                NoOpJump,
                NoOpDownload,
                this.Previews.Add,
                this.Opened.Add,
                () => this.Blocked);
        }
    }

    private static void NoOpJump(Guid messageId) => _ = messageId;

    private static Task NoOpDownload(Guid objectId, string fileName)
    {
        _ = objectId;
        _ = fileName;
        return Task.CompletedTask;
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

    private static ChatAttachmentPreview Att(string name, bool image)
        => new()
        {
            ObjectId = Guid.NewGuid(),
            FileName = name,
            FileSizeLabel = "1 KB",
            PreviewTitle = name,
            PreviewSummary = string.Empty,
            IsImage = image,
        };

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
}
