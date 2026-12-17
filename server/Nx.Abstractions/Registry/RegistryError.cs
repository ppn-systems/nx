// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Registry;

/// <summary>
/// Structured error returned by <see cref="ITenantRegistry"/> operations.
/// </summary>
/// <param name="Code">Tenant registry contract error code.</param>
/// <param name="Retryable">Whether the failure is transient and eligible for retry/outage-grace handling.</param>
/// <param name="CorrelationId">Correlation identifier for diagnostics.</param>
public sealed record RegistryError(RegistryErrorCode Code, bool Retryable, string CorrelationId);
