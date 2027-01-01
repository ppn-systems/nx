// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.FileLibrary;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.FileLibrary;

/// <summary>The budgets of the small pictures: how many links, how many transfers, how many bytes, and when to stop.</summary>
public sealed class FileLibraryLoaderTests : IDisposable
{
    private readonly FakeTimeProvider _time = new();
    private readonly FakeLibraryScript _script = new();
    private readonly IFileLibrarySocketClient _client = Substitute.For<IFileLibrarySocketClient>();
    private readonly List<int> _packets = [];
    private readonly Guid[] _files = [.. Enumerable.Range(0, 30).Select(static _ => Guid.CreateVersion7())];
    private readonly LibraryTileLoader _loader;
    private PortraitContext _context = new(true, false, Guid.CreateVersion7(), "server");
    private Func<IReadOnlyList<Guid>, LibraryLinksSnapshot> _answer = static ids => LibraryData.Links(ids, LibraryLinkIntent.Tiles);

    public FileLibraryLoaderTests()
    {
        _ = _client.GetLinksAsync(default!, default, default).ReturnsForAnyArgs(call =>
        {
            IReadOnlyList<Guid> ids = call.ArgAt<IReadOnlyList<Guid>>(0);
            _packets.Add(ids.Count);
            return Task.FromResult(_answer(ids));
        });
        _loader = new LibraryTileLoader(
            _script, () => _client, new StorageOptions { Origin = LibraryData.Store }, _time, () => _context);
    }

    public void Dispose() => _loader.Dispose();

    [Fact]
    public async Task LinksAreAskedInPacketsOfTwelve_NoMoreThanTwoASecond_AndThreeTransfersRunAtOnce()
    {
        _script.Holds = true;
        await this.WatchAsync().ConfigureAwait(true);
        _ = _script.Show(_files);

        this.Advance(LibraryTileLoader.Dwell);

        Assert.Equal([12], _packets);
        Assert.Equal(LibraryTileLoader.MaxTransfers, _script.Loads.Count);

        await _script.ReleaseAsync().ConfigureAwait(true);
        this.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Equal([12], _packets);
        this.Advance(TimeSpan.FromMilliseconds(100));
        this.Advance(LibraryTileLoader.Gap);

        Assert.Equal([12, 12, 6], _packets);
        Assert.Equal(30, _script.Loads.Count);
    }

    [Fact]
    public async Task OnlyCardsStillOnScreen_WhoseFileMayLoadByItself_AreAsked()
    {
        await this.WatchAsync(may: file => file != _files[1]).ConfigureAwait(true);
        LibrarySighting[] shown = _script.Show(_files[0], _files[1], _files[2]);
        _script.Hide(shown[2]);

        this.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(_files[0], Assert.Single(_script.Loads).File);
        Assert.Equal([1], _packets);
    }

    [Fact]
    public async Task AWaitingCard_WhoseFileIsClosedByTheNextList_GetsNoLink()
    {
        bool open = true;
        await this.WatchAsync(may: _ => open).ConfigureAwait(true);
        _ = _script.Show(_files[0]);

        open = false;
        this.Advance(TimeSpan.FromSeconds(1));

        Assert.Empty(_packets);
    }

    [Fact]
    public async Task ACopyIsDrawnAgain_WithoutAnotherLink()
    {
        await this.WatchAsync().ConfigureAwait(true);
        LibrarySighting[] shown = _script.Show(_files[0]);
        this.Advance(TimeSpan.FromSeconds(1));
        _script.Hide(shown);

        _ = _script.Show(_files[0]);
        this.Advance(TimeSpan.FromSeconds(1));

        _ = Assert.Single(_packets);
        _ = Assert.Single(_script.Loads);
    }

