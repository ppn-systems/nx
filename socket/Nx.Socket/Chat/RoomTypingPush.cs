// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Socket.Chat;

/// <summary>Immutable client-side snapshot of an ephemeral typing push.</summary>
public sealed record RoomTypingPush(Guid RoomId, Guid MemberId, bool IsTyping);
