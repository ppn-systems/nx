// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Shell.Services.Connection;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Shell.Services.Session;
using Nx.Socket.Sessions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>The store of a session that opens: what waits for it, and what ends it.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ClosedSessionWiringTests : IDisposable
{
    private readonly ClosedDataHarness _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task StoredMemberNames_AreAskedForOnceTheStoreIsOpen()
    {
        CustomerStoreGate gate = new(local: null, "0123456789abcdef", _app.Time, isClosedAtStart: true);
        Task<IReadOnlyList<MemberNameEntry>> names = gate.LoadMemberNamesAsync();
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef", _app.Time);
        MemberNameEntry stored = new(Guid.CreateVersion7(), "Lan", false);
        await store.SaveMemberNamesAsync([stored]).ConfigureAwait(true);

        Assert.False(names.IsCompleted);
        gate.Open(store);

        Assert.Equal(stored, Assert.Single(await names.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true)));
    }

    [Fact]
    public async Task ADisposeWhileTheStoreOpens_WaitsForIt_AndReleasesItsKey()
    {
        TaskCompletionSource<OpenedLocalData> opening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SessionServer server = new(ClosedDataHarness.ServerKey, "chat.example.test:443", "wss://chat.example.test/ws/");
        Guid organization = ClosedDataHarness.Organization("acme");
        SessionVaultEntry entry = new(
            new SessionVaultKey(ClosedDataHarness.ServerKey, "acme", Guid.CreateVersion7()),
            server.HostKey,
            server.WebSocketUrl,
            organization,
            "Tôi",
            "me@example.test",
            "token-acme",
            1);
        InMemorySessionTokenVault vault = new();
        await vault.WriteAsync(entry).ConfigureAwait(true);
        SessionLifecycle lifecycle = new(new SocketSessionTransport(_app.Socket), vault, server, TimeProvider.System);
        SocketWorkspaceSession session = new(
            new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
                Server = new PinnedServerEndpoint { HostKey = server.HostKey, WebSocketUrl = server.WebSocketUrl, ServerPublicKeyHex = ClosedDataHarness.ServerKey },
                OrganizationId = organization,
                OrganizationName = "acme",
                OrganizationSlug = "acme",
                MemberId = entry.Key.MemberId,
                DisplayName = "Tôi",
                EffectivePermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            },
            _app.Socket,
            lifecycle: lifecycle,
            openLocalData: (_, _) =>
            {
                _ = asked.TrySetResult();
                return opening.Task;
            });
        lifecycle.Resume(entry);
        Task<bool> open = session.OpenLocalDataAsync();
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Task dispose = session.DisposeAsync().AsTask();
        await Task.Delay(100).ConfigureAwait(true);
        Assert.False(dispose.IsCompleted);

        IDisposable lease = Substitute.For<IDisposable>();
        opening.SetResult(new OpenedLocalData(new InMemoryLocalWorkspaceStore("0123456789abcdef"), lease));
        _ = await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        await dispose.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        lease.Received(1).Dispose();
    }
}
