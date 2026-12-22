// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Handlers.Protocol;

/// <summary>
/// Wire opcode band boundaries shared across inbound protocol middleware.
/// </summary>
internal static class WireOpCodeBands
{
    public const ushort FrameworkOpCodeMax = 0x00FF;
}
