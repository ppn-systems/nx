// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace Nx.Application.Tests.Persistence;

/// <summary>One failed constant. <c>Extra</c> carries the NEEDS-TYPES hint.</summary>
internal sealed record SmokeFailure(string Name, string Kind, string Phase, string SqlState, string Message, string Near, string Extra = "");

/// <summary>Result of a smoke run; every failure of the whole run is in <see cref="Format"/>.</summary>
internal sealed record SmokeReport(int Prepared, int Planned, IReadOnlyList<SmokeFailure> Failures)
{
    internal string Format()
    {
        StringBuilder sb = new();
        foreach (SmokeFailure f in this.Failures)
        {
            _ = sb.Append("SQL-SMOKE FAIL ").Append(f.Kind).Append(' ').Append(f.Name)
              .Append(" phase=").Append(f.Phase)
              .Append(" sqlstate=").Append(f.SqlState)
              .Append(" :: ").Append(f.Message)
              .Append(" :: near \"").Append(f.Near).Append('"');
            if (f.Extra.Length > 0)
            {
                _ = sb.Append(" :: ").Append(f.Extra);
            }

            _ = sb.Append('\n');
        }

        _ = sb.Append(CultureInfo.InvariantCulture, $"SQL-SMOKE SUMMARY prepared={this.Prepared} planned={this.Planned} failed={this.Failures.Count}");
        return sb.ToString();
    }
}

/// <summary>
/// Sends every statement to PostgreSQL as <c>PREPARE</c> (parse analysis + rewrite) followed by
/// <c>EXPLAIN (COSTS OFF) EXECUTE</c> with a forced generic plan (planning, never execution).
/// </summary>
internal static class SqlSmokeRunner
{
    private static readonly HashSet<string> s_inferenceClass = new(StringComparer.Ordinal)
    {
        "42P18", "42804", "42883", "42725", "42P08",
    };

    internal static async Task<SmokeReport> RunAsync(
        NpgsqlConnection connection,
        IReadOnlyList<SqlEntry> statements,
        IReadOnlyDictionary<string, string[]> explicitTypes,
        CancellationToken ct)
    {
        List<SmokeFailure> failures = [];
        int prepared = 0;
        int planned = 0;
        int counter = 0;

        await ExecAsync(connection, "SET plan_cache_mode = force_generic_plan", ct).ConfigureAwait(false);

        foreach (SqlEntry entry in statements)
        {
            IReadOnlyList<string> pieces = SqlSmokeCatalog.Split(entry.Sql);
            for (int p = 0; p < pieces.Count; p++)
            {
                string piece = pieces[p];
                string name = pieces.Count == 1 ? entry.Name : entry.Name + "#" + (p + 1).ToString(CultureInfo.InvariantCulture);
                counter++;
                string stmt = "nx_smoke_" + counter.ToString(CultureInfo.InvariantCulture);
                string[]? types = null;
                if (pieces.Count == 1 && explicitTypes.TryGetValue(entry.Name, out string[]? found))
                {
                    types = found;
                }

                try
                {
                    if (types is not null)
                    {
                        string probePrefix = "PREPARE " + stmt + "_u AS ";
                        try
                        {
                            await ExecAsync(connection, probePrefix + piece, ct).ConfigureAwait(false);
                            failures.Add(new SmokeFailure(name, "STALE-OVERRIDE", "prepare", "-", "untyped PREPARE now succeeds; remove the ExplicitParameterTypes entry", string.Empty));
                        }
                        catch (PostgresException ex) when (s_inferenceClass.Contains(ex.SqlState))
                        {
                            // Expected: the override is still needed.
                        }
                        catch (PostgresException ex)
                        {
                            failures.Add(ToFailure(name, "DEFECT", "prepare", ex, piece, probePrefix.Length));
                            continue;
                        }
                    }

                    string prefix = "PREPARE " + stmt + (types is null ? string.Empty : " (" + string.Join(", ", types) + ")") + " AS ";
                    try
                    {
                        await ExecAsync(connection, prefix + piece, ct).ConfigureAwait(false);
                    }
                    catch (PostgresException ex)
                    {
                        bool needsTypes = types is null && s_inferenceClass.Contains(ex.SqlState);
                        SmokeFailure failure = ToFailure(name, needsTypes ? "NEEDS-TYPES" : "DEFECT", "prepare", ex, piece, prefix.Length);
                        if (needsTypes)
                        {
                            failure = failure with
                            {
                                Extra = "params=" + SqlSmokeCatalog.MaxParameter(piece).ToString(CultureInfo.InvariantCulture)
                                    + " :: add ExplicitParameterTypes[\"" + entry.Name + "\"]",
                            };
                        }

                        failures.Add(failure);
                        continue;
                    }

                    prepared++;

                    int count;
                    using (NpgsqlCommand countCmd = new(
                        "SELECT cardinality(parameter_types) FROM pg_prepared_statements WHERE name = '" + stmt + "'", connection))
                    {
                        object? scalar = await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                        count = Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
                    }

                    string args = count == 0 ? string.Empty : "(" + string.Join(", ", Enumerable.Repeat("NULL", count)) + ")";
                    try
                    {
                        await ExecAsync(connection, "EXPLAIN (COSTS OFF) EXECUTE " + stmt + args, ct).ConfigureAwait(false);
                        planned++;
                    }
                    catch (PostgresException ex)
                    {
                        failures.Add(ToFailure(name, "DEFECT", "plan", ex, piece, -1));
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not PostgresException)
                {
                    failures.Add(new SmokeFailure(name, "CLIENT-ERROR", "prepare", ex.GetType().Name, Flatten(ex.Message), string.Empty));
                }
            }
        }

        return new SmokeReport(prepared, planned, failures);
    }

    private static SmokeFailure ToFailure(string name, string kind, string phase, PostgresException ex, string piece, int prefixLength)
    {
        string near = string.Empty;
        if (prefixLength >= 0 && ex.Position > 0)
        {
            int start = Math.Clamp(ex.Position - 1 - prefixLength, 0, piece.Length);
            int len = Math.Min(60, piece.Length - start);
            near = CollapseWhitespace(piece[start..(start + len)]);
        }

        return new SmokeFailure(name, kind, phase, ex.SqlState, Flatten(ex.MessageText), near);
    }

    private static string Flatten(string text) => text.Replace('\r', ' ').Replace('\n', ' ');

    private static string CollapseWhitespace(string text)
    {
        StringBuilder sb = new(text.Length);
        bool lastSpace = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!lastSpace)
                {
                    _ = sb.Append(' ');
                }

                lastSpace = true;
            }
            else
            {
                _ = sb.Append(c);
                lastSpace = false;
            }
        }

        return sb.ToString();
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, connection);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
