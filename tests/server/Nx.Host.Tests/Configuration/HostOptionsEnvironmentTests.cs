// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Polls;
using Nx.Host.Configuration;
using Xunit;

namespace Nx.Host.Tests.Configuration;

/// <summary>The tests here change the variables of the process, so nothing else may run beside them.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentSerialGroup
{
    internal const string Name = "process-environment";
}

/// <summary>
/// One row for each variable <see cref="HostOptions.FromEnvironment"/> reads. Refused values are, where the setting has a
/// range, one too small, one too large and one mistyped.
/// </summary>
[Collection(ProcessEnvironmentSerialGroup.Name)]
public sealed class HostOptionsEnvironmentTests
{
    private static readonly Setting[] s_settings =
    [
        new("NX_ENVIRONMENT", o => o.EnvironmentName, "Production", "Staging", "Staging", [], Blank: ""),
        new("NX_WS_HOST", o => o.WebSocketHost, "*", "127.0.0.1", "127.0.0.1", [], Blank: ""),
        new("NX_WS_PORT", o => o.WebSocketPort, "57300", " +057301 ", "57301", ["0", "65536", "57300a", "-1"]),
        new("NX_WS_PATH", o => o.WebSocketPath, "/ws/", "chat", "/chat/", []),
        new("NX_CERT_PATH", o => o.CertificatePath, null, "/identity/host.cert", "/identity/host.cert", [], Blank: ""),
        new("NX_MAX_CONNECTIONS", o => o.MaxConnections, "4096", "10", "10", ["0", "2147483648", "many"]),
        new("NX_POSTGRES_CONNECTION_STRING", o => o.PostgresConnectionString, null, "Host=db.invalid", "Host=db.invalid", [], Blank: ""),
        new("NX_POSTGRES_MAX_AUTO_PREPARE", o => o.PostgresDataSource.MaxAutoPrepare, "64", "0", "0", ["-1", "1025", "off"]),
        new("NX_POSTGRES_AUTO_PREPARE_MIN_USAGES", o => o.PostgresDataSource.AutoPrepareMinUsages, "5", "9", "9", ["1", "1001", "5x"]),
        new("NX_AUTO_MIGRATE", o => o.AutoMigrate, "True", " FALSE ", "False", ["no", "0", "flase"]),
        new("NX_MIGRATE_ONLY", o => o.MigrateOnly, "False", "TRUE", "True", ["yes", "1", "ture"]),
        new("NX_BOOTSTRAP_ORGANIZATION_SLUG", o => o.BootstrapOrganizationSlug, null, "acme", "acme", [], Blank: ""),
        new("NX_BOOTSTRAP_ORGANIZATION_NAME", o => o.BootstrapOrganizationName, null, "Acme", "Acme", [], Blank: ""),
        new("NX_BOOTSTRAP_OWNER_EMAIL", o => o.BootstrapOwnerEmail, null, "owner@acme.invalid", "owner@acme.invalid", [], Blank: ""),
        new("NX_BOOTSTRAP_OWNER_NAME", o => o.BootstrapOwnerDisplayName, null, "Owner", "Owner", [], Blank: ""),
        new("NX_BOOTSTRAP_OWNER_PASSWORD", o => o.BootstrapOwnerPassword, null, "invented-value", "invented-value", [], Blank: ""),
        new("NX_BOOTSTRAP_ADD_OWNER", o => o.BootstrapAddOwner, "False", "True", "True", ["1", "yes"]),
        new("NX_SIDECAR_PUBLIC_URL", o => o.SidecarPublicUrl, "http://localhost:57301", "https://files.invalid", "https://files.invalid", [], Blank: ""),
        new("NX_SIDECAR_INTERNAL_URL", o => o.SidecarInternalUrl, null, "http://sidecar.invalid", "http://sidecar.invalid", [], Blank: ""),
        new("NX_STORAGE_TICKET_SECRET", o => o.StorageTicketSecret, null, "invented-value", "invented-value", [], Blank: ""),
        new("NX_STORAGE_CEILING_GB", o => o.StorageCeilingBytes, null, " 2 ", "2147483648", ["-1", "+2", "1000000001", "2GB"]),
        new("NX_PAGE_TOKEN_KEY", o => o.PageTokenKey, null, "invented-value", "invented-value", [], Blank: ""),
        new("NX_CHANNEL_PROXY_KEY", o => o.ChannelProxyKey, null, "invented-value", "invented-value", [], Blank: ""),
        new("NX_STAFF_RECORD_KEY", o => o.StaffRecordKey, null, "invented-value", "invented-value", [], Blank: ""),
        new("NX_STORAGE_ENCRYPTED_AT_REST", o => o.StorageEncryptedAtRest, null, "true", "true", [], Blank: ""),
        new("NX_SERVER_COUNTRY", o => o.ServerCountry, null, "VN", "VN", [], Blank: ""),
        new(HostOptions.AllowedOriginsVariable, o => string.Join(',', o.WebSocketAllowedOrigins), "", "https://a.invalid", "https://a.invalid", ["https://*.invalid"]),
        new(ClientAddressOptions.TrustedProxiesVariable, o => o.ClientAddress.TrustedProxies.Count, "0", "10.0.0.1", "1", ["proxy.invalid", "0.0.0.0/0"]),
        new(ClientAddressOptions.HeaderVariable, o => o.ClientAddress.Header, "CfConnectingIp", "xrealip", "XRealIp", ["X-Real-Address"]),
        new(RetentionOptions.EnabledVariable, o => o.Retention.Enabled, "True", "false", "False", ["0", "off"]),
        new(RetentionOptions.IntervalVariable, o => o.Retention.Interval.TotalMinutes, "60", "5", "5", ["4", "1441", "1h"]),
        new(RetentionOptions.BatchSizeVariable, o => o.Retention.BatchSize, "500", "50", "50", ["49", "5001", "x"]),
        new(RetentionOptions.GraceVariable, o => o.Retention.ExpiredMessageGrace.TotalMinutes, "60", "0", "0", ["-1", "10081", "x"]),
        new(RetentionOptions.SignInDaysVariable, o => o.Retention.SignInRecordRetention.TotalDays, "365", "90", "90", ["89", "3651", "x"]),
        new(RetentionOptions.AuditDaysVariable, o => o.Retention.AuditRetention.TotalDays, "730", "90", "90", ["89", "3651", "x"]),
        new(RetentionOptions.ClearedHistoryVariable, o => o.Retention.PurgeClearedHistory, "False", "true", "True", ["1", "yes"]),
        new(DataSubjectOptions.DueDaysVariable, o => o.DataSubjects.DueDays, "15", "1", "1", ["0", "91", "x"]),
        new(DataSubjectOptions.ExportTtlDaysVariable, o => o.DataSubjects.ExportTtlDays, "7", "30", "30", ["0", "31", "x"]),
        new(DataSubjectOptions.ExportMaxBytesVariable, o => o.DataSubjects.ExportMaxBytes, "536870912", "1048576", "1048576", ["1048575", "4294967297", "1MB"]),
        new(DataSubjectOptions.PollSecondsVariable, o => o.DataSubjects.PollInterval.TotalSeconds, "10", "2", "2", ["1", "301", "x"]),
        new(ChannelFriendRequestSettings.EnabledVariable, o => o.FriendRequests.Enabled, "True", "0", "False", ["no"]),
        new(ChannelFriendRequestSettings.DailyCapVariable, o => o.FriendRequests.DailyCap, "30", "100", "100", ["0", "101", "x"]),
        new(ChannelPollSettings.ReadEnabledVariable, o => o.ChannelPolls.ReadEnabled, "True", "0", "False", ["no"]),
        new(ChannelPollSettings.ActionsEnabledVariable, o => o.ChannelPolls.ActionsEnabled, "True", "false", "False", ["no"]),
        new(ChannelFriendAnswerSettings.EnabledVariable, o => o.FriendAnswers.Enabled, "True", "false", "False", ["no"]),
        new(ResumeAdmissionSizing.OverrideVariable, o => o.ResumeMaxConcurrent, null, "12", "12", ["0", "257", "x"]),
        new(ThrottlingOptions.MaxConnectionsPerIpVariable, o => o.Throttling.MaxConnectionsPerIp, "600", "3", "3", ["0", "10001", "x"]),
        new(ThrottlingOptions.ConnectAttemptsVariable, o => o.Throttling.ConnectAttemptsPerWindow, "1500", "7", "7", ["0", "1000001", "x"]),
        new(ThrottlingOptions.RateLimitCapacityVariable, o => o.Throttling.RateLimitCapacity, "64", "7", "7", ["0", "1000001", "x"]),
        new(ThrottlingOptions.RateLimitRefillVariable, o => o.Throttling.RateLimitRefillPerSecond, "32", "7", "7", ["0", "100001", "x"]),
        new(ThrottlingOptions.RateLimitAggregateMultiplierVariable, o => o.Throttling.RateLimitAggregateMultiplier, "100", "0", "0", ["-1", "10001", "x"]),
    ];

