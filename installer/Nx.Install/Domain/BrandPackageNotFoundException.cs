// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Install.Domain;

/// <summary>Domain exception indicating no compatible Windows package was published for the requested brand.</summary>
internal sealed class BrandPackageNotFoundException(string message) : InvalidOperationException(message);
