// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;

namespace Nx.Contracts.Common.Activation;

/// <summary>
/// Native AOT source-generated JSON context for EYC server activation proofs.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(EycActivationProofPayload))]
[JsonSerializable(typeof(SignedServerActivationProof))]
public sealed partial class ActivationProofJsonContext : JsonSerializerContext;
