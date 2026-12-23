// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Nx.Connector.Messenger.Graph;

/// <summary>Source-generated JSON metadata (Native AOT: no reflection serializers).</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(GraphSendRequest))]
[JsonSerializable(typeof(GraphRecipient))]
[JsonSerializable(typeof(GraphAttachmentMessage))]
[JsonSerializable(typeof(GraphSendResponse))]
[JsonSerializable(typeof(GraphErrorResponse))]
[JsonSerializable(typeof(Dictionary<string, List<GraphUsageEntry>>))]
internal sealed partial class MessengerGraphJsonContext : JsonSerializerContext
{
}
