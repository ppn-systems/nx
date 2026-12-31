// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Npgsql;
using Xunit;

namespace Nx.Application.Tests.Fixtures;

/// <summary>Reads executed query plans, for the statements whose cost depends on reading a list once.</summary>
internal static class PostgresPlan
{
    /// <summary>
    /// Runs <paramref name="sql"/> under <c>EXPLAIN ANALYZE</c> and asserts that every scan of <paramref name="relation"/> ran
    /// once, and that nothing above it, up to the value it is collected into, was run again either.
    /// </summary>
    public static async Task AssertReadOnceAsync(NpgsqlDataSource source, string sql, string relation, params object[] parameters)
    {
        NpgsqlConnection conn = await source.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand explain = new("EXPLAIN (ANALYZE, FORMAT JSON) " + sql.TrimEnd().TrimEnd(';'), conn);
            foreach (object parameter in parameters)
            {
                _ = explain.Parameters.AddWithValue(parameter);
            }

            using JsonDocument plan = JsonDocument.Parse((string)(await explain.ExecuteScalarAsync().ConfigureAwait(false))!);
            List<double> loops = [.. LoopsOf(plan.RootElement[0].GetProperty("Plan"), relation, 1)];

            Assert.NotEmpty(loops);
            Assert.True(loops.All(static l => l <= 1), plan.RootElement.GetRawText());
        }
    }

    // For each scan of the relation, the most loops of any node between it and the root, or the InitPlan that holds it.
    private static IEnumerable<double> LoopsOf(JsonElement node, string relation, double above)
    {
        bool initPlan = node.TryGetProperty("Parent Relationship", out JsonElement parent) && parent.GetString() == "InitPlan";
        double own = node.GetProperty("Actual Loops").GetDouble();
        double most = initPlan ? own : Math.Max(above, own);
        if (node.TryGetProperty("Relation Name", out JsonElement name) && name.GetString() == relation)
        {
            yield return most;
        }

        if (node.TryGetProperty("Plans", out JsonElement plans))
        {
            foreach (double found in plans.EnumerateArray().SelectMany(child => LoopsOf(child, relation, most)))
            {
                yield return found;
            }
        }
    }
}