    public static TheoryData<string> Variables => [.. s_settings.Select(s => s.Variable)];

    [Theory]
    [MemberData(nameof(Variables))]
    public void FromEnvironment_ReadsAGoodValue_DefaultsAnAbsentOne_AndRefusesAWrongOneNamingTheVariable(string variable)
    {
        Setting setting = s_settings.Single(s => s.Variable == variable);
        Dictionary<string, string?> saved = s_settings.ToDictionary(s => s.Variable, s => Environment.GetEnvironmentVariable(s.Variable), StringComparer.Ordinal);
        try
        {
            foreach (string name in saved.Keys)
            {
                Environment.SetEnvironmentVariable(name, null);
            }

            Assert.Equal(setting.Default, ReadWith(setting, null));
            Assert.Equal(setting.Default, ReadWith(setting, ""));
            Assert.Equal(setting.Blank ?? setting.Default, ReadWith(setting, "   "));
            Assert.Equal(setting.Expected, ReadWith(setting, setting.Good));

            foreach (string wrong in setting.Refused)
            {
                InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ReadWith(setting, wrong));
                Assert.Contains(variable, error.Message, StringComparison.Ordinal);

                // A short value can be part of the stated range; only a longer one proves that the message repeats none.
                if (wrong.Length > 4)
                {
                    Assert.DoesNotContain(wrong, error.Message, StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            foreach ((string name, string? value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    private static string? ReadWith(Setting setting, string? raw)
    {
        Environment.SetEnvironmentVariable(setting.Variable, raw);
        object? value = setting.Read(HostOptions.FromEnvironment());
        return value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private sealed record Setting(
        string Variable,
        Func<HostOptions, object?> Read,
        string? Default,
        string Good,
        string Expected,
        string[] Refused,
        string? Blank = null);
}
