// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Npgsql;

namespace Nx.Application.Tests.Persistence.Migrations;

/// <summary>Deterministic text dump of the PostgreSQL catalog used to prove schema equivalence and to guard the golden snapshot.</summary>
internal static class SchemaCatalogDump
{
    private const string GoldenResourceName = "schema-catalog.txt";

    /// <summary>One line per catalog object; owners are normalised to <c>&lt;owner&gt;</c>, OIDs and ordinals are dropped.</summary>
    internal const string Sql = """
        SELECT regexp_replace(section || ' | ' || item, '\s+', ' ', 'g') AS line FROM (
          SELECT 'extension' AS section, extname::text AS item FROM pg_extension WHERE extname <> 'plpgsql'
          UNION ALL
          SELECT 'table', c.relname || ' kind=' || c.relkind::text || ' rls=' || c.relrowsecurity || ' force=' || c.relforcerowsecurity
                 || ' opts=' || coalesce(array_to_string(c.reloptions, ','), '') || ' owner=<owner>'
          FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
          WHERE n.nspname = 'public' AND c.relkind IN ('r','p','v','m','S','f')
          UNION ALL
          SELECT 'column', c.relname || '.' || a.attname || ' ' || format_type(a.atttypid, a.atttypmod)
                 || ' notnull=' || a.attnotnull || ' gen=' || a.attgenerated::text || ' ident=' || a.attidentity::text
                 || ' default=' || coalesce(pg_get_expr(d.adbin, d.adrelid), '')
                 || ' collation=' || coalesce(a.attcollation::regcollation::text, '')
          FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid JOIN pg_namespace n ON n.oid = c.relnamespace
          LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
          WHERE n.nspname = 'public' AND c.relkind = 'r' AND a.attnum > 0 AND NOT a.attisdropped
          UNION ALL
          SELECT 'constraint', c.conrelid::regclass::text || ' ' || c.conname || ' ' || pg_get_constraintdef(c.oid)
                 || ' deferrable=' || c.condeferrable || ' validated=' || c.convalidated
          FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace WHERE n.nspname = 'public' AND c.contype <> 'n'
          UNION ALL
          SELECT 'index', indexdef FROM pg_indexes WHERE schemaname = 'public'
          UNION ALL
          SELECT 'policy', tablename || ' ' || policyname || ' permissive=' || permissive || ' roles=' || roles::text
                 || ' cmd=' || cmd || ' using=' || coalesce(qual, '') || ' check=' || coalesce(with_check, '')
          FROM pg_policies WHERE schemaname = 'public'
          UNION ALL
          SELECT 'role', rolname || ' login=' || rolcanlogin || ' super=' || rolsuper || ' createdb=' || rolcreatedb
                 || ' createrole=' || rolcreaterole || ' bypassrls=' || rolbypassrls || ' inherit=' || rolinherit
                 || ' repl=' || rolreplication || ' connlimit=' || rolconnlimit
          FROM pg_roles WHERE rolname = 'nx_app'
          UNION ALL
          SELECT 'grant-table', c.relname || ' ' || CASE WHEN x.grantee = 0 THEN 'PUBLIC' WHEN x.grantee = c.relowner THEN '<owner>' ELSE pg_get_userbyid(x.grantee) END || ' ' || x.privilege_type || ' grantable=' || x.is_grantable
          FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace, LATERAL aclexplode(c.relacl) x
          WHERE n.nspname = 'public' AND c.relkind IN ('r','p','v','m','S')
          UNION ALL
          SELECT 'grant-column', c.relname || '.' || a.attname || ' ' || x.privilege_type || ' to ' || CASE WHEN x.grantee = c.relowner THEN '<owner>' ELSE pg_get_userbyid(x.grantee) END
          FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid JOIN pg_namespace n ON n.oid = c.relnamespace, LATERAL aclexplode(a.attacl) x
          WHERE n.nspname = 'public' AND a.attacl IS NOT NULL
          UNION ALL
          SELECT 'grant-schema', n.nspname || ' ' || CASE WHEN x.grantee = 0 THEN 'PUBLIC' WHEN x.grantee = n.nspowner THEN '<owner>' ELSE pg_get_userbyid(x.grantee) END || ' ' || x.privilege_type
          FROM pg_namespace n, LATERAL aclexplode(n.nspacl) x WHERE n.nspname = 'public'
          UNION ALL
          SELECT 'function', pg_get_functiondef(p.oid)
          FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
          WHERE n.nspname = 'public' AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_proc'::regclass AND d.objid = p.oid AND d.deptype = 'e')
          UNION ALL
          SELECT 'grant-function', p.oid::regprocedure::text || ' ' || CASE WHEN x.grantee = 0 THEN 'PUBLIC' WHEN x.grantee = p.proowner THEN '<owner>' ELSE pg_get_userbyid(x.grantee) END || ' ' || x.privilege_type
          FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace, LATERAL aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) x
          WHERE n.nspname = 'public' AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_proc'::regclass AND d.objid = p.oid AND d.deptype = 'e')
          UNION ALL
          SELECT 'function-attrs', p.oid::regprocedure::text || ' secdef=' || p.prosecdef || ' volatile=' || p.provolatile::text || ' parallel=' || p.proparallel::text || ' strict=' || p.proisstrict
          FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
          WHERE n.nspname = 'public' AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_proc'::regclass AND d.objid = p.oid AND d.deptype = 'e')
          UNION ALL
          SELECT 'trigger', pg_get_triggerdef(t.oid) || ' enabled=' || t.tgenabled::text
          FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid JOIN pg_namespace n ON n.oid = c.relnamespace
          WHERE n.nspname = 'public' AND NOT t.tgisinternal
          UNION ALL
          SELECT 'comment', coalesce(c.relname, '?') || '.' || d.objsubid || ' ' || d.description
          FROM pg_description d JOIN pg_class c ON c.oid = d.objoid AND d.classoid = 'pg_class'::regclass JOIN pg_namespace n ON n.oid = c.relnamespace
          WHERE n.nspname = 'public'
          UNION ALL
          SELECT 'comment-function', p.oid::regprocedure::text || ' ' || d.description
          FROM pg_description d JOIN pg_proc p ON p.oid = d.objoid AND d.classoid = 'pg_proc'::regclass JOIN pg_namespace n ON n.oid = p.pronamespace
          WHERE n.nspname = 'public' AND NOT EXISTS (SELECT 1 FROM pg_depend dd WHERE dd.classid = 'pg_proc'::regclass AND dd.objid = p.oid AND dd.deptype = 'e')
          UNION ALL
          SELECT 'ts-config', c.cfgname || ' ' || m.maptokentype || ' ' || (SELECT string_agg(d.dictname, ',' ORDER BY m2.mapseqno)
                 FROM pg_ts_config_map m2 JOIN pg_ts_dict d ON d.oid = m2.mapdict WHERE m2.mapcfg = c.oid AND m2.maptokentype = m.maptokentype)
          FROM pg_ts_config c JOIN pg_namespace n ON n.oid = c.cfgnamespace JOIN (SELECT DISTINCT mapcfg, maptokentype FROM pg_ts_config_map) m ON m.mapcfg = c.oid
          WHERE n.nspname = 'public'
          UNION ALL
          SELECT 'default-acl', coalesce(defaclnamespace::regnamespace::text, '*') || ' ' || defaclobjtype::text || ' ' || defaclacl::text FROM pg_default_acl
        ) q;
        """;

