// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Shell.Platform.Protection;

/// <summary>Marks a lost key whose Keystore entry may still be there: nothing is deleted and no new key is made over it.</summary>
internal sealed class KeystoreEntryKeptException(Exception inner)
    : Exception("The Keystore entry was left in place (" + inner.GetType().Name + ").", inner);
