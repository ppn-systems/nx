// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Platform;
using Nx.Shell.Platform.Protection;
using Nx.Shell.Services.Connection;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.Trust;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Protection;

/// <summary>A phone whose Keystore fails: through the real gateway, session vault, key files, data probe and databases.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; sessions are disposed via await using.")]
[SuppressMessage(
    "Usage",
    "CA2213:Disposable fields should be disposed",
    Justification = "The socket is an NSubstitute double.")]
public sealed class KeystoreFaultSignInTests : IDisposable
{
    private const string ServerKey = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000c1");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-keystore-" + Guid.NewGuid().ToString("N"));
    private readonly ISocketSession _socket = Substitute.For<ISocketSession>();
    private readonly FakeKeystore _keystore = new();

    public KeystoreFaultSignInTests()
    {
        Guid organization = Guid.Parse("01930000-0000-7000-8000-000000000001");
        Guid member = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
        _ = _socket.IsNegotiated.Returns(true);
        _ = _socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(new WireHelloOutcome(WireHelloStatus.Ok, 0));
        _ = _socket.DeviceSessions.SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = _socket.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SessionAuthOutcome(OpStatus.Ok, IdentityAuthFailure.None, "rotated", organization, member, Guid.CreateVersion7(), "Tôi", ["member"], [], false));
        _ = _socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => new SignInWithPasswordOutcome(OpStatus.Ok, IdentityAuthFailure.None, "token", organization, member, Guid.CreateVersion7(), "Tôi", ["member"], [], false, string.Empty));
        LocalDataKey.Answers(_socket.DeviceSessions);
    }

    private string VaultPath => Path.Combine(_root, "sessions.bin");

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

    [Theory]
    [InlineData(30, "silent")]
    [InlineData(34, "silent")]
    [InlineData(30, "getKey")]
    [InlineData(34, "decrypt")]
    public async Task AFaultThatPassesByTheNextStart_RenamesNothing_AndTheMemberIsStillSignedIn(int apiLevel, string fault)
    {
        _keystore.ApiLevel = apiLevel;
        string scope = await this.SeedAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        this.Fail(fault);

        ServerConnectionGateway start = this.Gateway();
        SessionVaultUnavailableException unavailable = await Assert.ThrowsAsync<SessionVaultUnavailableException>(() => start.ListStoredAccountsAsync()).ConfigureAwait(true);
        Assert.False(unavailable.IsPermanent);

        // However long the fault lasts, a start on its own never changes a file.
        for (int i = 0; i < 3; i++)
        {
            AccountRestore restore = await start.RestoreAccountAsync(scope).ConfigureAwait(true);
            Assert.Equal(AccountRestoreStatus.Fault, restore.Status);
        }

        this.AssertUnchanged(before);

        _keystore.Silent = false;
        _keystore.GetKeyFails = null;
        _keystore.DecryptFails = null;
        await this.AssertRestoresAsync(scope, expectOldDraft: true).ConfigureAwait(true);
        Assert.Equal(1, _keystore.Generated);
    }

    [Theory]
    [InlineData(30, "deleted")]
    [InlineData(34, "deleted")]
    [InlineData(34, "invalidated")]
    [InlineData(34, "corrupted")]
    public async Task AKeyThatIsGone_TakesOneSignIn_AndTheFilesAreSetAside(int apiLevel, string how)
    {
        _keystore.ApiLevel = apiLevel;
        _ = await this.SeedAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        switch (how)
        {
            case "deleted":
                _keystore.Entry = null;
                break;
            case "invalidated":
                // From Android 12 getKey reports this with no cause.
                _keystore.GetKeyFails = new KeystoreFault(KeystoreError.UnrecoverableKey);
                break;
            default:
                _keystore.GetKeyFails = new KeystoreFault(KeystoreError.UnrecoverableKey, HasCause: true, Code: 7);
                break;
        }

        ServerConnectionGateway start = this.Gateway();
        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(() => start.ListStoredAccountsAsync()).ConfigureAwait(true);
        this.AssertUnchanged(before);

        string scope = await this.SignInAsync(start).ConfigureAwait(true);

        Assert.Equal(before["sessions.bin"], await File.ReadAllBytesAsync(this.VaultPath + ".lost-key").ConfigureAwait(true));
        Assert.Equal(2, _keystore.Generated);
        await this.AssertRestoresAsync(scope).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(30, "getKey")]
    [InlineData(34, "getKey")]
    [InlineData(34, "decrypt and encrypt")]
    public async Task AnUnclearFailureThatStays_LetsTheMemberSignIn_AndKeepsFilesAndEntry(int apiLevel, string fault)
    {
        _keystore.ApiLevel = apiLevel;
        _ = await this.SeedAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        byte[] entry = _keystore.Entry!;
        this.Fail(fault);

        ServerConnectionGateway start = this.Gateway();
        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(() => start.ListStoredAccountsAsync()).ConfigureAwait(true);

        string scope = await this.SignInAsync(start).ConfigureAwait(true);

        Assert.NotEmpty(scope);
        this.AssertUnchanged(before);
        Assert.Same(entry, _keystore.Entry);
        Assert.Equal(0, _keystore.Deleted);
        Assert.Equal(1, _keystore.Generated);

        // A later start with a working Keystore finds the stored session and its data again.
        _keystore.GetKeyFails = null;
        _keystore.DecryptFails = null;
        _keystore.EncryptFails = null;
        await this.AssertRestoresAsync(scope, expectOldDraft: true).ConfigureAwait(true);
    }

    [Fact]
    public async Task AKeyThatIsNotASecretKey_IsTransient_AndNothingIsMadeOrRenamed()
    {
        _ = await this.SeedAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        byte[] entry = _keystore.Entry!;
        _keystore.NotASecretKey = true;

        ServerConnectionGateway start = this.Gateway();
        for (int i = 0; i < 2; i++)
        {
            SessionVaultUnavailableException unavailable = await Assert.ThrowsAsync<SessionVaultUnavailableException>(() => start.ListStoredAccountsAsync()).ConfigureAwait(true);
            Assert.False(unavailable.IsPermanent);
            _ = Assert.IsType<SecretStoreUnavailableException>(unavailable.InnerException);
        }

        this.AssertUnchanged(before);
        Assert.Same(entry, _keystore.Entry);
        Assert.Equal(1, _keystore.Generated);
        Assert.Equal(0, _keystore.Deleted);
    }

    [Fact]
    public async Task DecryptionThatAloneFails_SetsTheFilesAsideAtTheSignInByHand_UnderTheSameKey()
    {
        _ = await this.SeedAsync().ConfigureAwait(true);
        Dictionary<string, byte[]> before = this.Snapshot();
        byte[] entry = _keystore.Entry!;
        _keystore.DecryptFails = new KeystoreFault(KeystoreError.FailedOperation, HasCause: true);

        ServerConnectionGateway start = this.Gateway();
        _ = await Assert.ThrowsAsync<SessionVaultUnavailableException>(() => start.ListStoredAccountsAsync()).ConfigureAwait(true);
        this.AssertUnchanged(before);

        _ = await this.SignInAsync(start).ConfigureAwait(true);

        foreach (string name in before.Keys.Where(static name => name.StartsWith("sessions.bin", StringComparison.Ordinal) || name.EndsWith("db.key", StringComparison.Ordinal)))
        {
            Assert.Equal(before[name], await File.ReadAllBytesAsync(Path.Combine(_root, name + ".lost-key")).ConfigureAwait(true));
        }

        Assert.Same(entry, _keystore.Entry);
        Assert.Equal(1, _keystore.Generated);
    }

    private void Fail(string fault)
    {
        KeystoreFault unclear = new(KeystoreError.UnrecoverableKey, HasCause: true);
        KeystoreFault operation = new(KeystoreError.FailedOperation, HasCause: true);
        switch (fault)
        {
            case "silent":
                _keystore.Silent = true;
                break;
            case "getKey":
                _keystore.GetKeyFails = unclear;
                break;
            case "decrypt":
                _keystore.DecryptFails = operation;
                break;
            default:
                _keystore.DecryptFails = operation;
                _keystore.EncryptFails = operation;
                break;
        }
    }

    // A new process: everything is built again over the same files and the same Keystore.
    private ServerConnectionGateway Gateway()
    {
        KeystoreSecretProtector<byte[]> protector = new(
            _keystore,
            () => ProtectedDataProbe.Exists(
                static (header, _) => header.Scheme == SecretScheme.AndroidKeystore,
                this.VaultPath,
                Path.Combine(_root, "scopes")));
        FileScopeKeyStore scopeKeys = new(
            Path.Combine(_root, "scopes"),
            key => protector.Protect(key, SecretPurpose.DatabaseKey),
            stored => protector.Unprotect(stored, SecretPurpose.DatabaseKey, out _),
            retryDelay: static (_, _) => Task.CompletedTask);
        FileSessionTokenVault vault = new(
            this.VaultPath,
            plain => protector.Protect(plain, SecretPurpose.SessionVault),
            stored => protector.Unprotect(stored, SecretPurpose.SessionVault, out _),
            retryDelay: static _ => { });
        return new ServerConnectionGateway(
            new JsonFileKnownHostStore(Path.Combine(_root, "known_hosts.json")),
            (_, _) => _socket,
            new FakeTimeProvider(),
            scopeKeyStore: scopeKeys,
            sessionVault: vault);
    }

    private async Task<string> SignInAsync(ServerConnectionGateway gateway)
    {
        PinnedServerEndpoint server = new() { HostKey = "chat.example.test:443", WebSocketUrl = "wss://chat.example.test/ws/", ServerPublicKeyHex = ServerKey };
        _ = await gateway.TrustAndPinHostAsync(server).ConfigureAwait(true);
        PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(server, "acme", "me@example.test", "pw").ConfigureAwait(true);
        Assert.True(outcome.Succeeded);
        IWorkspaceSession session = outcome.Session!;
        await using (session.ConfigureAwait(true))
        {
            await LocalDataKey.OpenAsync(session).ConfigureAwait(true);
            return session.Account.ScopeKey;
        }
    }

    // One account with a draft in its database; the second sign-in gives the vault a previous generation.
    private async Task<string> SeedAsync()
    {
        _ = await this.SignInAsync(this.Gateway()).ConfigureAwait(true);
        ServerConnectionGateway gateway = this.Gateway();
        string scope = await this.SignInAsync(gateway).ConfigureAwait(true);
        IWorkspaceSession? session = (await this.Gateway().RestoreAccountAsync(scope).ConfigureAwait(true)).Session;
        Assert.NotNull(session);
        await using (session.ConfigureAwait(true))
        {
            await LocalDataKey.OpenAsync(session).ConfigureAwait(true);
            await session.SaveDraftAsync(s_room, new RoomDraftState("cũ", null, ComposerMode.PublicReply)).ConfigureAwait(true);
        }

        return scope;
    }

    private async Task AssertRestoresAsync(string scope, bool expectOldDraft = false)
    {
        IWorkspaceSession? session = (await this.Gateway().RestoreAccountAsync(scope).ConfigureAwait(true)).Session;
        Assert.NotNull(session);
        await using (session.ConfigureAwait(true))
        {
            await LocalDataKey.OpenAsync(session).ConfigureAwait(true);
            IReadOnlyDictionary<Guid, RoomDraftState> drafts = await session.LoadDraftsAsync().ConfigureAwait(true);
            if (expectOldDraft)
            {
                Assert.Equal("cũ", drafts[s_room].Text);
            }
        }
    }

    private Dictionary<string, byte[]> Snapshot()
        => Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
            .Where(static path => !path.EndsWith(".lock", StringComparison.Ordinal))
            .ToDictionary(path => Path.GetRelativePath(_root, path).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal);

    // What the files hold, not the database files SQLite itself rewrites when a session opens them.
    private void AssertUnchanged(Dictionary<string, byte[]> before)
    {
        Dictionary<string, byte[]> now = this.Snapshot();
        Assert.DoesNotContain(now.Keys, static name => name.Contains(".lost-key", StringComparison.Ordinal) || name.Contains(".corrupt-", StringComparison.Ordinal));
        foreach (string name in before.Keys.Where(static name => name.StartsWith("sessions.bin", StringComparison.Ordinal) || name.EndsWith("db.key", StringComparison.Ordinal)))
        {
            Assert.Equal(before[name], now[name]);
        }
    }
}
