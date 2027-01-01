// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.FileLibrary;
using Xunit;

namespace Nx.Web.Tests.FileLibrary;

/// <summary>The filter in the address, the days of the organization, and what a download does.</summary>
public sealed class FileLibraryScreenTests
{
    private readonly FakeLibraryScript _script = new();
    private readonly IFileLibrarySocketClient _client = Substitute.For<IFileLibrarySocketClient>();

    [Fact]
    public void TheFilter_StandsInTheAddress_AsIdsAndFixedWords_AndIsReadBack()
    {
        LibraryFilter filter = new()
        {
            Kind = LibraryFileKind.Document,
            Place = LibraryPlace.Customer,
            Sort = LibrarySort.Biggest,
            From = new DateOnly(2026, 3, 1),
            To = new DateOnly(2026, 3, 10),
            MinMegabytes = 5,
            SenderId = Guid.CreateVersion7(),
        };

        string address = filter.ToAddress();

        Assert.StartsWith("files?kind=document&where=customers&sort=biggest&from=2026-03-01&to=2026-03-10&min=5&sender=", address, StringComparison.Ordinal);
        Assert.Equal(filter, LibraryFilter.FromAddress(address));
        Assert.Equal(7, filter.Count);
        Assert.Equal("files", new LibraryFilter().ToAddress());
        Assert.Equal(new LibraryFilter(), LibraryFilter.FromAddress("files?kind=nope&from=yesterday&sender=Minh&other"));
    }

    [Theory]
    [InlineData("sender")]
    [InlineData("room")]
    [InlineData("conversation")]
    [InlineData("contact")]
    public void OfTheFourPlaceAndSenderFilters_OnlyTheOneSetLastStands(string last)
    {
        Guid id = Guid.CreateVersion7();
        LibraryFilter all = new()
        {
            SenderId = Guid.CreateVersion7(),
            RoomId = Guid.CreateVersion7(),
            ConversationId = Guid.CreateVersion7(),
            ContactId = Guid.CreateVersion7(),
        };

        LibraryFilter filter = last switch
        {
            "sender" => all with { SenderId = id },
            "room" => all with { RoomId = id },
            "conversation" => all with { ConversationId = id },
            _ => all with { ContactId = id },
        };

        LibraryQuery query = filter.ToQuery(TimeZoneInfo.Utc, null);
        Assert.Equal(
            (Only("sender"), Only("room"), Only("conversation"), Only("contact")),
            (query.SenderMemberId, query.RoomId, query.ConversationId, query.SenderContactId));
        Assert.Equal("files?" + last + "=" + id.ToString("D"), filter.ToAddress());
        Assert.Equal(filter, LibraryFilter.FromAddress(filter.ToAddress()));
        Assert.Equal(1, filter.Count);
        // Taking away another one leaves it; taking away itself leaves nothing.
        Assert.Equal(filter, last == "room" ? filter with { SenderId = Guid.Empty } : filter with { RoomId = Guid.Empty });

        Guid Only(string which) => which == last ? id : Guid.Empty;
    }

    [Fact]
    public void AnAddressWithTwoOfThem_KeepsOne()
    {
        Guid first = Guid.CreateVersion7();
        Guid second = Guid.CreateVersion7();

        LibraryFilter filter = LibraryFilter.FromAddress($"files?room={first:D}&contact={second:D}");

        Assert.Equal(new LibraryFilter { ContactId = second }, filter);
    }

