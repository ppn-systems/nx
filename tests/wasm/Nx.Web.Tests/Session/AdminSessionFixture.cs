// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Session;

/// <summary>An <see cref="AdminSession"/> over fakes, with the sign-in and token answers of one server.</summary>
public abstract class AdminSessionFixture : IAsyncLifetime
{
    protected static readonly Guid s_organization = Guid.CreateVersion7();
    protected static readonly Guid s_member = Guid.CreateVersion7();
    protected static readonly Guid s_deviceSession = Guid.CreateVersion7();

    private readonly List<AdminSession> _created = [];

    private protected InMemoryVault Vault { get; } = new();

    private protected RecordingLock Lock { get; } = new();

    private protected FakeSocketSessionFactory Factory { get; } = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    private protected AdminSession Create(ISocketSessionFactory factory, TimeProvider time, ServerOptions? options = null, ServerTrust? trust = null)
    {
        options ??= new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(options, "admin.example.com", factory, this.Vault, this.Lock, time, trust ?? InMemoryServerKeyStore.ConfiguredTrust(options));
        this._created.Add(admin);
        return admin;
    }

    /// <summary>Queues a connection whose password sign-in succeeds; no permission named means all of them.</summary>
    protected ISocketSession QueueSignIn(bool mustChange, params string[] permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "nxs_signin",
                s_organization,
                s_member,
                s_deviceSession,
                "Owner",
                permissions.Length == 0 ? ["*"] : permissions,
                mustChange,
                string.Empty)));
        _ = session.DeviceSessions.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        this.Factory.Enqueue(session);
        return session;
    }

    protected static SessionAuthOutcome AuthOk(string rotated, params string[] permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return new(OpStatus.Ok, IdentityAuthFailure.None, rotated, s_organization, s_member, s_deviceSession, "Owner", permissions.Length == 0 ? ["*"] : permissions);
    }
}