    internal static async Task<IReadOnlyList<string>> ReadAsync(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        List<string> lines = [];
        NpgsqlConnection conn = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(Sql, conn);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    lines.Add(await reader.IsDBNullAsync(0).ConfigureAwait(false) ? "<null>" : reader.GetString(0));
                }
            }
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    /// <summary>Multiset difference of two ordinal-sorted lists: <c>- line</c> only in expected, <c>+ line</c> only in actual.</summary>
    internal static IReadOnlyList<string> Diff(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        List<string> result = [];
        int i = 0;
        int j = 0;
        while (i < expected.Count && j < actual.Count)
        {
            int cmp = string.CompareOrdinal(expected[i], actual[j]);
            if (cmp == 0)
            {
                i++;
                j++;
            }
            else if (cmp < 0)
            {
                result.Add("- " + expected[i]);
                i++;
            }
            else
            {
                result.Add("+ " + actual[j]);
                j++;
            }
        }

        for (; i < expected.Count; i++)
        {
            result.Add("- " + expected[i]);
        }

        for (; j < actual.Count; j++)
        {
            result.Add("+ " + actual[j]);
        }

        return result;
    }

    internal static IReadOnlyList<string> ReadGolden()
    {
        using Stream? stream = typeof(SchemaCatalogDump).Assembly.GetManifestResourceStream(GoldenResourceName);
        if (stream is null)
        {
            return [];
        }

        using StreamReader reader = new(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string text = reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    internal static string Describe(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return $"lines={lines.Count} chars={string.Join("\n", lines).Length}";
    }
}
