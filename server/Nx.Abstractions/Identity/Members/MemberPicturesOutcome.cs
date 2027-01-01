// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity.Members;

/// <summary>The pictures of the members asked about.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Pictures">Picture of each member who has one.</param>
public sealed record MemberPicturesOutcome(OpStatus Status, IReadOnlyDictionary<MemberId, StorageObjectId> Pictures);
