// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Satellites.Http;

/// <summary>Maps the leading bytes of a downloaded body to a content type; supplied by the calling connector.</summary>
/// <param name="bytes">The downloaded body.</param>
/// <returns>The sniffed content type.</returns>
public delegate string ContentTypeSniffer(ReadOnlySpan<byte> bytes);
