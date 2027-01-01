// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>Which pictures are asked for and when, over a fake script and fake clients with a fake clock.</summary>
public sealed class PortraitLoaderTests : IDisposable
{
    private readonly FakeTimeProvider _time = new();
    private readonly FakePortraitScript _script = new();
    private readonly IMemberSocketClient _members = Substitute.For<IMemberSocketClient>();
    private readonly IStorageSocketClient _storage = Substitute.For<IStorageSocketClient>();
    private readonly Dictionary<Guid, Guid> _pictures = [];
    private readonly List<PortraitLoader> _created = [];
    private PortraitContext _context = new(SignedIn: true, Offline: false, Guid.CreateVersion7(), "server");
    private Func<Guid, ObjectDownloadLinkOutcome> _link = static picture => new(OpStatus.Ok, "https://store.example.com/" + picture);

    // How the server answers the request for picture ids.
    private Func<IReadOnlyList<Guid>, Task<(OpStatus, IReadOnlyDictionary<Guid, Guid>)>> _ids;

    public PortraitLoaderTests()
    {
        _ids = members => Task.FromResult(this.Answer(members));
        _ = _members.GetMemberPicturesAsync(default!, default).ReturnsForAnyArgs(call => _ids(call.ArgAt<IReadOnlyList<Guid>>(0)));
        _ = _storage.RequestObjectDownloadLinkAsync(default, default).ReturnsForAnyArgs(call => Task.FromResult(_link(call.ArgAt<Guid>(0))));
    }

    public void Dispose() => _created.ForEach(static loader => loader.Dispose());

    private (OpStatus, IReadOnlyDictionary<Guid, Guid>) Answer(IReadOnlyList<Guid> members)
        => (OpStatus.Ok, members.Where(_pictures.ContainsKey).ToDictionary(m => m, m => _pictures[m]));

    private static Task<(OpStatus, IReadOnlyDictionary<Guid, Guid>)> Refused(OpStatus status)
        => Task.FromResult((status, (IReadOnlyDictionary<Guid, Guid>)new Dictionary<Guid, Guid>()));

    private int IdRequests => _members.ReceivedCalls().Count();

    private int LinkRequests => _storage.ReceivedCalls().Count();

    private async Task<PortraitLoader> CreateAsync(string origin = "https://store.example.com")
    {
        PortraitLoader loader = new(
            _script, () => _members, () => _storage, new StorageOptions { Origin = origin }, _time, () => _context);
        _created.Add(loader);
        await loader.WatchAsync("table").ConfigureAwait(true);
        return loader;
    }

    private Guid Member(bool withPicture = true)
    {
        Guid member = Guid.CreateVersion7();
        if (withPicture)
        {
            _pictures[member] = Guid.CreateVersion7();
        }

        return member;
    }

    private List<PortraitSighting> Show(int count, bool withPicture = true)
    {
        List<PortraitSighting> shown = [.. Enumerable.Range(0, count).Select(_ => _script.Sighting(this.Member(withPicture)))];
        _script.Report("table", [.. shown]);
        return shown;
    }

    private void Hide(IEnumerable<PortraitSighting> sightings)
        => _script.Report("table", [.. sightings.Select(static s => s with { Shown = false })]);

    private void Wait() => _time.Advance(PortraitLoader.Dwell);

