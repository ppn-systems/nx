// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.UI.Core.Models;

#pragma warning disable IDE0130 // Namespace ends in .Abstractions (LayerDependencyTests) while the file stays beside its collaborators.
namespace Nx.Shell.Services.Abstractions;
#pragma warning restore IDE0130

/// <summary>
/// Live, read-mostly view of the session state the collaborators need. Every read goes to the owner,
/// so callers must never cache a value.
/// </summary>
internal interface IWorkspaceSessionState
{
    /// <summary>Gets or sets the signed-in account (a plain, non-atomic property on the owner).</summary>
    ServerAccountDescriptor Account { get; set; }

    /// <summary>Gets the caller's current omnichannel permissions (a volatile read on the owner).</summary>
    OmnichannelPermissionSet OmnichannelPermissions { get; }

    /// <summary>Gets a value indicating whether the owner was disposed (a plain read on the owner).</summary>
    bool IsDisposed { get; }
}
