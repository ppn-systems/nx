// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identity;

namespace Nx.Handlers.Security;

/// <summary>
/// Declares the fine-grained <see cref="NxPermissionKind"/> required on an authenticated handler method,
/// evaluated by <c>OrganizationScopeMiddleware</c> via Nalix source-generated metadata.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class NxRequireAttribute(NxPermissionKind permission) : Attribute
{
    /// <summary>Gets the required permission kind.</summary>
    public NxPermissionKind Permission { get; } = permission;
}
