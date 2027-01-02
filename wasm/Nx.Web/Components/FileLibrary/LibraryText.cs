// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Microsoft.Extensions.Localization;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Web.ViewModels.Screens.FileLibrary;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.Components.FileLibrary;

/// <summary>The words of the file library: who, where and what. A name that the reader is not told is said in words.</summary>
internal static class LibraryText
{
    public static string Kind(IStringLocalizer<Strings> words, LibraryFileKind kind)
        => words[kind switch
        {
            LibraryFileKind.Picture => "Files_Kind_Picture",
            LibraryFileKind.Video => "Files_Kind_Video",
            LibraryFileKind.Audio => "Files_Kind_Audio",
            LibraryFileKind.Any or LibraryFileKind.Document or _ => "Files_Kind_Document",
        }];

    /// <summary>The mark of a card without a picture: a lock for a closed file, else its kind.</summary>
    public static string Mark(LibraryFileSnapshot file)
        => LibraryRules.Access(file) == LibraryAccess.Closed ? "lock" : file.Kind switch
        {
            LibraryFileKind.Picture => "picture",
            LibraryFileKind.Video => "video",
            LibraryFileKind.Audio => "audio",
            LibraryFileKind.Any or LibraryFileKind.Document or _ => "document",
        };

    /// <summary>What stands for a file without a name: "Tài liệu · 630 KB".</summary>
    public static string KindAndSize(IStringLocalizer<Strings> words, LibraryFileSnapshot file)
        => Kind(words, file.Kind) + " · " + ByteText.Format(file.SizeBytes);

    /// <summary>Who sent it, or null for a file that names nobody.</summary>
    public static string? Who(IStringLocalizer<Strings> words, LibraryFileSnapshot file)
        => LibraryRules.Access(file) == LibraryAccess.Elsewhere ? null
            : file.SenderIsGroupMember ? words["Files_Sender_GroupMember"].Value
            : file.SenderIsErased ? words["ErasedMemberName"].Value
            : file.SenderName.Length > 0 ? file.SenderName
            : file.SenderIsCustomer ? words["Files_Sender_Customer"].Value
            : null;

    public static string Where(IStringLocalizer<Strings> words, LibraryFileSnapshot file)
        => file.Place switch
        {
            LibraryPlace.Direct => words["Files_Where_Direct"],
            // A file of a private channel is told apart by sender, time, kind and size only (D12).
            LibraryPlace.Channel => file.PlaceIsPrivate ? words["Files_Where_Private"]
                : file.PlaceName.Length > 0 ? file.PlaceName
                : words[file.MayOpen ? "Files_Where_Channel" : "Files_Where_Closed"],
            LibraryPlace.Customer => file.PlaceName.Length > 0 ? file.PlaceName : words["Files_Sender_Customer"],
            LibraryPlace.Profile => file.PlaceIsPrivate ? words["Files_Where_Private"] : words["Files_Where_Profile"],
            LibraryPlace.StaffRecord => words["Files_Where_Staff"],
            LibraryPlace.DataExport => words["Files_Where_Export"],
            LibraryPlace.Any or LibraryPlace.Unused or _ => words[file.MayOpen ? "Files_Where_Unused" : "Files_Where_Closed"],
        };

    /// <summary>A room of the figures, with its name only where the server gave one.</summary>
    public static string Place(IStringLocalizer<Strings> words, LibraryPlaceSnapshot place)
    {
        string name = place.Place switch
        {
            LibraryPlace.Direct => words["Files_Where_Direct"],
            LibraryPlace.Customer => place.Name.Length > 0 ? place.Name : words["Files_Sender_Customer"],
            LibraryPlace.Any or LibraryPlace.Channel or LibraryPlace.Profile or LibraryPlace.StaffRecord or LibraryPlace.DataExport
                or LibraryPlace.Unused or _ => place.IsPrivate ? Private(words, place.Name)
                : place.Name.Length > 0 ? place.Name : words["Files_Where_Channel"],
        };
        return place.IsDeleted ? name + " (" + words["Files_Deleted"] + ")"
            : place.IsArchived ? name + " (" + words["Files_Archived"] + ")"
            : name;
    }

    public static string Sender(IStringLocalizer<Strings> words, LibrarySenderSnapshot sender)
        => sender.IsGroupMember ? words["Files_Sender_InGroup"]
            : sender.IsErased ? words["ErasedMemberName"]
            : sender.Name.Length > 0 ? sender.Name
            : words[sender.IsCustomer ? "Files_Sender_Customer" : "Files_Sender_Unknown"];

    private static string Private(IStringLocalizer<Strings> words, string name)
        => name.Length > 0 ? words["Files_Where_Private"] + " · " + name : words["Files_Where_Private"];
}
