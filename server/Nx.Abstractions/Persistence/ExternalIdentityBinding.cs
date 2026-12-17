// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Result of looking up an external identity binding along with its owning organization and member.
/// </summary>
/// <param name="Identity">External identity record.</param>
/// <param name="Organization">Owning organization record.</param>
/// <param name="Member">Bound member record.</param>
public sealed record ExternalIdentityBinding(
    ExternalIdentityRecord Identity,
    OrganizationRecord Organization,
    MemberRecord Member);
