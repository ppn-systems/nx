// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>What a member finds in the list of public channels, read under the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class PublicChannelListIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private OrganizationId _organization;
    private OrganizationId _other;
    private MemberId _caller;
    private MemberId _owner;
    private MemberId _stranger;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        (_organization, List<MemberId> members) = await _db.SeedOrganizationAsync("puba", 3).ConfigureAwait(false);
        (_caller, _owner) = (members[0], members[1]);
        (_other, List<MemberId> others) = await _db.SeedOrganizationAsync("pubb", 1).ConfigureAwait(false);
        _stranger = others[0];
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task List_HoldsOnlyOpenPublicChannelsOfTheOrganization_AndSaysWhichAreJoined()
    {
        RoomId news = await this.SeedAsync("Ban tin").ConfigureAwait(true);
        RoomId shared = await this.SeedAsync("Chung", joined: true).ConfigureAwait(true);
        RoomId training = await this.SeedAsync("Đào tạo").ConfigureAwait(true);
        RoomId closed = await this.SeedAsync("Da dong").ConfigureAwait(true);
        RoomId archived = await this.SeedAsync("Luu tru").ConfigureAwait(true);
        _ = await this.SeedAsync("Bi mat", RoomKind.PrivateChannel, joined: true).ConfigureAwait(true);
        _ = await _db.OpenDirectAsync(_organization, _caller, _owner).ConfigureAwait(true);
        _ = await _db.CreateChannelAsync(_other, RoomKind.PublicChannel, _stranger, [_stranger]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET closed_at = now() WHERE id = '{closed.Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET archived_at = now() WHERE id = '{archived.Value}'").ConfigureAwait(true);

        IReadOnlyList<PublicChannelRecord> channels = await this.ListAsync().ConfigureAwait(true);

        Assert.Equal([news, shared, training], channels.Select(static c => c.RoomId));
        Assert.Equal([false, true, false], channels.Select(static c => c.IsJoined));
        Assert.Equal([1, 2, 1], channels.Select(static c => c.MemberCount));
        Assert.Equal("Đào tạo", channels[2].Name);
        Assert.Equal("topic of Đào tạo", channels[2].Topic);
        Assert.Equal([training], (await this.ListAsync("dao tao").ConfigureAwait(true)).Select(static c => c.RoomId));
    }

    [Fact]
    public async Task NamePart_TakesPercentUnderscoreAndBackslashLiterally()
    {
        RoomId percent = await this.SeedAsync("Giam 50%").ConfigureAwait(true);
        _ = await this.SeedAsync("Giam 500").ConfigureAwait(true);
        RoomId underscore = await this.SeedAsync("a_b").ConfigureAwait(true);
        _ = await this.SeedAsync("axb").ConfigureAwait(true);
        RoomId backslash = await this.SeedAsync(@"c\d").ConfigureAwait(true);

        Assert.Equal([percent], (await this.ListAsync("%").ConfigureAwait(true)).Select(static c => c.RoomId));
        Assert.Equal([underscore], (await this.ListAsync("_").ConfigureAwait(true)).Select(static c => c.RoomId));
        Assert.Equal([backslash], (await this.ListAsync(@"\").ConfigureAwait(true)).Select(static c => c.RoomId));
    }

    [Fact]
    public async Task PagesOfTwo_GiveEachChannelOnce_AndAClosedCursorStillResolves()
    {
        RoomId first = await this.SeedAsync("Ban tin").ConfigureAwait(true);
        // Two names alike, one on each side of a page border: the id decides between them.
        RoomId[] alike = [await this.SeedAsync("Chung").ConfigureAwait(true), await this.SeedAsync("Chung").ConfigureAwait(true)];
        Array.Sort(alike, static (a, b) => string.CompareOrdinal(a.Value.ToString("N"), b.Value.ToString("N")));
        RoomId training = await this.SeedAsync("Đào tạo").ConfigureAwait(true);
        RoomId last = await this.SeedAsync("Kho").ConfigureAwait(true);

        IReadOnlyList<PublicChannelRecord> one = await this.ListAsync(limit: 2).ConfigureAwait(true);
        IReadOnlyList<PublicChannelRecord> two = await this.ListAsync(after: one[^1].RoomId, limit: 2).ConfigureAwait(true);
        IReadOnlyList<PublicChannelRecord> three = await this.ListAsync(after: two[^1].RoomId, limit: 2).ConfigureAwait(true);

        Assert.Equal([first, alike[0]], one.Select(static c => c.RoomId));
        Assert.Equal([alike[1], training], two.Select(static c => c.RoomId));
        Assert.Equal([last], three.Select(static c => c.RoomId));

        await _db.ExecAdminAsync($"UPDATE room SET closed_at = now() WHERE id = '{training.Value}'").ConfigureAwait(true);
        Assert.Equal([last], (await this.ListAsync(after: training).ConfigureAwait(true)).Select(static c => c.RoomId));
    }

    [Fact]
    public async Task CursorThatIsNotAPublicChannelOfTheOrganization_GivesAnEmptyPage()
    {
        _ = await this.SeedAsync("Kho").ConfigureAwait(true);
        // Its name sorts before the listed one, so a resolved cursor would give that one.
        RoomId secret = await this.SeedAsync("Ban kin", RoomKind.PrivateChannel).ConfigureAwait(true);
        RoomId foreign = await _db.CreateChannelAsync(_other, RoomKind.PublicChannel, _stranger, [_stranger]).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET name = 'Ban tin' WHERE id = '{foreign.Value}'").ConfigureAwait(true);

        Assert.Empty(await this.ListAsync(after: secret).ConfigureAwait(true));
        Assert.Empty(await this.ListAsync(after: foreign).ConfigureAwait(true));
        Assert.Empty(await this.ListAsync(after: RoomId.NewVersion7()).ConfigureAwait(true));
        _ = Assert.Single(await this.ListAsync().ConfigureAwait(true));
    }

    private Task<IReadOnlyList<PublicChannelRecord>> ListAsync(string query = "", RoomId after = default, int limit = 50)
        => _db.Rooms.ListPublicChannelsAsync(_organization, _caller, query, after, limit);

    private async Task<RoomId> SeedAsync(string name, RoomKind kind = RoomKind.PublicChannel, bool joined = false)
    {
        RoomId roomId = RoomId.NewVersion7();
        RoomRecord room = new()
        {
            OrganizationId = _organization,
            Id = roomId,
            Kind = kind,
            Name = name,
            Topic = $"topic of {name}",
            CreatedBy = _owner,
            CreatedAt = _db.Now,
            PostPolicy = RoomPostPolicy.AllMembers,
        };
        MemberId[] members = joined ? [_owner, _caller] : [_owner];
        _ = await _db.Rooms.CreateChannelAsync(
            _organization,
            room,
            [
                .. members.Select(m => new RoomMemberRecord
                {
                    OrganizationId = _organization,
                    RoomId = roomId,
                    MemberId = m,
                    Role = m == _owner ? RoomMemberRole.Owner : RoomMemberRole.Member,
                    JoinedAt = _db.Now,
                }),
            ]).ConfigureAwait(false);
        return roomId;
    }
}
