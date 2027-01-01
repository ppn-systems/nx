// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Handlers.Security;

/// <summary>
/// Says which RBAC nodes the application service behind a handler method checks, where the refusal is a typed reply of
/// that method. It documents and checks nothing: no middleware reads it, and how the nodes combine is the service's code.
/// A node the middleware must enforce is declared with <see cref="RequirePermissionAttribute"/> instead, never with both.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class PermissionCheckedByServiceAttribute(params string[] permissions) : Attribute
{
    /// <summary>Gets the nodes the service checks.</summary>
    public string[] Permissions { get; } = permissions;
}
