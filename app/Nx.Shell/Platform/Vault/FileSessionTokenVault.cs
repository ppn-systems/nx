// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Platform.Protection;
using Nx.Shell.Serialization;
using Nx.Socket.Sessions;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Core.Storage;
using Nx.UI.Storage.LocalStore.ScopeKeys;

namespace Nx.Shell.Platform.Vault;

/// <summary>
/// File-backed <see cref="ISessionTokenVault"/>: one file holds the installation's device id and every stored session.
/// The whole file passes through the optional <c>protect</c> transform (the platform secret protector); without one it is an owner-only file.
/// A file in an older or weaker format (plaintext, raw DPAPI) is read as before and, when <c>isCurrentFormat</c> reports it outdated, rewritten
/// once per process in the current format after the new bytes were verified; the previous generation is kept unless it is a plaintext/legacy copy.
/// A missing file reads as an empty vault. A file that exists but cannot be read throws <see cref="SessionVaultUnavailableException"/>
/// and is never overwritten; a corrupt file is restored from the previous-generation <c>.bak</c> or renamed to <c>.corrupt-&lt;ms&gt;</c>.
/// A decrypt failure of the primary file is retried a bounded number of times before the file is treated as corrupt.
/// A file whose key is gone for good is left where it is and reads as unreadable; only a sign-in by hand sets it aside.
/// Nothing is logged and no message contains file contents.
/// </summary>
public sealed class FileSessionTokenVault : ISessionTokenVault
{
    private const int ReadAttempts = 3;
    private const int MaxQuarantined = 3;
    private const int DecryptAttempts = 3;
    private static readonly TimeSpan s_firstRetryDelay = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan s_secondRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan s_firstDecryptRetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan s_secondDecryptRetryDelay = TimeSpan.FromMilliseconds(250);

    private readonly string _path;
    private readonly Action<TimeSpan> _retryDelay;
    private readonly Func<byte[], byte[]>? _protect;
    private readonly Func<byte[], byte[]>? _unprotect;
    private readonly Func<byte[], bool>? _isCurrentFormat;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private bool _upgradeAttempted;

    // The device id of a sign-in made while the vault cannot be saved, kept for the save that follows.
    private Guid _pendingDeviceId;

    /// <summary>Initializes a new <see cref="FileSessionTokenVault"/>.</summary>
    /// <param name="filePath">Vault file; defaults to <see cref="ClientStoragePaths.SessionVaultFilePath"/>.</param>
    /// <param name="protect">Transforms the plaintext before it is written.</param>
    /// <param name="unprotect">Reverses <paramref name="protect"/> after the file is read.</param>
    /// <param name="retryDelay">Waits between read attempts; defaults to <see cref="Thread.Sleep(TimeSpan)"/>.</param>
    /// <param name="isCurrentFormat">Returns <see langword="false"/> for stored bytes that should be rewritten in the current format; <see langword="null"/> never upgrades.</param>
    /// <param name="timeProvider">Clock for the quarantine file name; defaults to <see cref="TimeProvider.System"/>.</param>
    public FileSessionTokenVault(string? filePath = null, Func<byte[], byte[]>? protect = null, Func<byte[], byte[]>? unprotect = null, Action<TimeSpan>? retryDelay = null, Func<byte[], bool>? isCurrentFormat = null, TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _isCurrentFormat = isCurrentFormat;
        _retryDelay = retryDelay ?? Thread.Sleep;
        _path = filePath ?? ClientStoragePaths.SessionVaultFilePath;
        _protect = protect;
        _unprotect = unprotect;
    }

