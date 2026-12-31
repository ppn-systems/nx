// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceRateLimitNoticeTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
    private readonly LocalizationService _loc = new();

    [Fact]
    public async Task RateLimited_RepeatedWithinWindow_RestartsTimer()
    {
        IWorkspaceSession session = CreateSession(withRateLimit: true);
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            IRateLimitWorkspaceSession rl = (IRateLimitWorkspaceSession)session;
            rl.RateLimited += Raise.Event<Action>();
            _time.Advance(TimeSpan.FromSeconds(4));
            rl.RateLimited += Raise.Event<Action>();
            _time.Advance(TimeSpan.FromSeconds(4));
            Assert.True(vm.RateLimit.IsVisible);
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.False(vm.RateLimit.IsVisible);
        }
    }

    [Fact]
    public async Task Dispose_UnsubscribesFromRateLimitedEvent()
    {
        IWorkspaceSession session = CreateSession(withRateLimit: true);
        WorkspaceViewModel vm = this.Create(session);
        await vm.DisposeAsync().ConfigureAwait(true);

        ((IRateLimitWorkspaceSession)session).Received(1).RateLimited -= Arg.Any<Action>();
        ((IRateLimitWorkspaceSession)session).RateLimited += Raise.Event<Action>();
        Assert.False(vm.RateLimit.IsVisible);
    }

    [Fact]
    public async Task Dispose_StopsTheTimerOfAShownNotice()
    {
        IWorkspaceSession session = CreateSession(withRateLimit: true);
        WorkspaceViewModel vm = this.Create(session);
        ((IRateLimitWorkspaceSession)session).RateLimited += Raise.Event<Action>();
        await vm.DisposeAsync().ConfigureAwait(true);

        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.True(vm.RateLimit.IsVisible);
    }

    private WorkspaceViewModel Create(IWorkspaceSession session)
        => new(session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), _time);

    private static IWorkspaceSession CreateSession(bool withRateLimit)
    {
        IWorkspaceSession session = withRateLimit
            ? Substitute.For<IWorkspaceSession, IRateLimitWorkspaceSession>()
            : Substitute.For<IWorkspaceSession>();
        SessionStub.SignIn(session);
        return session;
    }
}
