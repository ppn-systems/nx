// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat.Administration;

/// <summary>One keyset page of administered channels.</summary>
public sealed record AdministeredRoomsOutcome(OpStatus Status, IReadOnlyList<AdministeredRoomSnapshot> Rooms, bool HasMore);
