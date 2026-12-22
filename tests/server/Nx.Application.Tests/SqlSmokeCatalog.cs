// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Application.Tests;

/// <summary>One hand-written SQL constant, named <c>Type.Field</c>.</summary>
internal readonly record struct SqlEntry(string Name, string Sql, bool IsFragment);

/// <summary>
/// DB-free catalog of every hand-written SQL constant (the <c>*Sql</c> classes, the shared column lists of the
/// <c>*SqlColumns</c> classes plus the three inline constants) and the small lexical helpers the smoke runner needs.
/// </summary>
internal static class SqlSmokeCatalog
{
    private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private static readonly (Type Owner, string Field)[] s_inline =
    [
        (typeof(PostgresAdvisoryLockSession), "TryLockStatement"),
        (typeof(PostgresAdvisoryLockSession), "UnlockStatement"),
        (typeof(PostgresRuntimeRoleGuard), "InspectSql"),
    ];

    /// <summary>Statements that are deliberately not prepared. Key <c>Type.Field</c>, value a mandatory reason. Starts empty.</summary>
    internal static readonly Dictionary<string, string> NotPreparedAllowlist = new(StringComparer.Ordinal);

    /// <summary>Explicit parameter types for statements PostgreSQL cannot infer (arity-exact, <c>$1..$n</c>).</summary>
    internal static readonly Dictionary<string, string[]> ExplicitParameterTypes = new(StringComparer.Ordinal)
    {
        ["FriendshipSql.AreFriends"] = ["uuid", "uuid", "uuid"],
        ["FriendshipSql.InsertFriendship"] = ["uuid", "uuid", "uuid", "timestamptz"],
        ["FriendshipSql.DeleteFriendship"] = ["uuid", "uuid", "uuid"],
        ["ChannelAccountSql.SetChannelAccountState"] = ["uuid", "uuid", "smallint", "text"],
        ["RoutingSql.ListEscalationCandidates"] = ["uuid", "timestamptz", "integer"],
    };

    internal static readonly string[] StatementKeywords = ["SELECT", "INSERT", "UPDATE", "DELETE", "WITH", "VALUES"];

    internal static IReadOnlyList<SqlEntry> Load()
    {
        List<SqlEntry> entries = [];
        IEnumerable<Type> sqlTypes = typeof(PostgresOrganizationStore).Assembly.GetTypes()
            .Where(static t => t.IsClass && t.IsAbstract && t.IsSealed && (t.Name.EndsWith("Sql", StringComparison.Ordinal) || IsColumnListClass(t.Name)));

        foreach (Type sqlType in sqlTypes)
        {
            foreach (FieldInfo field in sqlType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (field.FieldType != typeof(string) || !(field.IsLiteral || field.IsInitOnly))
                {
                    continue;
                }

                entries.Add(new SqlEntry(sqlType.Name + "." + field.Name, (string)field.GetValue(null)!, field.IsPrivate || IsColumnListClass(sqlType.Name)));
            }
        }

        foreach ((Type owner, string fieldName) in s_inline)
        {
            FieldInfo field = owner.GetField(fieldName, AllStatic)
                ?? throw new InvalidOperationException($"Inline SQL constant {owner.Name}.{fieldName} no longer exists.");
            entries.Add(new SqlEntry(owner.Name + "." + fieldName, (string)field.GetValue(null)!, false));
        }

        entries.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return entries;
    }

    /// <summary>A class of column lists shared by several <c>*Sql</c> classes; its constants are fragments only.</summary>
    internal static bool IsColumnListClass(string typeName) => typeName.EndsWith("SqlColumns", StringComparison.Ordinal);

    /// <summary>Splits on <c>;</c> outside literals, identifiers, comments and dollar quotes; trims and drops empty pieces.</summary>
    internal static IReadOnlyList<string> Split(string sql)
    {
        char[] masked = Mask(sql);
        List<string> pieces = [];
        int start = 0;
        for (int i = 0; i <= sql.Length; i++)
        {
            if (i == sql.Length || masked[i] == ';')
            {
                string piece = sql[start..i].Trim();
                if (piece.Length > 0)
                {
                    pieces.Add(piece);
                }

                start = i + 1;
            }
        }

        return pieces;
    }

    /// <summary>The highest <c>$N</c> outside literals, identifiers, comments and dollar quotes; 0 when none.</summary>
    internal static int MaxParameter(string sql)
    {
        char[] masked = Mask(sql);
        int max = 0;
        for (int i = 0; i < masked.Length; i++)
        {
            if (masked[i] != '$' || i + 1 >= masked.Length || !char.IsAsciiDigit(masked[i + 1]))
            {
                continue;
            }

            int value = 0;
            int j = i + 1;
            while (j < masked.Length && char.IsAsciiDigit(masked[j]))
            {
                value = checked((value * 10) + (masked[j] - '0'));
                j++;
            }

            max = Math.Max(max, value);
            i = j - 1;
        }

        return max;
    }

    /// <summary>The first run of letters (upper-cased) after whitespace and comments.</summary>
    internal static string FirstKeyword(string sql)
    {
        char[] masked = Mask(sql);
        int i = 0;
        while (i < masked.Length && !char.IsAsciiLetter(masked[i]))
        {
            i++;
        }

        StringBuilder sb = new();
        while (i < masked.Length && char.IsAsciiLetter(masked[i]))
        {
            _ = sb.Append(char.ToUpperInvariant(masked[i]));
            i++;
        }

        return sb.ToString();
    }

    /// <summary>Returns a same-length copy where quoted text and comments are replaced by spaces.</summary>
    private static char[] Mask(string sql)
    {
        char[] result = sql.ToCharArray();
        int n = sql.Length;
        int i = 0;
        while (i < n)
        {
            char c = sql[i];
            if (c == '-' && i + 1 < n && sql[i + 1] == '-')
            {
                int end = sql.IndexOf('\n', i);
                int stop = end < 0 ? n : end;
                Blank(result, i, stop);
                i = stop;
            }
            else if (c == '/' && i + 1 < n && sql[i + 1] == '*')
            {
                int end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                int stop = end < 0 ? n : end + 2;
                Blank(result, i, stop);
                i = stop;
            }
            else if (c == '\'' || c == '"')
            {
                int j = i + 1;
                while (j < n)
                {
                    if (sql[j] == c)
                    {
                        if (j + 1 < n && sql[j + 1] == c)
                        {
                            j += 2;
                            continue;
                        }

                        break;
                    }

                    j++;
                }

                int stop = Math.Min(j + 1, n);
                Blank(result, i, stop);
                i = stop;
            }
            else if (c == '$' && TryReadDollarTag(sql, i, out string tag))
            {
                int end = sql.IndexOf(tag, i + tag.Length, StringComparison.Ordinal);
                int stop = end < 0 ? n : end + tag.Length;
                Blank(result, i, stop);
                i = stop;
            }
            else
            {
                i++;
            }
        }

        return result;
    }

    private static bool TryReadDollarTag(string sql, int start, out string tag)
    {
        tag = string.Empty;
        int j = start + 1;
        if (j < sql.Length && (char.IsAsciiLetter(sql[j]) || sql[j] == '_'))
        {
            j++;
            while (j < sql.Length && (char.IsAsciiLetterOrDigit(sql[j]) || sql[j] == '_'))
            {
                j++;
            }
        }

        if (j < sql.Length && sql[j] == '$')
        {
            tag = sql[start..(j + 1)];
            return true;
        }

        return false;
    }

    private static void Blank(char[] buffer, int from, int to)
    {
        for (int k = from; k < to; k++)
        {
            buffer[k] = ' ';
        }
    }
}
