// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Services;

/// <summary>
/// Source-generated JSON metadata for the vault entry (no reflection serializer in the browser).
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(VaultEntry))]
internal sealed partial class VaultJsonContext : JsonSerializerContext
{
}