    /// <inheritdoc />
    public ValueTask<SessionVaultEntry?> ReadAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            SessionVaultFile file = this.LoadReadable().File;
            return ValueTask.FromResult(file.Entries.Find(e => e.Key == key));
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SessionVaultEntry>> ReadAllAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            return ValueTask.FromResult<IReadOnlyList<SessionVaultEntry>>(
                [.. this.LoadReadable().File.Entries.OrderByDescending(static entry => entry.LastUsedAtUnixMs)]);
        }
    }

    /// <inheritdoc />
    public ValueTask<SessionVaultEntry?> ReadMostRecentOfOrganizationAsync(Guid organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return ValueTask.FromResult(this.LoadReadable().File.Entries
                .Where(entry => entry.OrganizationId == organizationId)
                .MaxBy(static entry => entry.LastUsedAtUnixMs));
        }
    }

    /// <inheritdoc />
    public ValueTask WriteAsync(SessionVaultEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            LoadedVault loaded = this.LoadReadable();
            SessionVaultFile file = loaded.File;
            _ = file.Entries.RemoveAll(e => e.Key == entry.Key);
            file.Entries.Add(entry);
            this.Save(file, loaded.PrimaryIsGood);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DeleteAsync(SessionVaultKey key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            LoadedVault loaded = this.Load();
            SessionVaultFile file = loaded.File;
            if (file.Entries.RemoveAll(e => e.Key == key) > 0)
            {
                this.Save(file, loaded.PrimaryIsGood);
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DeleteSessionAsync(SessionVaultKey key, Guid deviceSessionId, IReadOnlyCollection<string> tokens, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        bool Matches(SessionVaultEntry entry)
            => entry.Key == key
                && ((deviceSessionId != Guid.Empty && entry.DeviceSessionId == deviceSessionId) || tokens.Contains(entry.Token, StringComparer.Ordinal));

        lock (_gate)
        {
            LoadedVault loaded = this.Load();
            SessionVaultFile file = loaded.File;
            int removed = file.Entries.RemoveAll(Matches);
            if (!loaded.KeyLost && (removed > 0 || this.BackupHolds(Matches)))
            {
                // Order matters: the previous generation goes first, so that no interruption leaves the token in it.
                TryDelete(this.BackupPath);
                this.Save(file, backupPrimary: false);
                this.CopyPrimaryToBackup();
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<Guid> GetOrCreateDeviceIdAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            LoadedVault loaded = this.Load();
            SessionVaultFile file = loaded.File;
            if (file.DeviceId != Guid.Empty)
            {
                return ValueTask.FromResult(file.DeviceId);
            }

            if (_pendingDeviceId == Guid.Empty)
            {
                _pendingDeviceId = Guid.CreateVersion7();
            }

            if (!loaded.KeyLost)
            {
                try
                {
                    this.Save(file, loaded.PrimaryIsGood);
                }
                catch (SecretKeyLostException)
                {
                    // Other files of the lost key are still there: nothing is written before the server accepted the password.
                    this.SawLostKey = true;
                }
            }

            return ValueTask.FromResult(_pendingDeviceId);
        }
    }

    /// <summary>Gets whether this process has seen that the key of a stored secret is gone for good.</summary>
    internal bool SawLostKey { get; private set; }

    /// <summary>Test seam: runs before each rename that sets a file aside.</summary>
    internal Action<string>? BeforeSetAside { get; set; }

    /// <summary>Whether the vault cannot be saved because the key is gone for good. A store that does not answer throws.</summary>
    internal bool IsKeyLost()
    {
        lock (_gate)
        {
            if (this.Load().KeyLost)
            {
                return true;
            }

            try
            {
                this.CreateKey();
                return false;
            }
            catch (SecretKeyLostException)
            {
                this.SawLostKey = true;
                return true;
            }
        }
    }

    /// <summary>Protects a throwaway value, which makes the key when there is none and nothing it protected is left.</summary>
    internal void CreateKey()
    {
        if (_protect is not null)
        {
            _ = _protect("{}"u8.ToArray());
        }
    }

    /// <summary>Renames the vault and its previous generation, each when its key is gone or it is a damaged file of a key.</summary>
    internal void SetAsideLost(SetAsideMoves moves)
    {
        lock (_gate)
        {
            foreach (string path in new[] { _path, this.BackupPath })
            {
                ReadKind kind = this.TryLoadFile(path, retryDecrypt: false, out _, out _);
                if (kind == ReadKind.KeyLost || (kind == ReadKind.Permanent && LostKeyRecovery.IsUnderAKey(File.ReadAllBytes(path))))
                {
                    moves.Move(path);
                }
            }
        }
    }

    private LoadedVault LoadReadable()
    {
        LoadedVault loaded = this.Load();
        return loaded.KeyLost
            ? throw new SessionVaultUnavailableException(
                "The key of the session vault is gone; it was left untouched.",
                new SecretKeyLostException("The key of the session vault is gone."),
                isPermanent: true)
            : loaded;
    }

    /// <summary>
    /// Loads the vault. A missing file is an empty vault; a file that cannot be read throws and is never replaced by a save.
    /// A permanently corrupt primary falls back to the previous generation, otherwise it is quarantined (renamed, never deleted).
    /// </summary>
    private LoadedVault Load()
    {
        ReadKind kind = this.TryLoadFile(_path, retryDecrypt: true, out SessionVaultFile? file, out bool needsUpgrade);
        if (kind == ReadKind.Loaded)
        {
            if (needsUpgrade && !_upgradeAttempted)
            {
                this.TryUpgrade(file!);
            }
            else if (_isCurrentFormat is not null && !_upgradeAttempted)
            {
                // A crash between the upgrade swap and the cleanup can leave a plaintext previous generation: remove it once.
                _upgradeAttempted = true;
                this.DeleteLegacyBackup();
            }

            return new LoadedVault(file!, PrimaryIsGood: true);
        }

        if (kind == ReadKind.Absent)
        {
            return new LoadedVault(Empty(), PrimaryIsGood: true);
        }

        // Permanent corruption of the primary: the previous generation is the only recovery path.
        ReadKind previous = this.TryLoadFile(this.BackupPath, retryDecrypt: false, out SessionVaultFile? backup, out _);
        if (previous == ReadKind.Loaded)
        {
            return new LoadedVault(backup!, PrimaryIsGood: false);
        }

        if (kind == ReadKind.KeyLost || previous == ReadKind.KeyLost)
        {
            // Not corrupt: nothing is renamed until the member signs in.
            this.SawLostKey = true;
            return new LoadedVault(Empty(), PrimaryIsGood: false, KeyLost: true);
        }

        this.Quarantine();
        return new LoadedVault(Empty(), PrimaryIsGood: true);
    }

    private ReadKind TryLoadFile(string path, bool retryDecrypt, out SessionVaultFile? file, out bool needsUpgrade)
    {
        file = null;
        needsUpgrade = false;
        byte[]? stored = null;
        byte[]? plain = null;
        try
        {
            int decryptAttempt = 1;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    stored = File.ReadAllBytes(path);
                    if (_unprotect is not null && SecretEnvelope.IsNewerVersion(stored))
                    {
                        // Written by a newer app: intact, not corrupt. Never quarantine, back up over or replace it.
                        throw new SessionVaultUnavailableException(
                            "The session vault was written by a newer app version; it was left untouched.",
                            null,
                            isPermanent: true);
                    }

                    plain = _unprotect is null ? stored : _unprotect(stored);
                    break;
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    return ReadKind.Absent;
                }
                catch (SecretKeyLostException)
                {
                    return ReadKind.KeyLost;
                }
                catch (CryptographicException) when (retryDecrypt && decryptAttempt < DecryptAttempts)
                {
                    // Possibly a momentary DPAPI failure: re-read the file (it may have been replaced) before treating it as corrupt.
                    Discard(ref stored, ref plain);
                    _retryDelay(decryptAttempt == 1 ? s_firstDecryptRetryDelay : s_secondDecryptRetryDelay);
                    decryptAttempt++;
                    attempt--;
                }
                catch (Exception ex) when (ex is CryptographicException or ArgumentException or NotSupportedException)
                {
                    return ReadKind.Permanent;
                }
                catch (Exception ex) when (ex is not SessionVaultUnavailableException and (IOException or UnauthorizedAccessException))
                {
                    if (attempt >= ReadAttempts)
                    {
                        throw new SessionVaultUnavailableException(
                            "The session vault could not be read (" + ex.GetType().Name + "); it was left untouched.",
                            ex,
                            isPermanent: false);
                    }

                    Discard(ref stored, ref plain);
                    _retryDelay(attempt == 1 ? s_firstRetryDelay : s_secondRetryDelay);
                }
            }

            SessionVaultFile? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize(plain, SessionVaultJsonContext.Default.SessionVaultFile);
            }
            catch (JsonException)
            {
                return ReadKind.Permanent;
            }

            if (parsed is null)
            {
                return ReadKind.Permanent;
            }

            file = parsed with { Entries = parsed.Entries ?? [] };
            needsUpgrade = _isCurrentFormat is not null && stored is not null && !_isCurrentFormat(stored);
            return ReadKind.Loaded;
        }
        finally
        {
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }

            if (stored is not null && !ReferenceEquals(stored, plain))
            {
                CryptographicOperations.ZeroMemory(stored);
            }
        }
    }

    private static void Discard(ref byte[]? stored, ref byte[]? plain)
    {
        if (plain is not null)
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        if (stored is not null && !ReferenceEquals(stored, plain))
        {
            CryptographicOperations.ZeroMemory(stored);
        }

        stored = null;
        plain = null;
    }

    private void Quarantine()
    {
        try
        {
            string target = _path + ".corrupt-" + _time.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            File.Move(_path, target, overwrite: false);
            this.PruneQuarantine();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SessionVaultUnavailableException(
                "The corrupt session vault could not be set aside; it was left untouched.",
                ex,
                isPermanent: false);
        }
    }

    private void PruneQuarantine()
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (directory is null)
        {
            return;
        }

        string prefix = Path.GetFileName(_path) + ".corrupt-";
        List<(long Stamp, string Path)> found = [];
        foreach (string candidate in Directory.GetFiles(directory, prefix + "*"))
        {
            string suffix = Path.GetFileName(candidate)[prefix.Length..];
            if (long.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out long stamp))
            {
                found.Add((stamp, candidate));
            }
        }

        found.Sort(static (x, y) => y.Stamp.CompareTo(x.Stamp));
        for (int i = MaxQuarantined; i < found.Count; i++)
        {
            TryDelete(found[i].Path);
        }
    }

    /// <summary>
    /// Rewrites a vault read from a legacy or weaker format in the current format. The new bytes are verified before the swap, so a failure
    /// leaves the existing file byte-identical; the content already read keeps being served and the upgrade is not retried until the next start.
    /// Never runs for a vault that could not be read.
    /// </summary>
    private void TryUpgrade(SessionVaultFile file)
    {
        _upgradeAttempted = true;
        try
        {
            this.Save(file, backupPrimary: true, verify: true);
            this.DeleteLegacyBackup();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            // Keep serving the legacy content; the existing primary was not replaced.
        }
    }

    /// <summary>Removes a previous-generation copy that is still in a pre-envelope form (it would keep the token in plaintext); an envelope copy is kept.</summary>
    private void DeleteLegacyBackup()
    {
        byte[]? head = null;
        try
        {
            head = File.ReadAllBytes(this.BackupPath);
            if (!SecretEnvelope.TryParse(head, out _, out _))
            {
                File.Delete(this.BackupPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort; the next upgrade attempt retries.
        }
        finally
        {
            if (head is not null)
            {
                CryptographicOperations.ZeroMemory(head);
            }
        }
    }

    /// <summary>Whether the previous generation holds a matching entry; one that cannot be checked counts as holding it.</summary>
    private bool BackupHolds(Predicate<SessionVaultEntry> match)
    {
        try
        {
            ReadKind kind = this.TryLoadFile(this.BackupPath, retryDecrypt: false, out SessionVaultFile? backup, out _);
            return kind == ReadKind.Permanent || (kind == ReadKind.Loaded && backup!.Entries.Exists(match));
        }
        catch (SessionVaultUnavailableException)
        {
            return true;
        }
    }

    /// <summary>Restores the previous generation as a copy of the current file; without it there is only no recovery copy.</summary>
    private void CopyPrimaryToBackup()
    {
        string temp = this.BackupPath + ".tmp";
        byte[]? current = null;
        try
        {
            current = File.ReadAllBytes(_path);
            WriteOwnerOnly(temp, current);
            File.Move(temp, this.BackupPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
        }
        finally
        {
            if (current is not null)
            {
                CryptographicOperations.ZeroMemory(current);
            }
        }
    }

    private void Save(SessionVaultFile file, bool backupPrimary, bool verify = false)
    {
        if (file.DeviceId == Guid.Empty && _pendingDeviceId != Guid.Empty)
        {
            file = file with { DeviceId = _pendingDeviceId };
        }

        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(file, SessionVaultJsonContext.Default.SessionVaultFile);
        byte[]? toWrite = null;
        string temp = _path + ".tmp";
        string backupTemp = this.BackupPath + ".tmp";
        try
        {
            toWrite = _protect is null ? plain : _protect(plain);

            string? directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }

            WriteOwnerOnly(temp, toWrite);
            if (verify)
            {
                this.VerifyWritten(temp, file);
            }

            if (backupPrimary && File.Exists(_path))
            {
                // Keep the previous generation (same protected form) so a corrupt primary can be recovered.
                byte[] previous = File.ReadAllBytes(_path);
                try
                {
                    WriteOwnerOnly(backupTemp, previous);
                    File.Move(backupTemp, this.BackupPath, overwrite: true);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(previous);
                }
            }

            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never leave the protected (on Unix: plaintext) temp file behind after a failed write.
            TryDelete(temp);
            TryDelete(backupTemp);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            if (toWrite is not null && !ReferenceEquals(toWrite, plain))
            {
                CryptographicOperations.ZeroMemory(toWrite);
            }
        }
    }

    /// <summary>Reads the freshly written temp file back through the unprotect hook and requires the same device id, entries and tokens.</summary>
    private void VerifyWritten(string temp, SessionVaultFile expected)
    {
        byte[] stored = File.ReadAllBytes(temp);
        byte[]? plain = null;
        try
        {
            plain = _unprotect is null ? stored : _unprotect(stored);
            SessionVaultFile? actual = JsonSerializer.Deserialize(plain, SessionVaultJsonContext.Default.SessionVaultFile);
            List<SessionVaultEntry> want = expected.Entries ?? [];
            List<SessionVaultEntry> got = actual?.Entries ?? [];
            bool same = actual is not null && actual.DeviceId == expected.DeviceId && got.Count == want.Count;
            for (int i = 0; same && i < want.Count; i++)
            {
                same = got[i] == want[i];
            }

            if (!same)
            {
                throw new IOException("The upgraded session vault did not read back identically; the existing file was left untouched.");
            }
        }
        catch (JsonException ex)
        {
            throw new IOException("The upgraded session vault did not read back; the existing file was left untouched.", ex);
        }
        finally
        {
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }

            if (!ReferenceEquals(stored, plain))
            {
                CryptographicOperations.ZeroMemory(stored);
            }
        }
    }

    private static void WriteOwnerOnly(string temp, byte[] content)
    {
        // A stale temp keeps its old mode (UnixCreateMode applies only on creation), so never reuse one.
        File.Delete(temp);
        FileStreamOptions options = new()
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using FileStream stream = new(temp, options);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private string BackupPath => _path + ".bak";

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort; the next write deletes a stale temp before creating it.
        }
    }

    private static SessionVaultFile Empty() => new(Guid.Empty, new List<SessionVaultEntry>());

    private enum ReadKind
    {
        Absent,
        Loaded,
        Permanent,
        KeyLost,
    }

    private readonly record struct LoadedVault(SessionVaultFile File, bool PrimaryIsGood, bool KeyLost = false);
}
