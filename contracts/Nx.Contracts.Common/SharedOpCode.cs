// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Common;

/// <summary>
/// Shared cross-module Nx protocol opcodes.
/// <para>Range <c>0x7F00–0x7FFF</c> is reserved for shared and protocol-handshake packets.</para>
/// </summary>
public static class SharedOpCode
{
    /// <summary>Generic result returned by write handlers (<see cref="Common.MutationResult"/>).</summary>
    public const ushort MutationResult = 0x7F00;

    /// <summary>Client protocol hello packet (<see cref="Wire.C2S.WireHello"/>).</summary>
    public const ushort WireHello = 0x7F01;

    /// <summary>Server reply to <see cref="WireHello"/> (<see cref="Wire.S2C.WireHelloReply"/>).</summary>
    public const ushort WireHelloReply = 0x7F02;
}
