// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Nx.Infrastructure.Migrations;
using Xunit;

namespace Nx.Application.Tests;

public sealed class BaselineSchemaMigrationTests
{
    private const string BaselineResourceName = "Nx.Infrastructure.Migrations.Scripts.0001_initial_schema.sql";

    private static readonly string[] s_allTables =
    [
        "organization",
        "member",
        "organization_role",
        "member_role",
        "device_session",
        "device_session_token_lookup",
        "audit_log",
        "room",
        "room_member",
        "message",
        "message_mention",
        "notification_outbox",
        "conversation_label",
        "conversation_room_label",
        "storage_object",
        "room_board_item",
        "friendship",
        "friend_request",
        "room_invitation",
    ];

    private static readonly string[] s_tenantTables =
    [
        "member",
        "organization_role",
        "member_role",
        "device_session",
        "audit_log",
        "room",
        "room_member",
        "message",
        "message_mention",
        "notification_outbox",
        "conversation_label",
        "conversation_room_label",
        "storage_object",
        "room_board_item",
        "friendship",
        "friend_request",
        "room_invitation",
    ];

    [Fact]
    public void EmbeddedMigrations_ContainSingleConsolidatedBaselineSchemaWithForcedRls()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        string[] sqlResources =
        [
            .. infrastructureAssembly.GetManifestResourceNames()
                .Where(static name => name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static name => name, StringComparer.Ordinal),
        ];

        string singleResource = Assert.Single(sqlResources);
        Assert.Equal(BaselineResourceName, singleResource);

        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(BaselineResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        Assert.DoesNotContain("ADD COLUMN", sql, StringComparison.OrdinalIgnoreCase);

        foreach (string table in s_allTables)
        {
            Assert.Contains($"CREATE TABLE IF NOT EXISTS {table} (", sql, StringComparison.Ordinal);
        }

        foreach (string tenantTable in s_tenantTables)
        {
            Assert.Contains($"ALTER TABLE {tenantTable} FORCE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
        }
    }
}
