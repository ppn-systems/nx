// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Eyc;
using Nx.Contracts.Common.Activation;

namespace Nx.Infrastructure.Eyc;

/// <summary>
/// Local development-only <see cref="IEycRegistry"/> supporting in-memory organization/account registration
/// and ECDSA P-256 server activation proof generation.
/// Strictly gated on <c>Environment == Development</c> and throws in all other environments.
/// </summary>
public sealed class InMemoryEycRegistry : IEycRegistry
{
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, EycOrganization> _organizations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, EycAccount> _accounts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, EycServerStatus> _servers = new(StringComparer.Ordinal);
    private ECDsa? _signingKey;
    private string _signingKeyId = "eyc-dev-1";

    /// <summary>Initializes a new <see cref="InMemoryEycRegistry"/>.</summary>
    public InMemoryEycRegistry(string environmentName, TimeProvider? timeProvider = null)
    {
        if (!string.Equals(environmentName, "Development", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("InMemoryEycRegistry is strictly forbidden outside the Development environment.");
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Configures the ECDSA P-256 key used by <see cref="ActivateServerAsync"/>.</summary>
    public void ConfigureSigningKey(string keyId, ECDsa signingKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        ArgumentNullException.ThrowIfNull(signingKey);
        _signingKeyId = keyId;
        _signingKey = signingKey;
    }

    /// <summary>Registers or updates an organization in the sandbox registry.</summary>
    public void RegisterOrganization(EycOrganization organization)
    {
        ArgumentNullException.ThrowIfNull(organization);
        _organizations[organization.EycOrganizationId] = organization;
    }

    /// <summary>Registers or updates an account in the sandbox registry.</summary>
    public void RegisterAccount(string eycOrganizationId, string issuerKey, string subject, EycAccount account)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eycOrganizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(issuerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(account);
        _accounts[BuildAccountKey(eycOrganizationId, issuerKey, subject)] = account;
    }

    /// <inheritdoc />
    public ValueTask<EycResult<EycOrganization>> CheckOrganizationAsync(EycOrganizationQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _ = ct;

        if (!string.IsNullOrWhiteSpace(query.EycOrganizationId)
            && _organizations.TryGetValue(query.EycOrganizationId, out EycOrganization? org))
        {
            return ValueTask.FromResult(EycResult.Success(org));
        }

        return ValueTask.FromResult(EycResult.Failure<EycOrganization>(
            new EycError(EycErrorCode.NotRegistered, false, Guid.NewGuid().ToString("N"))));
    }

    /// <inheritdoc />
    public ValueTask<EycResult<EycAccount>> CheckAccountAsync(EycAccountQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _ = ct;

        string key = BuildAccountKey(query.EycOrganizationId, query.IssuerKey, query.Subject);
        if (_accounts.TryGetValue(key, out EycAccount? account))
        {
            return ValueTask.FromResult(EycResult.Success(account));
        }

        // Session rotation checks pass provider="session" and subject=memberId; allow if organization is registered.
        if (string.Equals(query.Provider, "session", StringComparison.Ordinal)
            && _organizations.TryGetValue(query.EycOrganizationId, out EycOrganization? org)
            && org.Status == EycOrganizationStatus.Registered)
        {
            return ValueTask.FromResult(EycResult.Success(new EycAccount
            {
                EycAccountId = query.Subject,
                Status = EycAccountStatus.Registered,
                IssuedAt = _timeProvider.GetUtcNow(),
            }));
        }

        return ValueTask.FromResult(EycResult.Failure<EycAccount>(
            new EycError(EycErrorCode.NotRegistered, false, Guid.NewGuid().ToString("N"))));
    }

    /// <inheritdoc />
    public ValueTask<EycResult<EycActivation>> ActivateServerAsync(EycActivationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _ = ct;

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset expires = now.AddDays(30);
        Guid serverGuid = Guid.CreateVersion7();
        string serverId = serverGuid.ToString("D");

        EycActivationProofPayload payload = new()
        {
            Version = 1,
            ServerId = serverGuid,
            PublicHostname = request.PublicHostname,
            ServerPublicKeyHex = request.ServerX25519PublicKeyHex,
            WebSocketUrl = request.RealtimeEndpoints.Count > 0 ? request.RealtimeEndpoints[0] : string.Empty,
            WireProtocolVersion = request.WireProtocolVersion,
            NotBeforeUnixSeconds = now.ToUnixTimeSeconds(),
            NotAfterUnixSeconds = expires.ToUnixTimeSeconds(),
            KeyId = _signingKeyId,
        };

        byte[] proofBytes = JsonSerializer.SerializeToUtf8Bytes(
            payload,
            ActivationProofJsonContext.Default.EycActivationProofPayload);

        byte[] signature = _signingKey is not null
            ? _signingKey.SignData(proofBytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
            : Encoding.UTF8.GetBytes("sandbox-unsigned");

        _servers[serverId] = new EycServerStatus(EycServerStatusKind.Active, now);

        return ValueTask.FromResult(EycResult.Success(new EycActivation
        {
            ServerId = serverId,
            ProofBytes = proofBytes,
            Signature = signature,
            SignatureKeyId = _signingKeyId,
            NotAfter = expires,
        }));
    }

    /// <inheritdoc />
    public ValueTask<EycResult<EycActivation>> RenewActivationAsync(EycRenewRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _ = ct;
        return ValueTask.FromResult(EycResult.Failure<EycActivation>(
            new EycError(EycErrorCode.Unavailable, true, Guid.NewGuid().ToString("N"))));
    }

    /// <inheritdoc />
    public ValueTask<EycResult<EycServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        _ = ct;

        if (_servers.TryGetValue(serverId, out EycServerStatus? status))
        {
            return ValueTask.FromResult(EycResult.Success(status));
        }

        return ValueTask.FromResult(EycResult.Success(
            new EycServerStatus(EycServerStatusKind.Active, _timeProvider.GetUtcNow())));
    }

    private static string BuildAccountKey(string eycOrganizationId, string issuerKey, string subject)
        => string.Concat(eycOrganizationId, "|", issuerKey, "|", subject);
}