    [Fact]
    public async Task RowsOnScreen_AreAskedInOneRequest_AndDrawn()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);

        _ = this.Show(12);
        Assert.Equal(0, this.IdRequests);
        this.Wait();

        Assert.Equal(1, this.IdRequests);
        Assert.Equal(12, this.LinkRequests);
        Assert.Equal(12, _script.Drawn.Count);
    }

    [Fact]
    public async Task ARowThatPassesBy_AsksNothing()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);

        List<PortraitSighting> passing = this.Show(5);
        _time.Advance(PortraitLoader.Dwell / 2);
        this.Hide(passing);
        this.Wait();

        Assert.Equal(0, this.IdRequests);
        Assert.Equal(0, this.LinkRequests);
    }

    [Fact]
    public async Task NeverMoreThanThreeTransfersAtOnce_AndARowScrolledAwayLeavesItsPlace()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        _script.Held = new TaskCompletionSource();

        List<PortraitSighting> shown = this.Show(12);
        this.Wait();
        Assert.Equal(3, _script.Loads.Count);

        // All but the running ones leave: nothing more is asked when those finish.
        this.Hide(shown);
        _script.Held.SetResult();
        await Task.Yield();

        Assert.Equal(3, _script.Loads.Count);
        Assert.Equal(3, this.LinkRequests);
    }

    [Fact]
    public async Task ARowSeenBeforeIsDrawnFromItsCopy_WithoutANewLink()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        List<PortraitSighting> first = this.Show(3);
        this.Wait();
        this.Hide(first);
        _script.Drawn.Clear();

        _script.Report("table", [.. first]);

        Assert.Equal(3, _script.Drawn.Count);
        Assert.Equal(3, this.LinkRequests);
        Assert.Equal(1, this.IdRequests);
    }

    [Fact]
    public async Task OfFiveThousandRows_OnlyThoseOnScreenAreAskedFor_AndScrollingBackAsksNothingAgain()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        List<PortraitSighting> rows = [.. Enumerable.Range(0, 5000).Select(_ => _script.Sighting(this.Member()))];
        PortraitSighting[] first = [.. rows.Take(12)];
        _script.Report("table", first);
        this.Wait();

        // Down three hundred rows without stopping, and back.
        this.Hide(first);
        foreach (PortraitSighting[] passing in rows.Skip(12).Take(300).Chunk(12))
        {
            _script.Report("table", passing);
            _time.Advance(PortraitLoader.Dwell / 4);
            this.Hide(passing);
        }

        _script.Report("table", first);
        this.Wait();

        Assert.Equal(1, this.IdRequests);
        Assert.Equal(12, this.LinkRequests);
    }

    [Fact]
    public async Task ARowThatSaysItsPicture_AsksForNoIds()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);

        _script.Report("table", _script.Sighting(Guid.CreateVersion7(), Guid.CreateVersion7()), _script.Sighting(Guid.CreateVersion7(), Guid.Empty));
        this.Wait();

        Assert.Equal(0, this.IdRequests);
        Assert.Equal(1, this.LinkRequests);
        _ = Assert.Single(_script.Drawn);
    }

    [Fact]
    public async Task AfterTheBudget_OnlyTheHeadStillLoads()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        _script.Answer = static _ => (PortraitLoadResult.Drawn, PortraitLoader.Budget);
        _ = this.Show(1);
        this.Wait();

        _ = this.Show(2);
        _script.Report("table", _script.Sighting(this.Member(), head: true));
        this.Wait();

        Assert.Equal(2, this.LinkRequests);
    }

    [Theory]
    [InlineData(true, "https://store.example.com")]
    [InlineData(false, "")]
    public async Task WithoutAnAddressOrAConnection_NothingIsAsked(bool offline, string origin)
    {
        _ = await this.CreateAsync(origin).ConfigureAwait(true);
        _context = _context with { Offline = offline };

        _ = this.Show(3);
        this.Wait();

        Assert.Equal(0, this.IdRequests);
        Assert.Equal(0, this.LinkRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AServerThatDoesNotAnswerTheRequest_IsAskedOnce_UntilTheNextLoad(bool throws)
    {
        PortraitLoader loader = await this.CreateAsync().ConfigureAwait(true);
        _ids = _ => throws
            ? Task.FromException<(OpStatus, IReadOnlyDictionary<Guid, Guid>)>(new TimeoutException())
            : Refused(OpStatus.Unavailable);

        for (int i = 0; i < 4; i++)
        {
            _ = this.Show(2);
            this.Wait();
        }

        Assert.Equal(1, this.IdRequests);
        loader.Refresh();
        Assert.Equal(2, this.IdRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefusalForComingTooFast_RestsEveryPictureRequest(bool fromTheLink)
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        if (fromTheLink)
        {
            _link = static _ => new(OpStatus.RateLimited, string.Empty);
        }
        else
        {
            _ids = static _ => Refused(OpStatus.RateLimited);
        }

        _ = this.Show(1);
        this.Wait();
        int asked = this.IdRequests + this.LinkRequests;

        _ = this.Show(1);
        this.Wait();
        Assert.Equal(asked, this.IdRequests + this.LinkRequests);

        _time.Advance(PortraitLoader.Pause);
        Assert.True(this.IdRequests + this.LinkRequests > asked);
    }

    [Fact]
    public async Task ALinkThatFindsNothing_HasTheIdReadOnceMore()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        _link = static _ => new(OpStatus.NotFound, string.Empty);

        _ = this.Show(1);
        this.Wait();

        Assert.Equal(2, this.IdRequests);
        Assert.Equal(2, this.LinkRequests);
        Assert.Empty(_script.Drawn);
    }

    [Theory]
    [InlineData(PortraitLoadResult.ForeignOrigin, 1)]
    [InlineData(PortraitLoadResult.Failed, 3)]
    public async Task AStoreThatGivesNoUsableAnswer_IsNotAskedForEveryRow(PortraitLoadResult result, int transfers)
    {
        PortraitLoader loader = await this.CreateAsync().ConfigureAwait(true);
        _script.Answer = _ => (result, 0);

        for (int i = 0; i < 6; i++)
        {
            _ = this.Show(1);
            this.Wait();
        }

        Assert.Equal(transfers, _script.Loads.Count);
        loader.Refresh();
        Assert.True(_script.Loads.Count > transfers);
    }

    [Fact]
    public async Task ThreeUnreadablePictures_StopNothing_AndAreNotLoadedAgain()
    {
        PortraitLoader loader = await this.CreateAsync().ConfigureAwait(true);
        _script.Answer = static _ => (PortraitLoadResult.Unreadable, 10);
        _ = this.Show(3);
        this.Wait();
        _script.Answer = static _ => (PortraitLoadResult.Drawn, 10);

        _ = this.Show(1);
        this.Wait();
        loader.Refresh();
        this.Wait();

        _ = Assert.Single(_script.Drawn);
        Assert.Equal(4, _script.Loads.Count);
    }

    [Fact]
    public async Task ALoad_ReadsThePictureIdsAgain()
    {
        PortraitLoader loader = await this.CreateAsync().ConfigureAwait(true);
        PortraitSighting row = Assert.Single(this.Show(1));
        this.Wait();

        _pictures[row.Member] = Guid.CreateVersion7();
        loader.Refresh();
        Assert.Equal(_pictures[row.Member], _script.Drawn[row.Key].Picture);

        _ = _pictures.Remove(row.Member);
        loader.Refresh();
        Assert.Empty(_script.Drawn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SigningOutOrAnotherAccount_DropsEverything_AndALateAnswerDrawsNothing(bool otherAccount)
    {
        PortraitLoader loader = await this.CreateAsync().ConfigureAwait(true);
        _script.Held = new TaskCompletionSource();
        _ = this.Show(1);
        this.Wait();

        _context = otherAccount ? _context with { Member = Guid.CreateVersion7() } : _context with { SignedIn = false };
        loader.Follow();
        Assert.Equal(1, _script.Clears);
        _script.Held.SetResult();
        await Task.Yield();

        Assert.Equal(1, this.LinkRequests);
        Assert.Equal(1, this.IdRequests);
    }

    [Fact]
    public async Task AfterAReconnect_TheRowsOnScreenAreAskedAgain()
    {
        PortraitLoader loader = await this.CreateAsync().ConfigureAwait(true);
        _context = _context with { Offline = true };
        loader.Follow();
        _ = this.Show(2);
        this.Wait();
        Assert.Equal(0, this.IdRequests);

        _context = _context with { Offline = false };
        loader.Follow();

        Assert.Equal(1, this.IdRequests);
        Assert.Equal(2, _script.Drawn.Count);
    }
}
