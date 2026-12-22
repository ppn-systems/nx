// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Nx.Socket.Sessions;

namespace Nx.Shell.Serialization;

/// <summary>Plain content of the session vault file before OS protection: the device id and every stored session.</summary>
internal sealed record SessionVaultFile(Guid DeviceId, List<SessionVaultEntry> Entries);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SessionVaultFile))]
internal sealed partial class SessionVaultJsonContext : JsonSerializerContext;
