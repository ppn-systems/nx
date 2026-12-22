// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Domain.Storage;

/// <summary>A pending storage object row that is a candidate for the abandoned-upload sweep.</summary>
/// <param name="Id">Object identifier.</param>
/// <param name="ObjectKey">Server-generated private bucket object key.</param>
public sealed record PendingObjectRef(StorageObjectId Id, string ObjectKey);
