// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Platform.Protection;
using Nx.Shell.Platform.Protection.Abstractions.Abstractions;
using Nx.Shell.Platform.Vault;
using Nx.Shell.Services.Connection;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Sessions;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore.ScopeKeys;
using Nx.UI.Storage.Trust;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Protection;
using Xunit;

namespace Nx.UI.Tests.Connection;

/// <summary>
/// A device that lost the key of its secure store: through the real gateway, vault, key files, data probe and databases.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; sessions are disposed via await using.")]
[SuppressMessage(
    "Usage",
    "CA2213:Disposable fields should be disposed",
    Justification = "The socket is an NSubstitute double.")]
public sealed class LostKeySignInTests : IDisposable
{
    private const string ServerKey = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private const string HostKey = "chat.example.test:443";
    private const string Url = "wss://chat.example.test/ws/";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000c1");
    private static readonly Guid s_acme = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private static readonly Guid s_beta = Guid.Parse("01930000-0000-7000-8000-000000000002");
    private static readonly Guid s_member = Guid.Parse("01930000-0000-7000-8000-0000000000b1");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-lostkey-" + Guid.NewGuid().ToString("N"));
    private readonly List<Guid> _deviceIds = [];
    private readonly ISocketSession _socket = Substitute.For<ISocketSession>();
    private FakeWrapKeyStore _keys = new();
    private Action<string>? _beforeSetAside;
    private IWrapKeyStore? _osKeys;

