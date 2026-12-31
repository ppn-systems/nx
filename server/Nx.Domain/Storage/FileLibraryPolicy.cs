// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Storage;

namespace Nx.Domain.Storage;

/// <summary>Which files of the file library are never opened there, whoever asks (owner decision 2026-12-31).</summary>
public static class FileLibraryPolicy
{
    /// <summary>
    /// The files of 1-1 messages and of private channels: the library tells who sent one, when, its kind and its size, and
    /// never its name or the file. The room's kind as it is now decides; a room of no known kind and a chat file without a
    /// place are closed too.
    /// </summary>
    /// <param name="place">Where the file is kept.</param>
    /// <param name="roomKind">Kind of its room, or <see langword="null"/> when it has none that is known.</param>
    /// <param name="purpose">What the file was stored for.</param>
    public static bool IsClosed(LibraryPlace place, RoomKind? roomKind, StorageObjectPurpose purpose)
        => place == LibraryPlace.Direct
            || (place == LibraryPlace.Channel && roomKind != RoomKind.PublicChannel)
            || (purpose == StorageObjectPurpose.RoomAvatar && roomKind != RoomKind.PublicChannel)
            || (purpose == StorageObjectPurpose.ChatAttachment && place == LibraryPlace.Unused);

    /// <summary>
    /// Whether the library may give a link: not for a closed file, and not for a staff record's file or an export of personal
    /// data, which only their own audited requests open.
    /// </summary>
    public static bool MayOpen(LibraryPlace place, RoomKind? roomKind, StorageObjectPurpose purpose)
        => place is not (LibraryPlace.StaffRecord or LibraryPlace.DataExport) && !IsClosed(place, roomKind, purpose);
}