    [Fact]
    public void TheDays_AreWholeDaysOfTheZone()
    {
        TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone("seven", TimeSpan.FromHours(7), "seven", "seven");
        LibraryFilter filter = new() { From = new DateOnly(2026, 3, 1), To = new DateOnly(2026, 3, 1), MinMegabytes = 2 };

        LibraryQuery query = filter.ToQuery(zone, null);

        Assert.Equal(new DateTimeOffset(2026, 2, 28, 17, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), query.FromUnixMs);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 17, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), query.ToUnixMs);
        Assert.Equal(2 * 1024 * 1024, query.MinSizeBytes);
    }

    [Fact]
    public async Task DaysTheWrongWayRound_AreSaid_AndNothingIsAsked()
    {
        FileLibraryScreen screen = this.Screen();

        await screen.ShowAsync(new LibraryFilter { From = new DateOnly(2026, 3, 2), To = new DateOnly(2026, 3, 1) }).ConfigureAwait(true);

        Assert.Equal("Files_Error_Dates", screen.ErrorKey);
        Assert.Empty(_client.ReceivedCalls());
    }

    [Fact]
    public async Task ADownload_IsARequestOfItsOwn_AndTheNameGoesToTheScript()
    {
        LibraryFileSnapshot file = LibraryData.File(kind: LibraryFileKind.Document);
        FileLibraryScreen screen = await this.OpenedAsync(file, LibraryData.Links([file.ObjectId], LibraryLinkIntent.Download)).ConfigureAwait(true);

        await screen.DownloadAsync("Tài liệu").ConfigureAwait(true);

        _ = await _client.Received(1).GetLinksAsync(Arg.Any<System.Collections.Generic.IReadOnlyList<Guid>>(), LibraryLinkIntent.Download, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        (string Url, string Name, string Type, string Fallback) saved = Assert.Single(_script.Saves);
        Assert.Equal(("bien-ban.png", "application/pdf", "Tài liệu"), (saved.Name, saved.Type, saved.Fallback));
        Assert.Null(screen.DownloadErrorKey);
    }

    [Fact]
    public async Task ARoomThatBlocksSharing_IsSaid()
    {
        LibraryFileSnapshot file = LibraryData.File(kind: LibraryFileKind.Document);
        FileLibraryScreen screen = await this.OpenedAsync(file, new LibraryLinksSnapshot(
            OpStatus.Ok, [new LibraryLinkSnapshot(file.ObjectId, OpStatus.Forbidden, string.Empty, string.Empty, string.Empty)])).ConfigureAwait(true);

        await screen.DownloadAsync("x").ConfigureAwait(true);

        Assert.Equal("Files_Error_NoDownload", screen.DownloadErrorKey);
        Assert.Empty(_script.Saves);
    }

    [Theory]
    [InlineData(OpStatus.NotFound, "Files_Error_Gone")]
    [InlineData(OpStatus.Unavailable, "Files_Error_Busy")]
    [InlineData(OpStatus.RateLimited, "Files_Limit")]
    public async Task ALinkThatIsNotGiven_IsSaidInTheDialog(OpStatus status, string key)
    {
        LibraryFileSnapshot file = LibraryData.File();
        FileLibraryScreen screen = await this.OpenedAsync(file, new LibraryLinksSnapshot(
            OpStatus.Ok, [new LibraryLinkSnapshot(file.ObjectId, status, string.Empty, string.Empty, string.Empty)])).ConfigureAwait(true);

        Assert.Equal(key, screen.PictureErrorKey);
        Assert.Empty(_script.Opens);
    }

    [Fact]
    public async Task Forgetting_DropsRowsNamesAndTheOpenFile_AndStopsTheDialog()
    {
        LibraryFileSnapshot file = LibraryData.File();
        FileLibraryScreen screen = await this.OpenedAsync(file, LibraryData.Links([file.ObjectId], LibraryLinkIntent.Open, "Ba Thử")).ConfigureAwait(true);
        int closes = _script.Closes;

        screen.Forget();

        Assert.Empty(screen.Files);
        Assert.Null(screen.Selected);
        Assert.Null(screen.Figures);
        Assert.Empty(screen.SenderName);
        Assert.True(_script.Closes > closes);
    }

    private FileLibraryScreen Screen()
        => new(() => _client, static _ => true, _script, new StorageOptions { Origin = LibraryData.Store }, new FakeTimeProvider(), TimeZoneInfo.Utc, static () => false);

    private async Task<FileLibraryScreen> OpenedAsync(LibraryFileSnapshot file, LibraryLinksSnapshot links)
    {
        _ = _client.ListAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(LibraryData.Page(false, file)));
        _ = _client.GetLinksAsync(default!, default, default).ReturnsForAnyArgs(Task.FromResult(links));
        FileLibraryScreen screen = this.Screen();
        await screen.ShowAsync(new LibraryFilter()).ConfigureAwait(true);
        await screen.OpenAsync(file).ConfigureAwait(true);
        return screen;
    }
}
