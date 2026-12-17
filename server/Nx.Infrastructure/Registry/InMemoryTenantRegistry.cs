// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Registry;
using Nx.Contracts.Common.Activation;

namespace Nx.Infrastructure.Registry;

/// <summary>
/// Local development-only <see cref="ITenantRegistry"/> supporting in-memory organization/account registration
/// and ECDSA P-256 server activation proof generation.
/// Strictly gated on <c>Environment == Development</c> and throws in all other environments.
/// </summary>
public sealed class InMemoryTenantRegistry : ITenantRegistry
{
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, RegistryOrganization> _organizations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RegistryAccount> _accounts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RegistryServerStatus> _servers = new(StringComparer.Ordinal);
    private ECDsa? _signingKey;
    private string _signingKeyId = "nx-dev-1";

    /// <summary>Initializes a new <see cref="InMemoryTenantRegistry"/>.</summary>
    public InMemoryTenantRegistry(string environmentName, TimeProvider? timeProvider = null)
    {
        if (!string.Equals(environmentName, "Development", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("InMemoryTenantRegistry is strictly forbidden outside the Development environment.");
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
    public void RegisterOrganization(RegistryOrganization organization)
    {
        ArgumentNullException.ThrowIfNull(organization);
        _organizations[organization.RegistryOrganizationId] = organization;
    }

    /// <summary>Registers or updates an account in the sandbox registry.</summary>
    public void RegisterAccount(string registryOrganizationId, string issuerKey, string subject, RegistryAccount account)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(registryOrganizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(issuerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(account);
        _accounts[BuildAccountKey(registryOrganizationId, issuerKey, subject)] = account;
    }

    /// <inheritdoc />
    public ValueTask<RegistryResult<RegistryOrganization>> CheckOrganizationAsync(RegistryOrganizationQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _ = ct;

        if (!string.IsNullOrWhiteSpace(query.RegistryOrganizationId)
            && _organizations.TryGetValue(query.RegistryOrganizationId, out RegistryOrganization? org))
        {
            return ValueTask.FromResult(RegistryResult.Success(org));
        }

        return ValueTask.FromResult(RegistryResult.Failure<RegistryOrganization>(
            new RegistryError(RegistryErrorCode.NotRegistered, false, Guid.NewGuid().ToString("N"))));
    }

    /// <inheritdoc />
    public ValueTask<RegistryResult<RegistryAccount>> CheckAccountAsync(RegistryAccountQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _ = ct;

        string key = BuildAccountKey(query.RegistryOrganizationId, query.IssuerKey, query.Subject);
        if (_accounts.TryGetValue(key, out RegistryAccount? account))
        {
            return ValueTask.FromResult(RegistryResult.Success(account));
        }

        // Session rotation checks pass provider="session" and subject=memberId; allow if organization is registered.
        if (string.Equals(query.Provider, "session", StringComparison.Ordinal)
            && _organizations.TryGetValue(query.RegistryOrganizationId, out RegistryOrganization? org)
            && org.Status == RegistryOrganizationStatus.Registered)
        {
            return ValueTask.FromResult(RegistryResult.Success(new RegistryAccount
            {
                RegistryAccountId = query.Subject,
                Status = RegistryAccountStatus.Registered,
                IssuedAt = _timeProvider.GetUtcNow(),
            }));
        }

        return ValueTask.FromResult(RegistryResult.Failure<RegistryAccount>(
            new RegistryError(RegistryErrorCode.NotRegistered, false, Guid.NewGuid().ToString("N"))));
    }

    /// <inheritdoc />
    public ValueTask<RegistryResult<ServerActivation>> ActivateServerAsync(ServerActivationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _ = ct;

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset expires = now.AddDays(30);
        Guid serverGuid = Guid.CreateVersion7();
        string serverId = serverGuid.ToString("D");

        ServerActivationProofPayload payload = new()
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
            ActivationProofJsonContext.Default.ServerActivationProofPayload);

        byte[] signature = _signingKey is not null
            ? _signingKey.SignData(proofBytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
            : Encoding.UTF8.GetBytes("sandbox-unsigned");

        _servers[serverId] = new RegistryServerStatus(RegistryServerStatusKind.Active, now);

        return ValueTask.FromResult(RegistryResult.Success(new ServerActivation
        {
            ServerId = serverId,
            ProofBytes = proofBytes,
            Signature = signature,
            SignatureKeyId = _signingKeyId,
            NotAfter = expires,
        }));
    }

    /// <inheritdoc />
    public ValueTask<RegistryResult<ServerActivation>> RenewActivationAsync(ServerActivationRenewRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _ = ct;
        return ValueTask.FromResult(RegistryResult.Failure<ServerActivation>(
            new RegistryError(RegistryErrorCode.Unavailable, true, Guid.NewGuid().ToString("N"))));
    }

    /// <inheritdoc />
    public ValueTask<RegistryResult<RegistryServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        _ = ct;

        if (_servers.TryGetValue(serverId, out RegistryServerStatus? status))
        {
            return ValueTask.FromResult(RegistryResult.Success(status));
        }

        return ValueTask.FromResult(RegistryResult.Success(
            new RegistryServerStatus(RegistryServerStatusKind.Active, _timeProvider.GetUtcNow())));
    }

    private static string BuildAccountKey(string registryOrganizationId, string issuerKey, string subject)
        => string.Concat(registryOrganizationId, "|", issuerKey, "|", subject);
}
