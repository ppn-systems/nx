// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.Json.Serialization;
using Nx.UI.Core.Models;

namespace Nx.UI.Storage.Privacy;

[JsonSerializable(typeof(PrivacyAckRecord))]
internal sealed partial class PrivacyAckJsonContext : JsonSerializerContext;
