// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Shell;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Platform.Vault;
using Nx.Shell.Services.Connection;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.ScopeKeys;
using Nx.UI.Storage.Privacy;
using Nx.UI.Storage.Trust;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>
/// The app over the real gateway, sessions, key files and databases; only the socket is a double, whose network,
/// account and value the test turns on and off.
/// </summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
[SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The socket is an NSubstitute double.")]
internal sealed class ClosedDataHarness : IDisposable
{
    public const string ServerKey = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";

    public static readonly Guid Room = Guid.Parse("01930000-0000-7000-8000-0000000000c1");

    public static readonly Guid OtherRoom = Guid.Parse("01930000-0000-7000-8000-0000000000c2");

    private static readonly Guid s_member = Guid.Parse("01930000-0000-7000-8000-0000000000b1");

    public ClosedDataHarness()
    {
        this.Socket = Substitute.For<ISocketSession>();
        _ = this.Socket.IsNegotiated.Returns(_ => this.IsOnline);
        _ = this.Socket.PingAsync(Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(this.IsOnline));
        _ = this.Socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>())
            .Returns(_ => this.IsOnline
                ? Task.FromResult(new WireHelloOutcome(WireHelloStatus.Ok, 0))
                : Task.FromException<WireHelloOutcome>(new IOException("down")));
        // A conversation is opened in some tests; its board is not there to load.
        _ = this.Socket.Rooms.ListRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<RoomBoardItemSnapshot>)>((OpStatus.Forbidden, [])));
        _ = this.Socket.DeviceSessions.SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = this.Socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                string slug = call.ArgAt<string>(0);
                return new SignInWithPasswordOutcome(OpStatus.Ok, IdentityAuthFailure.None, "token-" + slug, Organization(slug), s_member, Guid.CreateVersion7(), "Tôi", [], false, string.Empty)
                {
                    OrganizationName = slug,
                };
            });
        _ = this.Socket.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                string slug = call.ArgAt<string>(0).Split('-')[1];
                bool isLocked = this.Locked.Contains(slug);
                return new SessionAuthOutcome(
                    isLocked ? OpStatus.Unauthorized : OpStatus.Ok,
                    IdentityAuthFailure.None,
                    "token-" + slug,
                    Organization(slug),
                    s_member,
                    Guid.CreateVersion7(),
                    "Tôi",
                    [])
                {
                    OrganizationName = slug,
                };
            });
        _ = this.Socket.DeviceSessions.GetLocalDataKeyShareAsync(Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                this.ShareRequests++;
                if (this.ShareRefusal is { } refusal)
                {
                    return Task.FromResult(LocalDataKey.Outcome(LocalDataKeyShareResult.Refused, refusal, []));
                }

                return Task.FromResult(this.IsOnline
                    ? LocalDataKey.Outcome(LocalDataKeyShareResult.Received, OpStatus.Ok, [.. LocalDataKey.Share])
                    : LocalDataKey.Outcome(LocalDataKeyShareResult.NoAnswer, OpStatus.Fault, []));
            });
    }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "nx-closed-" + Guid.NewGuid().ToString("N"));

    public DatedTime Time { get; } = new();

    public ISocketSession Socket { get; }

    public bool IsOnline { get; set; } = true;

    /// <summary>How many of the next sockets cannot be made.</summary>
    public int FactoryFaults { get; set; }

    public string VaultPath => Path.Combine(this.Root, "sessions.bin");

    /// <summary>Organizations whose account an administrator locked.</summary>
    public HashSet<string> Locked { get; } = new(StringComparer.Ordinal);

    public int ShareRequests { get; private set; }

    /// <summary>How many sessions the gateways made, each over its own socket.</summary>
    public int SessionsMade { get; private set; }

    /// <summary>What the server refuses its value with, or <see langword="null"/>.</summary>
    public OpStatus? ShareRefusal { get; set; }

    /// <summary>The time the device says passed since its start, on top of nothing: moved for a sleep.</summary>
    public TimeSpan SinceBoot { get; set; }

    public static Guid Organization(string slug)
        => Guid.Parse($"01930000-0000-7000-8000-{Math.Abs(string.GetHashCode(slug, StringComparison.Ordinal)):d12}");

    private JsonFilePrivacyAckStore Acknowledged() => new(Path.Combine(this.Root, "privacy"));

    public FileScopeKeyStore Keys() => new(Path.Combine(this.Root, "scopes"), retryDelay: static (_, _) => Task.CompletedTask);

    /// <summary>The key file and database of an account, by name.</summary>
    public Dictionary<string, byte[]> DataFiles(string scopeKey)
        => Directory.GetFiles(Path.Combine(this.Root, "scopes", scopeKey))
            .Where(static f => !f.EndsWith(".lock", StringComparison.Ordinal) && !f.EndsWith(".json", StringComparison.Ordinal))
            .ToDictionary(static f => Path.GetFileName(f), File.ReadAllBytes, StringComparer.Ordinal);

    public async Task<byte[]> DataKeyAsync(string scopeKey)
    {
        FileScopeKeyStore keys = this.Keys();
        using IDisposable lease = keys.Unlock(scopeKey, LocalDataKey.Share);
        return await keys.GetOrCreateDatabaseKeyAsync(scopeKey).ConfigureAwait(true);
    }

    // As one process: the vault and the key files are read again from disk.
    public ServerConnectionGateway Gateway()
        => ShellApplication.CreateGateway(
            new JsonFileKnownHostStore(Path.Combine(this.Root, "known_hosts.json")),
            new FileSessionTokenVault(Path.Combine(this.Root, "sessions.bin"), retryDelay: static _ => { }),
            this.Keys(),
            time: this.Time,
            socketFactory: (_, _) =>
            {
                if (this.FactoryFaults > 0)
                {
                    this.FactoryFaults--;
                    throw new InvalidOperationException("no socket");
                }

                this.SessionsMade++;
                return this.Socket;
            });

    // Wired as ShellApplication wires it: the gateway is also what releases a session that is gone.
    public AppShellViewModel Shell(IUIDispatcher? dispatcher = null)
    {
        ServerConnectionGateway gateway = this.Gateway();
        return FakeWorkspaceShell.Create(
            dispatcher ?? new SingleThreadUIDispatcher(),
            this.Time,
            startInWorkspace: false,
            connectionGateway: gateway,
            sinceBoot: () => this.SinceBoot,
            privacyNoticeClients: gateway,
            privacyAckStore: this.Acknowledged());
    }

    /// <summary>A run of the app that signs in, stores a draft and ends.</summary>
    public async Task<string> SignInAndLeaveDraftAsync(string slug, string draft)
    {
        ServerConnectionGateway gateway = this.Gateway();
        PinnedServerEndpoint server = new() { HostKey = "chat.example.test:443", WebSocketUrl = "wss://chat.example.test/ws/", ServerPublicKeyHex = ServerKey };
        _ = await gateway.TrustAndPinHostAsync(server).ConfigureAwait(true);
        PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(server, slug, "me@example.test", "pw").ConfigureAwait(true);
        Assert.True(outcome.Succeeded);
        IWorkspaceSession session = outcome.Session!;
        await using (session.ConfigureAwait(true))
        {
            await LocalDataKey.OpenAsync(session).ConfigureAwait(true);
            await session.SaveDraftAsync(Room, new RoomDraftState(draft, null, ComposerMode.PublicReply)).ConfigureAwait(true);
        }

        await this.Acknowledged()
            .SaveAsync(outcome.Session!.Account.ScopeKey, new PrivacyAckRecord(PrivacyNoticeContent.CurrentVersion, 1))
            .ConfigureAwait(true);
        await this.StoreRoomsAsync(outcome.Session!.Account.ScopeKey).ConfigureAwait(true);
        return outcome.Session!.Account.ScopeKey;
    }

    // A stored list of conversations: the workspace shows it, whatever the double of the server answers to a load.
    private async Task StoreRoomsAsync(string scopeKey)
    {
        FileScopeKeyStore keys = this.Keys();
        using IDisposable lease = keys.Unlock(scopeKey, LocalDataKey.Share);
        byte[] key = await keys.GetOrCreateDatabaseKeyAsync(scopeKey).ConfigureAwait(true);
        LocalWorkspaceStore store = await LocalWorkspaceStore
            .OpenOnDiskAsync(scopeKey, keys.GetStoreDirectory(scopeKey), databaseKey: key)
            .ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            foreach (Guid roomId in new[] { Room, OtherRoom })
            {
                await store.UpsertRoomAsync(new ConversationRoomItem
                {
                    RoomId = roomId,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "phòng " + roomId.ToString()[^2..],
                    LastActivityAtUtc = this.Time.GetUtcNow().AddMinutes(roomId == Room ? 1 : 0),
                }).ConfigureAwait(true);
            }
        }
    }

    /// <summary>Runs what is queued on the test's thread until <paramref name="condition"/> holds.</summary>
    public async Task UntilAsync(Func<bool> condition, TimeSpan? step = null)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The app did not get there.");
            if (step is { } by)
            {
                this.Time.Advance(by);
            }

            await Task.Delay(10).ConfigureAwait(true);
        }
    }

    /// <summary>Moves the clock and lets everything that became due reach the test's thread.</summary>
    /// <remarks>
    /// The clock runs its timers on one thread at a time: while a session's loop on the pool makes a timer,
    /// <see cref="FakeTimeProvider.Advance"/> returns at once and that thread runs the callbacks, a moment later.
    /// </remarks>
    public async Task AdvanceAsync(TimeSpan by)
    {
        this.Time.Advance(by);
        await this.SettleAsync().ConfigureAwait(true);
    }

    // A timer due now runs after every one that was due before it, and what it posts is queued behind what they posted.
    public async Task SettleAsync()
    {
        // The test's own thread, whichever kind of test this is; SingleThreadUIDispatcher posts to the same queue.
        SynchronizationContext context = SynchronizationContext.Current!;
        TaskCompletionSource handled = new();
        Stopwatch waited = Stopwatch.StartNew();
        while (!handled.Task.IsCompleted)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The clock did not get there.");
            ITimer marker = this.Time.CreateTimer(tick => context.Post(static state => _ = ((TaskCompletionSource)state!).TrySetResult(), handled), null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
            await using (marker.ConfigureAwait(true))
            {
                await Task.Delay(10).ConfigureAwait(true);
            }
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(this.Root, recursive: true);
        }
        catch (IOException)
        {
            // A still-closing store must not fail the test run.
        }
    }

    /// <summary>A fake clock whose date can be changed alone, as the settings of a device can.</summary>
    internal sealed class DatedTime() : FakeTimeProvider(new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero))
    {
        public TimeSpan DateChange { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + this.DateChange;

        // The base takes the date for this; a device's running clock does not move with it.
        public override long GetTimestamp() => base.GetUtcNow().Ticks;
    }
}
