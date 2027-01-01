// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Text.Json.Serialization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Storage.LocalStore;

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ConversationRoomItem))]
[JsonSerializable(typeof(ChatMessageItem))]
[JsonSerializable(typeof(ConversationMemberItem))]
[JsonSerializable(typeof(List<ConversationMemberItem>))]
[JsonSerializable(typeof(ConversationLabelItem))]
[JsonSerializable(typeof(RoomDraftState))]
[JsonSerializable(typeof(KeptMessage))]
internal sealed partial class LocalStoreJsonContext : JsonSerializerContext
{
}
