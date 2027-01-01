// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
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
            RoomId = Guid.CreateVersion7(),
        };

        string address = filter.ToAddress();

        Assert.StartsWith("files?kind=document&where=customers&sort=biggest&from=2026-03-01&to=2026-03-10&min=5&sender=", address, StringComparison.Ordinal);
        Assert.Equal(filter, LibraryFilter.FromAddress(address));
        Assert.Equal(8, filter.Count);
        Assert.Equal("files", new LibraryFilter().ToAddress());
        Assert.Equal(new LibraryFilter(), LibraryFilter.FromAddress("files?kind=nope&from=yesterday&sender=Minh&other"));
    }

    // What is set, in order, and what stands then.
    [Theory]
    [InlineData("sender,room", "sender,room")]
    [InlineData("room,sender", "sender,room")]
    [InlineData("sender,room,conversation", "conversation")]
    [InlineData("sender,room,contact", "contact")]
    [InlineData("conversation,contact", "contact")]
    [InlineData("contact,conversation", "conversation")]
    [InlineData("conversation,sender", "sender")]
    [InlineData("contact,room", "room")]
    [InlineData("contact,sender,room", "sender,room")]
    public void AMemberAndARoomStandTogether_AConversationOrAContactStandsAlone(string set, string stands)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(stands);
        string[] names = ["sender", "room", "conversation", "contact"];
        Guid[] ids = [.. names.Select(static _ => Guid.CreateVersion7())];

        // The same order in an address typed by hand: the later of two that exclude each other wins.
        LibraryFilter filter = LibraryFilter.FromAddress(
            "files?" + string.Join('&', set.Split(',').Select(name => name + "=" + Id(name).ToString("D"))));

        Guid[] expected = [.. names.Select(name => stands.Split(',').Contains(name) ? Id(name) : Guid.Empty)];
        LibraryQuery query = filter.ToQuery(TimeZoneInfo.Utc, null);
        Guid[] asked = [query.SenderMemberId, query.RoomId, query.ConversationId, query.SenderContactId];
        Assert.Equal(expected.AsEnumerable(), asked);
        Assert.Equal("files?" + string.Join('&', stands.Split(',').Select(name => name + "=" + Id(name).ToString("D"))), filter.ToAddress());
        Assert.Equal(filter, LibraryFilter.FromAddress(filter.ToAddress()));
        Assert.Equal(stands.Split(',').Length, filter.Count);

        Guid Id(string name) => ids[Array.IndexOf(names, name)];
    }

    [Fact]
    public void TakingOneAway_LeavesTheOthers()
    {
        LibraryFilter both = new() { SenderId = Guid.CreateVersion7(), RoomId = Guid.CreateVersion7() };

        Assert.Equal(new LibraryFilter { RoomId = both.RoomId }, both with { SenderId = Guid.Empty });
        Assert.Equal(new LibraryFilter { SenderId = both.SenderId }, both with { RoomId = Guid.Empty });
        Assert.Equal(both, both with { ConversationId = Guid.Empty, ContactId = Guid.Empty });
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