    public LostKeySignInTests()
    {
        _ = _socket.IsNegotiated.Returns(true);
        _ = _socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(new WireHelloOutcome(WireHelloStatus.Ok, 0));
        _ = _socket.DeviceSessions.SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = _socket.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SessionAuthOutcome(OpStatus.Ok, IdentityAuthFailure.None, "rotated", s_acme, s_member, Guid.CreateVersion7(), "Tôi", [], false));
        LocalDataKey.Answers(_socket.DeviceSessions);
        this.Answer(OpStatus.Ok);
    }

    private string VaultPath => Path.Combine(_root, "sessions.bin");

    private string ScopesPath => Path.Combine(_root, "scopes");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // A still-closing SQLite handle must not fail the test run.
            }
        }
    }

    [Fact]
    public async Task SignInByHand_SetsAsideWhatTheLostKeyProtected_AndTheNewDataSurvivesARestart()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        Assert.Contains("sessions.bin.bak", before.Keys);
        Assert.Equal(2, before.Keys.Count(static name => name.EndsWith("db.key", StringComparison.Ordinal)));
        _keys = new FakeWrapKeyStore();
        _deviceIds.Clear();

        IWorkspaceSession session = await this.SignInAsync("acme").ConfigureAwait(true);
        string scope = session.Account.ScopeKey;
        await using (session.ConfigureAwait(true))
        {
            Assert.Empty(await session.LoadDraftsAsync().ConfigureAwait(true));
            await session.SaveDraftAsync(s_room, new RoomDraftState("bản nháp mới", null, ComposerMode.PublicReply)).ConfigureAwait(true);
        }

        // Every old file is still there under another name, byte for byte.
        foreach (string name in before.Keys.Where(static name => name.EndsWith("db.key", StringComparison.Ordinal) || name.StartsWith("sessions.bin", StringComparison.Ordinal)))
        {
            Assert.Equal(before[name], await File.ReadAllBytesAsync(Path.Combine(_root, name + ".lost-key")).ConfigureAwait(true));
        }

        foreach (string key in before.Keys.Where(static name => name.EndsWith("db.key", StringComparison.Ordinal)))
        {
            string folder = Path.GetDirectoryName(Path.Combine(_root, key))!;
            Assert.True(File.Exists(Path.Combine(folder, "workspace.db.lost-key")));
            Assert.True(File.Exists(Path.Combine(_root, "media", Path.GetFileName(folder) + ".lost-key", "object")));
        }

        ServerConnectionGateway restarted = this.Gateway();
        IWorkspaceSession? restored = (await restarted.RestoreAccountAsync(scope).ConfigureAwait(true)).Session;
        Assert.NotNull(restored);
        await using (restored.ConfigureAwait(true))
        {
            await LocalDataKey.OpenAsync(restored).ConfigureAwait(true);
            Assert.Equal("bản nháp mới", (await restored.LoadDraftsAsync().ConfigureAwait(true))[s_room].Text);
        }

        // The stored token resumes only under the device id the server saw at the sign-in.
        Assert.Equal(_deviceIds.Single(), await this.Vault().GetOrCreateDeviceIdAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task WithoutASuccessfulSignIn_ALostKeyChangesNoFile()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        _keys = new FakeWrapKeyStore();

        ServerConnectionGateway start = this.Gateway();
        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(() => start.ListStoredAccountsAsync()).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(() => start.RestoreSessionAsync(s_acme)).ConfigureAwait(true);
        this.AssertUnchanged(before);

        this.Answer(OpStatus.Unauthorized);
        PasswordSignInOutcome wrong = await this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "no").ConfigureAwait(true);
        Assert.False(wrong.Succeeded);
        this.AssertUnchanged(before);

        _ = _socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("down"));
        _ = _socket.IsNegotiated.Returns(false);
        PasswordSignInOutcome silent = await this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw").ConfigureAwait(true);
        Assert.False(silent.Succeeded);
        this.AssertUnchanged(before);
        Assert.Equal(0, _keys.CreateCount);
    }

    [Fact]
    public async Task AStoreThatDoesNotAnswer_ChangesNothing_AndTheOldDataWorksAfterwards()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();

        _keys.Unavailable = true;
        _ = await Assert.ThrowsAnyAsync<IOException>(() => this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw")).ConfigureAwait(true);
        this.AssertUnchanged(before);

        _keys.Unavailable = false;
        Assert.Equal(2, (await this.Gateway().ListStoredAccountsAsync().ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task AStoreThatCannotMakeTheNewKey_PutsEveryFileBack_AndEndsTheServerSession()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        _keys = new FakeWrapKeyStore { CannotCreate = true };
        _socket.DeviceSessions.ClearReceivedCalls();

        _ = await Assert.ThrowsAnyAsync<IOException>(() => this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw")).ConfigureAwait(true);

        this.AssertUnchanged(before);
        _ = await _socket.DeviceSessions.Received(1).SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        _keys.CannotCreate = false;
        IWorkspaceSession session = await this.SignInAsync("acme").ConfigureAwait(true);
        await session.DisposeAsync().ConfigureAwait(true);
        _ = Assert.Single(await this.Gateway().ListStoredAccountsAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task AnInterruptionBeforeAnyRename_IsFinishedByTheNextSignIn()
    {
        int interruptions = 0;
        for (int stopAt = 0; stopAt < 30; stopAt++)
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }

            _keys = new FakeWrapKeyStore();
            await this.SeedTwoAccountsAsync().ConfigureAwait(true);
            _keys = new FakeWrapKeyStore();
            int renames = 0;
            _beforeSetAside = _ =>
            {
                if (renames++ == stopAt)
                {
                    // Not a file failure, so nothing is put back: as if the process died here.
                    throw new InvalidOperationException("stop");
                }
            };

            PasswordSignInOutcome first = await this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw").ConfigureAwait(true);
            if (first.Succeeded)
            {
                await LocalDataKey.OpenAsync(first.Session!).ConfigureAwait(true);
                await first.Session!.DisposeAsync().ConfigureAwait(true);
                break;
            }

            interruptions++;
            _beforeSetAside = null;
            IWorkspaceSession session = await this.SignInAsync("acme").ConfigureAwait(true);
            await using (session.ConfigureAwait(true))
            {
                await session.SaveDraftAsync(s_room, new RoomDraftState("x", null, ComposerMode.PublicReply)).ConfigureAwait(true);
                _ = Assert.Single(await session.LoadDraftsAsync().ConfigureAwait(true));
            }

            _ = Assert.Single(await this.Gateway().ListStoredAccountsAsync().ConfigureAwait(true));
            Assert.Equal(2, Directory.GetFiles(this.ScopesPath, "db.key.lost-key", SearchOption.AllDirectories).Length);
        }

        // At least the two key files, their databases, the vault and its previous generation.
        Assert.True(interruptions >= 6);
    }

    [Fact]
    public async Task AKeyFileThatAloneCannotBeRead_IsSetAsideAtTheSignInByHand_NotAtARestore()
    {
        IWorkspaceSession seeded = await this.SignInAsync("acme").ConfigureAwait(true);
        string scope = seeded.Account.ScopeKey;
        await seeded.DisposeAsync().ConfigureAwait(true);
        string keyFile = Path.Combine(this.ScopesPath, scope, "db.key");
        byte[] damaged = await File.ReadAllBytesAsync(keyFile).ConfigureAwait(true);
        damaged[^1] ^= 0x01;
        await File.WriteAllBytesAsync(keyFile, damaged).ConfigureAwait(true);

        IWorkspaceSession? restored = (await this.Gateway().RestoreAccountAsync(scope).ConfigureAwait(true)).Session;
        Assert.NotNull(restored);
        await LocalDataKey.OpenAsync(restored).ConfigureAwait(true);
        await restored.DisposeAsync().ConfigureAwait(true);
        Assert.Equal(damaged, await File.ReadAllBytesAsync(keyFile).ConfigureAwait(true));

        IWorkspaceSession session = await this.SignInAsync("acme").ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            await session.SaveDraftAsync(s_room, new RoomDraftState("còn đây", null, ComposerMode.PublicReply)).ConfigureAwait(true);
        }

        Assert.Equal(damaged, await File.ReadAllBytesAsync(keyFile + ".lost-key").ConfigureAwait(true));
        IWorkspaceSession? again = (await this.Gateway().RestoreAccountAsync(scope).ConfigureAwait(true)).Session;
        Assert.NotNull(again);
        await using (again.ConfigureAwait(true))
        {
            await LocalDataKey.OpenAsync(again).ConfigureAwait(true);
            Assert.Equal("còn đây", (await again.LoadDraftsAsync().ConfigureAwait(true))[s_room].Text);
        }
    }

    [Fact]
    public async Task AKeyFileAnotherKeyStillOpens_StaysWhereItIs()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        FakeWrapKeyStore other = new();
        WrapKeySecretProtector fileKey = new(other, WrapKeySecretProtector.FileSource, static () => false);
        string keptFolder = Path.Combine(this.ScopesPath, "0123456789abcdef");
        _ = Directory.CreateDirectory(keptFolder);
        byte[] kept = fileKey.Protect(RandomNumberGenerator.GetBytes(32), SecretPurpose.DatabaseKey);
        await File.WriteAllBytesAsync(Path.Combine(keptFolder, "db.key"), kept).ConfigureAwait(true);

        // Damaged, so that no key opens it: it goes with what the lost key protected.
        string damagedFolder = Path.Combine(this.ScopesPath, "fedcba9876543210");
        _ = Directory.CreateDirectory(damagedFolder);
        byte[] damaged = (byte[])kept.Clone();
        damaged[^1] ^= 0x01;
        await File.WriteAllBytesAsync(Path.Combine(damagedFolder, "db.key"), damaged).ConfigureAwait(true);
        _keys = new FakeWrapKeyStore();

        IWorkspaceSession session = await this.SignInAsync("acme", other).ConfigureAwait(true);
        await session.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(kept, await File.ReadAllBytesAsync(Path.Combine(keptFolder, "db.key")).ConfigureAwait(true));
        Assert.Equal(damaged, await File.ReadAllBytesAsync(Path.Combine(damagedFolder, "db.key.lost-key")).ConfigureAwait(true));
        Assert.Equal(3, Directory.GetFiles(this.ScopesPath, "db.key.lost-key", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task AVaultAnotherKeyStillOpens_StaysWhereItIs()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        FakeWrapKeyStore other = new();
        WrapKeySecretProtector fileKey = new(other, WrapKeySecretProtector.FileSource, static () => false);
        EnvelopeSecretProtector old = this.Protector();
        byte[] plain = old.Unprotect(await File.ReadAllBytesAsync(this.VaultPath).ConfigureAwait(true), SecretPurpose.SessionVault, out _);
        byte[] underTheFileKey = fileKey.Protect(plain, SecretPurpose.SessionVault);
        await File.WriteAllBytesAsync(this.VaultPath, underTheFileKey).ConfigureAwait(true);
        File.Delete(this.VaultPath + ".bak");
        _keys = new FakeWrapKeyStore();

        await LostKeyRecovery.RunAsync(this.Vault(other), new FileScopeKeyStore(
            this.ScopesPath,
            unprotect: stored => this.Protector(other).Unprotect(stored, SecretPurpose.DatabaseKey, out _)), databaseOpen: false, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(underTheFileKey, await File.ReadAllBytesAsync(this.VaultPath).ConfigureAwait(true));
        Assert.False(File.Exists(this.VaultPath + ".lost-key"));
        Assert.Equal(2, Directory.GetFiles(this.ScopesPath, "db.key.lost-key", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task AVaultWhoseKeyIsGone_IsNeitherWrittenNorDeletedFrom()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        SessionVaultEntry entry = (await this.Vault().ReadAllAsync().ConfigureAwait(true))[0];

        // A previous generation that is damaged as well: a removal must still not delete it.
        await File.WriteAllTextAsync(this.VaultPath + ".bak", "damaged").ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        _keys = new FakeWrapKeyStore();
        FileSessionTokenVault vault = this.Vault();

        await vault.DeleteSessionAsync(entry.Key, entry.DeviceSessionId, [entry.Token]).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await vault.WriteAsync(entry).ConfigureAwait(true)).ConfigureAwait(true);
        await vault.DeleteAsync(entry.Key).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await vault.ReadAsync(entry.Key).ConfigureAwait(true)).ConfigureAwait(true);

        this.AssertUnchanged(before);
    }

    [Fact]
    public async Task AStoreThatStopsAnsweringAfterTheServerAccepted_StillSignsInAsBefore()
    {
        IWorkspaceSession seeded = await this.SignInAsync("acme").ConfigureAwait(true);
        await seeded.DisposeAsync().ConfigureAwait(true);
        _ = _socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _keys.Unavailable = true;
                return new SignInWithPasswordOutcome(OpStatus.Ok, IdentityAuthFailure.None, "next-token", s_acme, s_member, Guid.CreateVersion7(), "Tôi", [], false, string.Empty);
            });

        PasswordSignInOutcome outcome = await this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw").ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        await LocalDataKey.OpenAsync(outcome.Session!).ConfigureAwait(true);
        await outcome.Session!.DisposeAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ADismissedUnlockPrompt_LeavesADamagedListOfServersAsItIs()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        string list = Path.Combine(_root, "known_hosts.json");
        await File.WriteAllTextAsync(list, "[{").ConfigureAwait(true);
        _osKeys = this.DismissedPrompt(static () => true);
        JsonFileKnownHostStore hosts = new(list);
        _ = this.Gateway(hosts: hosts);

        _ = await Assert.ThrowsAnyAsync<IOException>(() => hosts.GetAsync(HostKey)).ConfigureAwait(true);

        Assert.Equal("[{", await File.ReadAllTextAsync(list).ConfigureAwait(true));
        Assert.False(File.Exists(list + ".damaged"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADismissedUnlockPrompt_RenamesNothing(bool dismissedOnlyAfterTheServerAccepted)
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        bool dismissed = !dismissedOnlyAfterTheServerAccepted;
        FakeWrapKeyStore held = _keys;
        _osKeys = this.DismissedPrompt(() => dismissed, held);
        _ = _socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                dismissed = true;
                return new SignInWithPasswordOutcome(OpStatus.Ok, IdentityAuthFailure.None, "next-token", s_acme, s_member, Guid.CreateVersion7(), "Tôi", [], false, string.Empty);
            });
        ServerConnectionGateway gateway = this.Gateway();

        if (dismissedOnlyAfterTheServerAccepted)
        {
            PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw").ConfigureAwait(true);
            Assert.True(outcome.Succeeded);
            await outcome.Session!.DisposeAsync().ConfigureAwait(true);
        }
        else
        {
            _ = await Assert.ThrowsAnyAsync<IOException>(() => gateway.SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw")).ConfigureAwait(true);
        }

        this.AssertUnchanged(before);
    }

    [Theory]
    [InlineData("database key", false)]
    [InlineData("database key", true)]
    [InlineData("vault", false)]
    [InlineData("previous vault", false)]
    public async Task ADamagedFileBesideALostKey_IsSetAsideWithTheRest_AndTheSignInWorksAfterARestart(string which, bool flipped)
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        string damaged = which switch
        {
            "vault" => this.VaultPath,
            "previous vault" => this.VaultPath + ".bak",
            _ => this.DatabaseKeys()[^1],
        };
        byte[] bytes = await File.ReadAllBytesAsync(damaged).ConfigureAwait(true);
        if (flipped)
        {
            bytes[^1] ^= 0x01;
        }
        else
        {
            bytes = bytes[..10];
        }

        await File.WriteAllBytesAsync(damaged, bytes).ConfigureAwait(true);
        _keys = new FakeWrapKeyStore();

        IWorkspaceSession session = await this.SignInAsync("acme").ConfigureAwait(true);
        string scope = session.Account.ScopeKey;
        await session.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(bytes, await File.ReadAllBytesAsync(damaged + ".lost-key").ConfigureAwait(true));
        IWorkspaceSession? restored = (await this.Gateway().RestoreAccountAsync(scope).ConfigureAwait(true)).Session;
        Assert.NotNull(restored);
        await LocalDataKey.OpenAsync(restored).ConfigureAwait(true);
        await restored.DisposeAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ADatabaseKeyOfANewerApp_IsNeverSetAside_AndEverythingGoesBack()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        string key = this.DatabaseKeys()[^1];
        byte[] bytes = await File.ReadAllBytesAsync(key).ConfigureAwait(true);
        bytes[4] = SecretEnvelope.CurrentVersion + 1;
        await File.WriteAllBytesAsync(key, bytes).ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        _keys = new FakeWrapKeyStore();

        _ = await Assert.ThrowsAnyAsync<IOException>(() => this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw")).ConfigureAwait(true);

        this.AssertUnchanged(before);
    }

    [Fact]
    public async Task AKeyFileThatCannotBeReadNow_PutsEverythingBack()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        _keys = new FakeWrapKeyStore();

        FileStream held = new(this.DatabaseKeys()[^1], FileMode.Open, FileAccess.Read, FileShare.None);
        await using (held.ConfigureAwait(true))
        {
            _ = await Assert.ThrowsAnyAsync<IOException>(() => this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw")).ConfigureAwait(true);
        }

        this.AssertUnchanged(before);
    }

    [Fact]
    public async Task ACancelledRecovery_PutsEveryFileBack_AndSignsTheNewSessionOut()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        _keys = new FakeWrapKeyStore();
        using CancellationTokenSource member = new();
        _beforeSetAside = _ => member.Cancel();
        List<bool> signedOutOnACancelledToken = [];
        _ = _socket.DeviceSessions.SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                signedOutOnACancelledToken.Add(call.ArgAt<CancellationToken>(1).IsCancellationRequested);
                return OpStatus.Ok;
            });

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw", member.Token)).ConfigureAwait(true);

        this.AssertUnchanged(before);
        Assert.Equal([false], signedOutOnACancelledToken);
    }

    [Fact]
    public async Task AnUndoThatFailsForOneFile_PutsBackTheRest_AndTheNextSignInFinishes()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        _keys = new FakeWrapKeyStore();
        string? stuck = null;
        _beforeSetAside = path =>
        {
            if (stuck is null && path.EndsWith("db.key", StringComparison.Ordinal))
            {
                stuck = path;
            }
            else if (string.Equals(path, this.VaultPath, StringComparison.Ordinal))
            {
                // Something now stands where the first database key has to go back to.
                _ = Directory.CreateDirectory(stuck!);
                throw new IOException("in use");
            }
        };

        _ = await Assert.ThrowsAnyAsync<IOException>(() => this.Gateway().SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw")).ConfigureAwait(true);

        string database = Path.Combine(Path.GetDirectoryName(stuck)!, "workspace.db");
        Assert.True(File.Exists(stuck + ".lost-key"));
        Assert.True(File.Exists(database));
        _ = Assert.Single(Directory.GetFiles(this.ScopesPath, "db.key.lost-key", SearchOption.AllDirectories));

        Directory.Delete(stuck!);
        _beforeSetAside = null;
        IWorkspaceSession session = await this.SignInAsync("acme").ConfigureAwait(true);
        string scope = session.Account.ScopeKey;
        await session.DisposeAsync().ConfigureAwait(true);

        // The database that was left without its key has followed it.
        Assert.True(File.Exists(database + ".lost-key"));
        IWorkspaceSession? restored = (await this.Gateway().RestoreAccountAsync(scope).ConfigureAwait(true)).Session;
        Assert.NotNull(restored);
        await LocalDataKey.OpenAsync(restored).ConfigureAwait(true);
        await restored.DisposeAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task WhileAnotherAccountIsSignedIn_NothingIsSetAside()
    {
        await this.SeedTwoAccountsAsync().ConfigureAwait(true);
        ServerConnectionGateway gateway = this.Gateway();
        PasswordSignInOutcome first = await gateway.SignInWithPasswordAsync(Server(), "acme", "me@example.test", "pw").ConfigureAwait(true);
        Assert.True(first.Succeeded);
        await using (first.Session!.ConfigureAwait(true))
        {
            _keys.Forget();

            _ = await Assert.ThrowsAnyAsync<IOException>(() => gateway.SignInWithPasswordAsync(Server(), "beta", "me@example.test", "pw")).ConfigureAwait(true);

            Assert.Empty(Directory.GetFileSystemEntries(_root, "*.lost-key", SearchOption.AllDirectories));
        }

        IWorkspaceSession after = await this.SignInAsync("beta").ConfigureAwait(true);
        await after.DisposeAsync().ConfigureAwait(true);
    }

    private List<string> DatabaseKeys()
        => [.. Directory.GetFiles(this.ScopesPath, "db.key", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    // The real Secret Service key store, answering as gnome-keyring does while the member keeps closing the unlock prompt.
    private LibsecretWrapKeyStore DismissedPrompt(Func<bool> dismissed, FakeWrapKeyStore? held = null)
        => new(
            () =>
            {
                if (dismissed() || held is null || !held.TryGetKey(out byte[]? key))
                {
                    return (null, false);
                }

                return (System.Text.Encoding.UTF8.GetBytes(Convert.ToBase64String(key!)), false);
            },
            static () => SecretItemSearch.Found,
            static _ => throw new InvalidOperationException("An existing key must never be replaced."),
            Path.Combine(_root, "wrap.lock"));

    private static PinnedServerEndpoint Server() => new() { HostKey = HostKey, WebSocketUrl = Url, ServerPublicKeyHex = ServerKey };

    private void Answer(OpStatus status)
        => _ = _socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _deviceIds.Add(call.ArgAt<Guid>(3));
                return new SignInWithPasswordOutcome(
                    status,
                    IdentityAuthFailure.None,
                    status == OpStatus.Ok ? "token-" + call.ArgAt<string>(0) : string.Empty,
                    string.Equals(call.ArgAt<string>(0), "acme", StringComparison.Ordinal) ? s_acme : s_beta,
                    s_member,
                    Guid.CreateVersion7(),
                    "Tôi",
                    [],
                    false,
                    string.Empty);
            });

    // As SecretProtectorFactory composes them: the OS key writes, and another key source may still be read.
    private EnvelopeSecretProtector Protector(FakeWrapKeyStore? fileKeys = null)
    {
        IWrapKeyStore keys = _osKeys ?? _keys;
        WrapKeySecretProtector writer = new(
            keys,
            WrapKeySecretProtector.OsStoreSource,
            () => ProtectedDataProbe.Exists(
                static (header, source) => header.Scheme == SecretScheme.AesGcmWrapKey && source == WrapKeySecretProtector.OsStoreSource,
                this.VaultPath,
                this.ScopesPath));
        EnvelopeSecretProtector envelope = new EnvelopeSecretProtector(writer, legacyDpapi: null)
            .WithReader(SecretScheme.AesGcmWrapKey, WrapKeySecretProtector.OsStoreSource, writer);
        if (fileKeys is not null)
        {
            _ = envelope.WithReader(SecretScheme.AesGcmWrapKey, WrapKeySecretProtector.FileSource, new WrapKeySecretProtector(fileKeys, WrapKeySecretProtector.FileSource, static () => true));
        }

        return envelope;
    }

    private FileSessionTokenVault Vault(FakeWrapKeyStore? fileKeys = null)
    {
        EnvelopeSecretProtector protector = this.Protector(fileKeys);
        return new FileSessionTokenVault(
            this.VaultPath,
            plain => protector.Protect(plain, SecretPurpose.SessionVault),
            stored => protector.Unprotect(stored, SecretPurpose.SessionVault, out _),
            retryDelay: static _ => { })
        {
            BeforeSetAside = _beforeSetAside,
        };
    }

    // A new process: everything is built again over the same files and the same secure store.
    private ServerConnectionGateway Gateway(FakeWrapKeyStore? fileKeys = null, JsonFileKnownHostStore? hosts = null)
    {
        EnvelopeSecretProtector protector = this.Protector(fileKeys);
        FileScopeKeyStore scopeKeys = new(
            this.ScopesPath,
            key => protector.Protect(key, SecretPurpose.DatabaseKey),
            stored => UnprotectKey(protector, stored),
            retryDelay: static (_, _) => Task.CompletedTask);
        return new ServerConnectionGateway(
            hosts ?? new JsonFileKnownHostStore(Path.Combine(_root, "known_hosts.json")),
            (_, _) => _socket,
            new FakeTimeProvider(),
            scopeKeyStore: scopeKeys,
            sessionVault: this.Vault(fileKeys));
    }

    // As DesktopScopeKeyStore reads a key file.
    private static byte[] UnprotectKey(EnvelopeSecretProtector protector, byte[] stored)
    {
        try
        {
            return protector.Unprotect(stored, SecretPurpose.DatabaseKey, out _);
        }
        catch (SecretEnvelopeVersionException ex)
        {
            throw new ScopeKeyUnavailableException("newer", ex, isPermanent: true);
        }
    }

    private async Task<IWorkspaceSession> SignInAsync(string organizationSlug, FakeWrapKeyStore? fileKeys = null)
    {
        ServerConnectionGateway gateway = this.Gateway(fileKeys);
        _ = await gateway.TrustAndPinHostAsync(Server()).ConfigureAwait(true);
        PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(Server(), organizationSlug, "me@example.test", "pw").ConfigureAwait(true);
        Assert.True(outcome.Succeeded);
        await LocalDataKey.OpenAsync(outcome.Session!).ConfigureAwait(true);
        return outcome.Session!;
    }

    // Two accounts, each with a draft in its database and a cached file; the vault has a previous generation.
    private async Task SeedTwoAccountsAsync()
    {
        foreach (string slug in new[] { "acme", "beta" })
        {
            IWorkspaceSession session = await this.SignInAsync(slug).ConfigureAwait(true);
            await using (session.ConfigureAwait(true))
            {
                await session.SaveDraftAsync(s_room, new RoomDraftState("cũ", null, ComposerMode.PublicReply)).ConfigureAwait(true);
                string media = Path.Combine(_root, "media", session.Account.ScopeKey);
                _ = Directory.CreateDirectory(media);
                await File.WriteAllTextAsync(Path.Combine(media, "object"), slug).ConfigureAwait(true);
            }
        }
    }

    private Dictionary<string, byte[]> Snapshot()
        => Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
            .Where(static path => !path.EndsWith(".lock", StringComparison.Ordinal))
            .ToDictionary(path => Path.GetRelativePath(_root, path).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal);

    private void AssertUnchanged(Dictionary<string, byte[]> before)
    {
        Dictionary<string, byte[]> now = this.Snapshot();
        Assert.Equal(before.Keys.Order(StringComparer.Ordinal), now.Keys.Order(StringComparer.Ordinal));
        Assert.All(before, file => Assert.Equal(file.Value, now[file.Key]));
    }
}
