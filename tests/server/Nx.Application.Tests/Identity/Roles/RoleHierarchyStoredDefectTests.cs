// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using Nalix.Abstractions.Security;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>A cycle or a missing parent that is already stored: compiling ends and grants nothing the roles do not list.</summary>
public sealed class RoleHierarchyStoredDefectTests
{
    [Fact]
    public void StoredCycle_EndsWithoutGrantingAnything()
        => Assert.Throws<InvalidDataException>(() => RoleHierarchyCompiler.CompileCatalog(
            [Role("a", Permissions.ChatMessagePost, "b"), Role("b", Permissions.ChatMentionAll, "a")]));

    [Fact]
    public void StoredMissingParent_GrantsOnlyWhatTheRoleLists()
    {
        CompiledRole compiled = RoleHierarchyCompiler.CompileCatalog([Role("a", Permissions.ChatMessagePost, "gone")])["a"];

        Assert.Equal([Permissions.ChatMessagePost], compiled.ExactPermissions);
        Assert.Empty(compiled.WildcardPrefixes);
        Assert.False(compiled.HasWildcardAll);
    }

    private static OrganizationRoleDefinition Role(string slug, string permission, string parent)
        => new()
        {
            Id = RoleId.NewVersion7(),
            OrganizationId = OrganizationId.NewVersion7(),
            Slug = slug,
            DisplayName = slug,
            Priority = 10,
            AuthorityTier = PermissionLevel.USER,
            Permissions = [permission],
            Inherits = [parent],
        };
}
