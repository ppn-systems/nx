// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.FCM.Payload;

/// <summary>
/// A privacy-preserving push message: fixed localized strings plus an id-only data map. Never carries message
/// text, file names, room titles, or contact data.
/// </summary>
/// <param name="Title">Fixed localized title.</param>
/// <param name="Body">Fixed localized body chosen by reason.</param>
/// <param name="Data">Data map with exactly the keys <c>v, kind, organization, room, seq, reason</c>.</param>
internal sealed record PushMessage(string Title, string Body, IReadOnlyList<KeyValuePair<string, string>> Data);
