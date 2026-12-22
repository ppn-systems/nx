// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Handlers.Security;

/// <summary>
/// Declares the fine-grained RBAC permission node required on an authenticated handler method,
/// evaluated in O(1) by <c>OrganizationScopeMiddleware</c> via Nalix source-generated metadata.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class RequirePermissionAttribute(string permission) : Attribute
{
    /// <summary>Gets the required RBAC permission node (e.g. <c>chat.message.post</c>).</summary>
    public string Permission { get; } = permission;
}
