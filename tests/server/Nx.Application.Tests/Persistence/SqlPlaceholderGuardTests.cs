// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Xunit;

namespace Nx.Application.Tests.Persistence;

/// <summary>
/// Guards against SQL constants that still contain an un-interpolated <c>{Identifier}</c> placeholder
/// (a plain <c>"""</c> raw string where <c>$"""</c> was intended), which PostgreSQL rejects at runtime.
/// </summary>
public sealed partial class SqlPlaceholderGuardTests
{
    // Key "Type.Field", value: mandatory reason the placeholder is intentional.
    private static readonly Dictionary<string, string> s_allowlist = new(StringComparer.Ordinal);

    [GeneratedRegex(@"\{[A-Za-z_][A-Za-z0-9_]*\}")]
    private static partial Regex PlaceholderRegex();

    [Fact]
    public void NoSqlConstant_ContainsAnUnInterpolatedPlaceholder()
    {
        Assembly infraAssembly = typeof(PostgresOrganizationStore).Assembly;
        IEnumerable<Type> sqlTypes = infraAssembly.GetTypes()
            .Where(static t => t.IsClass && t.IsAbstract && t.IsSealed && t.Name.EndsWith("Sql", StringComparison.Ordinal));

        int scanned = 0;
        List<string> violations = [];

        foreach (Type sqlType in sqlTypes)
        {
            foreach (FieldInfo field in sqlType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (field.FieldType != typeof(string) || !(field.IsLiteral || field.IsInitOnly))
                {
                    continue;
                }

                string fullName = $"{sqlType.Name}.{field.Name}";
                if (s_allowlist.ContainsKey(fullName))
                {
                    continue;
                }

                string sql = (string)field.GetValue(null)!;
                scanned++;
                foreach (string placeholder in FindPlaceholders(sql))
                {
                    violations.Add($"{fullName}: {placeholder}");
                }
            }
        }

        Assert.True(scanned >= 100, $"Only {scanned} SQL constants scanned.");
        Assert.True(
            violations.Count == 0,
            $"SQL constants with un-interpolated placeholders: {string.Join("; ", violations)}");
    }

    [Fact]
    public void Guard_DetectsPlaceholder_InSyntheticSql()
    {
        Assert.Equal(["{Cols}"], FindPlaceholders("SELECT {Cols} FROM t"));
        Assert.Empty(FindPlaceholders("SELECT '{\"a\":1}'::jsonb, '{}'::text[]"));
    }

    private static List<string> FindPlaceholders(string sql)
    {
        List<string> found = [];
        foreach (Match match in PlaceholderRegex().Matches(sql))
        {
            found.Add(match.Value);
        }

        return found;
    }
}
