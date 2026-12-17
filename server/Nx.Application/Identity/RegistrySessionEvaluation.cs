// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Abstractions.Registry;

namespace Nx.Application.Identity;

/// <summary>
/// Result returned by <see cref="CachingTenantRegistryDecorator.EvaluateExistingSessionAsync"/>.
/// </summary>
public sealed record RegistrySessionEvaluation(RegistrySessionVerdict Verdict, RegistryError? Error);
