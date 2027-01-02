// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.Pictures.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>The picture bytes of the held rows: which may go under the <see cref="PictureBudget"/>, and their return.</summary>
public sealed partial class MessageTimelineViewModel : IPictureRows
{
    private readonly PictureBudget _pictures;

    // Messages whose picture was let go: not read again before the row is on screen or its room is opened.
    private readonly HashSet<Guid> _letGo = [];

    // How many views show the picture of a message now; a row moves from one view to another.
    private readonly Dictionary<Guid, int> _onScreen = [];

    private bool _trimPending;

    internal void PictureOnScreen(Guid roomId, Guid messageId, bool onScreen)
    {
        if (!onScreen)
        {
            if (_onScreen.TryGetValue(messageId, out int views) && views > 1)
            {
                _onScreen[messageId] = views - 1;
            }
            else
            {
                _ = _onScreen.Remove(messageId);
            }

            return;
        }

        _onScreen[messageId] = _onScreen.GetValueOrDefault(messageId) + 1;
        _pictures.Shown(this, roomId);
        if (!_disposed
            && _letGo.Remove(messageId)
            && _cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages)
            && messages?.Find(m => m.MessageId == messageId) is { } message)
        {
            this.ReadAgain(roomId, message);
        }
    }

    void IPictureRows.BringBackPanel()
    {
        if (_disposed || !_cache.TryGetRoomMessages(_room.ActiveRoomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            return;
        }

        Guid roomId = _room.ActiveRoomId;
        HashSet<Guid> tiles = this.InPanel(roomId);
        foreach (ChatMessageItem message in messages.FindAll(m => tiles.Contains(m.MessageId) && _letGo.Remove(m.MessageId)))
        {
            this.ReadAgain(roomId, message);
        }
    }

    // The panel was opened, closed or turned to other tiles.
    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        ((IPictureRows)this).BringBackPanel();
        // A panel that closed or turned away holds its tiles no more.
        this.ScheduleTrim();
    }

    private void ReadAgain(Guid roomId, ChatMessageItem message)
        => _mediaHydrator?.Hydrate(
            roomId,
            [message],
            _preferences.Current.AutoPreloadMediaOnSync || _cache.ManuallyLoadedAttachments.Contains(message.MessageId),
            this.OnPictureArrived);

    IEnumerable<PictureRoom> IPictureRows.Rooms()
    {
        foreach (ConversationRoomItem room in _cache.Rooms)
        {
            if (_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) && messages is not null)
            {
                long bytes = messages.Sum(m => this.CanComeBack(m) ? m.Attachment!.ImageBytes!.LongLength : 0);
                if (bytes > 0)
                {
                    yield return new PictureRoom(room.RoomId, room.RoomId == _room.ActiveRoomId, bytes);
                }
            }
        }
    }

    long IPictureRows.Drop(Guid roomId, long atLeast)
    {
        if (!_cache.TryGetRoomMessages(roomId, out List<ChatMessageItem>? messages) || messages is null)
        {
            return 0;
        }

        // What was pushed and waits for its pass is built as arrivals are, not moved by this.
        if (roomId == _entriesRoomId)
        {
            this.ShowPostedRows();
        }

        HashSet<Guid> inPanel = this.InPanel(roomId);
        long dropped = 0;
        for (int i = 0; i < messages.Count && dropped < atLeast; i++)
        {
            ChatMessageItem message = messages[i];
            if (!this.CanComeBack(message) || _onScreen.ContainsKey(message.MessageId) || inPanel.Contains(message.MessageId))
            {
                continue;
            }

            ChatAttachmentPreview attachment = message.Attachment!;
            byte[] bytes = attachment.ImageBytes!;
            // The size stays, so that the row keeps its height without them.
            if (ImageHeader.TryReadDimensions(bytes, out int width, out int height))
            {
                attachment = attachment with { ImageWidth = width, ImageHeight = height };
            }

            messages[i] = message with { Attachment = attachment with { ImageBytes = null } };
            _ = _letGo.Add(message.MessageId);
            dropped += bytes.LongLength;
        }

        // The rows on screen are built from the held ones: built again, they let go too.
        if (dropped > 0 && roomId == _entriesRoomId && _cache.FindRoom(roomId) is { } open)
        {
            this.KeepPlace(Guid.Empty, () => this.RebuildTimeline(open));
        }

        return dropped;
    }

    // A message that is still to be sent holds the only copy. So does one with no copy on this device, as far as the
    // member can tell offline. One that cannot be decoded would change the height of its row.
    private bool CanComeBack(ChatMessageItem message)
        => message is { IsKept: false, Attachment: { ImageBytes.Length: > 0 } attachment }
            && _session.Objects.IsObjectCachedLocally(attachment.ObjectId)
            && !UndecodableImages.Contains(attachment.ImageBytes);

    // The pictures the details panel shows of the open room.
    private HashSet<Guid> InPanel(Guid roomId)
    {
        bool shown = !_pictures.NeverShown && (_navigation.IsCompactLayout ? _navigation.IsMobileDetailsOpen : _navigation.IsDetailsPaneOpen);
        if (!shown || roomId != _room.ActiveRoomId)
        {
            return [];
        }

        DetailsDrawerViewModel drawer = _room.DetailsDrawer;
        IEnumerable<SharedMediaEntryViewModel> tiles = drawer.IsOverview ? this.SharedMedia.PhotosVideosPreview
            : drawer.IsPhotosVideos ? this.SharedMedia.PhotosVideos
            : [];
        return [.. tiles.Select(static e => e.MessageId)];
    }

    // After the work at hand: what just came in is on screen, or about to be.
    private void ScheduleTrim()
    {
        if (_disposed || _trimPending)
        {
            return;
        }

        _trimPending = true;
        _dispatcher.Post(() =>
        {
            _trimPending = false;
            if (!_disposed)
            {
                _pictures.Trim();
            }
        });
    }
}
