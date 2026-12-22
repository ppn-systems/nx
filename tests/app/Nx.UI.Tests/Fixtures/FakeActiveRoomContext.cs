// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.Tests.Fixtures;

internal sealed class FakeActiveRoomContext : IActiveRoomContext
{
    public Guid ActiveRoomId { get; set; }

    public ConversationRoomItem? ActiveRoom { get; set; }

    public bool IsOmnichannelRoom { get; set; }
}