    [Fact]
    public async Task AfterTheBytesOfASignIn_APressIsAskedFor()
    {
        _script.Answer = static _ => (LibraryPicture.Drawn, LibraryTileLoader.Budget);
        await this.WatchAsync().ConfigureAwait(true);
        _ = _script.Show(_files[0]);
        this.Advance(TimeSpan.FromSeconds(1));

        _ = _script.Show(_files[1]);
        this.Advance(TimeSpan.FromSeconds(1));
        Assert.True(_loader.IsBudgetReached);
        _ = Assert.Single(_packets);

        _loader.Continue();
        this.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, _packets.Count);
        Assert.False(_loader.IsBudgetReached);
    }

    [Fact]
    public async Task ARefusalForTheHour_StopsAsking()
    {
        _answer = static ids => new LibraryLinksSnapshot(
            OpStatus.Ok, [.. ids.Select(static id => new LibraryLinkSnapshot(id, OpStatus.RateLimited, string.Empty, string.Empty, string.Empty))]);
        await this.WatchAsync().ConfigureAwait(true);
        _ = _script.Show(_files[0]);
        this.Advance(TimeSpan.FromSeconds(1));
        _ = _script.Show(_files[1]);
        this.Advance(TimeSpan.FromMinutes(5));

        Assert.True(_loader.IsLimitReached);
        _ = Assert.Single(_packets);
        Assert.Empty(_script.Loads);
    }

    [Fact]
    public async Task ALinkThatWasNotReady_IsTriedOnceMore_AndNoMore()
    {
        _answer = static ids => new LibraryLinksSnapshot(
            OpStatus.Ok, [.. ids.Select(static id => new LibraryLinkSnapshot(id, OpStatus.Unavailable, string.Empty, string.Empty, string.Empty))]);
        await this.WatchAsync().ConfigureAwait(true);
        _ = _script.Show(_files[0]);

        this.Advance(TimeSpan.FromSeconds(1));
        this.Advance(LibraryTileLoader.Retry);
        this.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(2, _packets.Count);
    }

    [Fact]
    public async Task APressAfterFailures_AsksForTheCardsThatFailedAgain()
    {
        _script.Answer = static _ => (LibraryPicture.Failed, 0);
        await this.WatchAsync().ConfigureAwait(true);
        _ = _script.Show(_files[0], _files[1], _files[2]);
        this.Advance(TimeSpan.FromSeconds(1));
        Assert.True(_loader.IsStoreFailing);

        _script.Answer = static _ => (LibraryPicture.Drawn, 1000);
        _loader.Continue();
        this.Advance(LibraryTileLoader.Gap);

        Assert.Equal([3, 3], _packets);
        Assert.Equal(6, _script.Loads.Count);
    }

    [Fact]
    public async Task AStorageThatKeepsFailing_IsLeftAlone_UntilAPress()
    {
        _script.Answer = static _ => (LibraryPicture.Failed, 0);
        await this.WatchAsync().ConfigureAwait(true);
        _ = _script.Show(_files[..6]);
        this.Advance(TimeSpan.FromSeconds(1));

        Assert.True(_loader.IsStoreFailing);
        Assert.Equal(3, _script.Loads.Count);
    }

    [Fact]
    public async Task ASlowStorage_HoldsThreeTransfers_AndWhatArrivesAfterLeavingDoesNothing()
    {
        _script.Holds = true;
        await this.WatchAsync().ConfigureAwait(true);
        _ = _script.Show(_files[..6]);
        this.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(3, _script.Loads.Count);

        _loader.Leave();
        await _script.ReleaseAsync().ConfigureAwait(true);
        this.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(3, _script.Loads.Count);
        _ = Assert.Single(_packets);
        Assert.Equal(1, _script.Clears);
        Assert.Null(_script.Watched);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SigningOutOrAnotherAccount_DropsEverything(bool anotherAccount)
    {
        await this.WatchAsync().ConfigureAwait(true);
        _ = _script.Show(_files[0]);
        this.Advance(TimeSpan.FromSeconds(1));

        _context = anotherAccount ? _context with { Member = Guid.CreateVersion7() } : _context with { SignedIn = false };
        _loader.Follow();

        Assert.Equal(1, _script.Clears);
        Assert.Null(_script.Watched);
    }

    [Fact]
    public async Task WithoutAStorageAddress_NothingIsAsked()
    {
        using LibraryTileLoader loader = new(_script, () => _client, new StorageOptions(), _time, () => _context);
        await loader.WatchAsync("files-page", static _ => true, static () => { }).ConfigureAwait(true);
        _ = _script.Show(_files[0]);
        this.Advance(TimeSpan.FromSeconds(1));

        Assert.Empty(_packets);
    }

    private Task WatchAsync(Func<Guid, bool>? may = null) => _loader.WatchAsync("files-page", may ?? (static _ => true), static () => { });

    private void Advance(TimeSpan time) => _time.Advance(time);
}
