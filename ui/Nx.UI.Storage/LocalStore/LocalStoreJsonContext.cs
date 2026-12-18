// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;
using Nx.UI.Core.Models;

namespace Nx.UI.Storage.LocalStore;

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ConversationRoomItem))]
[JsonSerializable(typeof(ChatMessageItem))]
[JsonSerializable(typeof(ConversationMemberItem))]
[JsonSerializable(typeof(ConversationLabelItem))]
[JsonSerializable(typeof(RoomDraftState))]
internal sealed partial class LocalStoreJsonContext : JsonSerializerContext
{
}
