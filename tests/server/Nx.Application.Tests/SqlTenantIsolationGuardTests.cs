// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Application.Tests;

public sealed class SqlTenantIsolationGuardTests
{
    private static readonly Dictionary<string, string> s_globalSqlAllowlist = new(StringComparer.Ordinal)
    {
        ["IdentitySql.SetTenantOrganizationContext"] = "Sets transaction-local nx.organization_id RLS GUC.",
        ["IdentitySql.UpsertOrganization"] = "Global allowlisted organization tenant registry table.",
        ["IdentitySql.GetOrganizationById"] = "Global allowlisted organization tenant registry table.",
        ["IdentitySql.ListOrganizationsBySlugHint"] = "Pre-auth organization lookup by slug hint.",
        ["IdentitySql.GetOrganizationBySlug"] = "Global pre-auth organization lookup by slug.",
        ["IdentitySql.ListCandidateOrganizations"] = "Pre-auth organization lookup for first-time invite binding.",
    };

    [Fact]
    public void AllSqlConstants_ContainOrganizationIdOrAreExplicitlyAllowlisted()
    {
        Assembly infraAssembly = typeof(PostgresIdentityStore).Assembly;
        IEnumerable<Type> sqlTypes = infraAssembly.GetTypes()
            .Where(static t => t.IsClass && t.IsAbstract && t.IsSealed && t.Name.EndsWith("Sql", StringComparison.Ordinal));

        List<string> checkedStatements = [];
        List<string> violations = [];

        foreach (Type sqlType in sqlTypes)
        {
            foreach (FieldInfo field in sqlType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!field.IsLiteral || field.FieldType != typeof(string))
                {
                    continue;
                }

                string fullName = $"{sqlType.Name}.{field.Name}";
                string sql = (string)field.GetValue(null)!;
                checkedStatements.Add(fullName);

                if (s_globalSqlAllowlist.ContainsKey(fullName))
                {
                    continue;
                }

                if (!sql.Contains("organization_id", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add(fullName);
                }
            }
        }

        Assert.NotEmpty(checkedStatements);
        Assert.True(
            violations.Count == 0,
            $"SQL statements missing organization_id scope or allowlist justification: {string.Join(", ", violations)}");
    }
}
