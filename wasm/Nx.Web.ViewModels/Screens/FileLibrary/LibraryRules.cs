// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;

namespace Nx.Web.ViewModels.Screens.FileLibrary;

/// <summary>What the file library page may do with a file.</summary>
public enum LibraryAccess
{
    /// <summary>It may be opened and downloaded.</summary>
    Open,

    /// <summary>A file of a private channel or of a 1-1 message: never opened there by anybody.</summary>
    Closed,

    /// <summary>A file of a staff record or an export, which only their own pages open.</summary>
    Elsewhere,
}

/// <summary>
/// The server decides what is opened (<see cref="LibraryFileSnapshot.MayOpen"/>). The page additionally never asks for a
/// file that its place alone closes.
/// </summary>
public static class LibraryRules
{
    /// <summary>The largest picture that loads by itself.</summary>
    public const long SmallPictureBytes = 3 * 1024 * 1024;

    /// <summary>The largest picture the dialog shows.</summary>
    public const long ShownPictureBytes = 50 * 1024 * 1024;

    /// <summary>What may be done with <paramref name="file"/>.</summary>
    public static LibraryAccess Access(LibraryFileSnapshot file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Place is LibraryPlace.StaffRecord or LibraryPlace.DataExport ? LibraryAccess.Elsewhere
            : !file.MayOpen || file.Place == LibraryPlace.Direct || file.PlaceIsPrivate ? LibraryAccess.Closed
            : LibraryAccess.Open;
    }

    /// <summary>
    /// The name the page may show for <paramref name="file"/>, or null. A file that is not opened here is told apart by
    /// its kind, size, sender and time alone (D12), whatever name a reply carries.
    /// </summary>
    public static string? ShownName(LibraryFileSnapshot file)
        => Access(file) == LibraryAccess.Open && file.FileName.Length > 0 ? file.FileName : null;

    /// <summary>
    /// Whether the page offers to delete <paramref name="file"/>: the files of messages, in chat rooms and in customer
    /// conversations. A contact's picture and a quick reply's file count as files of customers too, but no message holds
    /// them. The server still decides for each file, by rank, hold and quick replies.
    /// </summary>
    public static bool CanDeleteHere(LibraryFileSnapshot file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Place is LibraryPlace.Channel or LibraryPlace.Direct
            || (file.Place == LibraryPlace.Customer && file.MessageId != Guid.Empty);
    }

    /// <summary>Whether the card loads its picture by itself.</summary>
    public static bool HasSmallPicture(LibraryFileSnapshot file)
        => Access(file) == LibraryAccess.Open && file.Kind == LibraryFileKind.Picture && file.SizeBytes is > 0 and <= SmallPictureBytes;

    /// <summary>Whether the dialog shows the picture.</summary>
    public static bool HasShownPicture(LibraryFileSnapshot file)
        => Access(file) == LibraryAccess.Open && file.Kind == LibraryFileKind.Picture && file.SizeBytes <= ShownPictureBytes;
}
