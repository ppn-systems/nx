// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel.Tags;

/// <summary>Outcome of checking whether requested tags can be applied to a conversation.</summary>
public enum TagApplyCheck
{
    /// <summary>Every requested tag may be applied.</summary>
    Ok,

    /// <summary>A requested tag is not in the catalog.</summary>
    UnknownTag,

    /// <summary>A requested tag is archived and not already attached.</summary>
    ArchivedNotAttached,
}
