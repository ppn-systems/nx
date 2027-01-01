// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions;

public sealed class LocalDataKeyShareServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    private readonly RequestContext _context = new(
        OrganizationId.NewVersion7(),
        MemberId.NewVersion7(),
        DeviceSessionId.NewVersion7(),
        Guid.NewGuid(),
        default,
        default,
        null!,
        0,
        1,
        CancellationToken.None);

    [Fact]
    public async Task Get_AsksForTheCallerNow_AndZeroesItsRandomCandidate()
    {
        ILocalDataKeyShareStore store = Substitute.For<ILocalDataKeyShareStore>();
        System.Collections.Generic.List<byte[]> references = [];
        System.Collections.Generic.List<byte[]> copies = [];
        _ = store.GetOrCreateAsync(default, default, default, null!, default, default)
            .ReturnsForAnyArgs(call =>
            {
                byte[] candidate = call.ArgAt<byte[]>(3);
                references.Add(candidate);
                copies.Add([.. candidate]);
                return Task.FromResult<byte[]?>([7, 8, 9]);
            });
        LocalDataKeyShareService service = new(store, new FakeTimeProvider(s_now));

        (OpStatus status, byte[] share) = await service.GetOrCreateAsync(_context);
        _ = await service.GetOrCreateAsync(_context);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal([7, 8, 9], share);
        _ = await store.Received(2).GetOrCreateAsync(
            _context.OrganizationId, _context.MemberId, _context.DeviceSessionId, Arg.Any<byte[]>(), s_now, Arg.Any<CancellationToken>());
        Assert.All(copies, static c => Assert.Equal(32, c.Length));
        Assert.All(copies, static c => Assert.Contains(c, static b => b != 0));
        Assert.NotEqual(copies[0], copies[1]);
        Assert.All(references, static r => Assert.True(r.All(static b => b == 0), "the candidate was not zeroed"));
    }

    [Fact]
    public async Task Get_WhenTheStoreGivesNothing_IsForbiddenWithAnEmptyValue()
    {
        ILocalDataKeyShareStore store = Substitute.For<ILocalDataKeyShareStore>();
        _ = store.GetOrCreateAsync(default, default, default, null!, default, default)
            .ReturnsForAnyArgs(Task.FromResult<byte[]?>(null));
        LocalDataKeyShareService service = new(store, new FakeTimeProvider(s_now));

        (OpStatus status, byte[] share) = await service.GetOrCreateAsync(_context);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(share);
    }
}
