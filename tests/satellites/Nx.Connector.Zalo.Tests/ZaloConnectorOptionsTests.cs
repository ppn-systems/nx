// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Connector.Zalo.Configuration;
using Nx.Connector.Zalo.Media;
using Xunit;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloConnectorOptionsTests
{
    private const string Variable = "NX_ZALO_CALL_TIMEOUT_SECONDS";

    internal static Func<string, string?> Env(string? callTimeout = null, string? logContentShapes = null, string? markerSync = null)
    {
        Dictionary<string, string> values = new()
        {
            [ZaloConnectorOptions.PostgresVariable] = "Host=localhost",
            [ZaloConnectorOptions.SecretKeyVariable] = Convert.ToBase64String(new byte[32]),
        };
        if (callTimeout is not null)
        {
            values[Variable] = callTimeout;
        }

        if (logContentShapes is not null)
        {
            values[ZaloConnectorOptions.LogContentShapesVariable] = logContentShapes;
        }

        if (markerSync is not null)
        {
            values[ZaloConnectorOptions.ConversationMarkerSyncVariable] = markerSync;
        }

        return name => values.GetValueOrDefault(name);
    }

    private static Func<string, string?> With(string variable, string? value)
        => name => name == variable ? value : Env()(name);

    private static bool Switch(ZaloConnectorOptions options, string variable)
        => variable == ZaloConnectorOptions.HistoryLoadVariable ? options.HistoryLoadEnabled : options.ConversationMarkerSyncEnabled;

    [Theory]
    [InlineData(ZaloConnectorOptions.ConversationMarkerSyncVariable, null)]
    [InlineData(ZaloConnectorOptions.ConversationMarkerSyncVariable, "")]
    [InlineData(ZaloConnectorOptions.ConversationMarkerSyncVariable, "  ")]
    [InlineData(ZaloConnectorOptions.ConversationMarkerSyncVariable, "1")]
    [InlineData(ZaloConnectorOptions.ConversationMarkerSyncVariable, "TRUE")]
    [InlineData(ZaloConnectorOptions.HistoryLoadVariable, null)]
    [InlineData(ZaloConnectorOptions.HistoryLoadVariable, "")]
    [InlineData(ZaloConnectorOptions.HistoryLoadVariable, "  ")]
    [InlineData(ZaloConnectorOptions.HistoryLoadVariable, "1")]
    [InlineData(ZaloConnectorOptions.HistoryLoadVariable, "true")]
    public void FeatureSwitch_UnsetEmptyOrTrue_IsOn(string variable, string? value)
        => Assert.True(Switch(ZaloConnectorOptions.Load(With(variable, value)), variable));

    [Theory]
    [InlineData(ZaloConnectorOptions.ConversationMarkerSyncVariable, "0")]
    [InlineData(ZaloConnectorOptions.ConversationMarkerSyncVariable, "false")]
    [InlineData(ZaloConnectorOptions.HistoryLoadVariable, "0")]
    [InlineData(ZaloConnectorOptions.HistoryLoadVariable, "FALSE")]
    public void FeatureSwitch_ZeroOrFalse_IsOff(string variable, string value)
        => Assert.False(Switch(ZaloConnectorOptions.Load(With(variable, value)), variable));

    [Theory]
    [InlineData(ZaloConnectorOptions.ConversationMarkerSyncVariable)]
    [InlineData(ZaloConnectorOptions.HistoryLoadVariable)]
    public void FeatureSwitch_InvalidText_IsRefused_NamingTheVariableOnly(string variable)
    {
        ConnectorConfigurationException ex = Assert.Throws<ConnectorConfigurationException>(() => ZaloConnectorOptions.Load(With(variable, "yes")));

        Assert.Equal($"Environment variable {variable} must be true, false, 1 or 0.", ex.Message);
    }

    [Fact]
    public void NewOptions_WithoutAnyVariable_HaveBothFeaturesOn()
    {
        ZaloConnectorOptions options = new() { ConnectionString = "Host=localhost", SecretKey = new byte[32] };

        Assert.True(options.HistoryLoadEnabled);
        Assert.True(options.ConversationMarkerSyncEnabled);
    }

    [Fact]
    public void Load_ComposeSwitchNames_TurnBothFeaturesOff()
    {
        static string? Lookup(string name) => name is "NX_ZALO_HISTORY_LOAD" or "NX_ZALO_CONVERSATION_MARKER_SYNC" ? "0" : Env()(name);

        ZaloConnectorOptions options = ZaloConnectorOptions.Load(Lookup);

        Assert.False(options.HistoryLoadEnabled);
        Assert.False(options.ConversationMarkerSyncEnabled);
    }

    [Fact]
    public void LogContentShapes_DefaultsOff()
        => Assert.False(ZaloConnectorOptions.Load(Env()).LogContentShapes);

    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("0", false)]
    [InlineData("yes", false)]
    [InlineData("", false)]
    public void LogContentShapes_ParsesTheFlag(string value, bool expected)
        => Assert.Equal(expected, ZaloConnectorOptions.Load(Env(logContentShapes: value)).LogContentShapes);

    [Fact]
    public void CallTimeout_DefaultsTo30Seconds()
        => Assert.Equal(TimeSpan.FromSeconds(30), ZaloConnectorOptions.Load(Env()).CallTimeout);

    [Fact]
    public void CallTimeout_ReadsNxZaloCallTimeoutSeconds()
        => Assert.Equal(TimeSpan.FromSeconds(12), ZaloConnectorOptions.Load(Env("12")).CallTimeout);

    [Theory]
    [InlineData("0")]
    [InlineData("abc")]
    public void CallTimeout_ZeroOrNonNumeric_ThrowsNamingTheVariable(string value)
    {
        ConnectorConfigurationException ex = Assert.Throws<ConnectorConfigurationException>(() => ZaloConnectorOptions.Load(Env(value)));

        Assert.Contains(Variable, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, ex.Message.Replace(Variable, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void CallTimeout_Above40Seconds_ThrowsNamingTheVariable()
    {
        ConnectorConfigurationException ex = Assert.Throws<ConnectorConfigurationException>(() => ZaloConnectorOptions.Load(Env("41")));

        Assert.Contains(Variable, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("41", ex.Message, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromSeconds(40), ZaloConnectorOptions.Load(Env("40")).CallTimeout);
    }

    private static Func<string, string?> SweepEnv(string value)
        => name => name == "NX_ZALO_SWEEP_SECONDS" ? value : Env()(name);

    [Fact]
    public void SweepInterval_Unset_Is30Seconds()
        => Assert.Equal(TimeSpan.FromSeconds(30), ZaloConnectorOptions.Load(Env()).SweepInterval);

    [Theory]
    [InlineData("1", 1)]
    [InlineData("120", 120)]
    public void SweepInterval_AtALimit_IsAccepted(string value, int seconds)
        => Assert.Equal(TimeSpan.FromSeconds(seconds), ZaloConnectorOptions.Load(SweepEnv(value)).SweepInterval);

    [Theory]
    [InlineData("0")]
    [InlineData("121")]
    [InlineData("-1")]
    [InlineData("abc")]
    public void SweepInterval_OutsideTheRange_ThrowsNamingTheVariableAndBothLimits(string value)
    {
        ConnectorConfigurationException ex = Assert.Throws<ConnectorConfigurationException>(() => ZaloConnectorOptions.Load(SweepEnv(value)));

        Assert.Equal("Environment variable NX_ZALO_SWEEP_SECONDS must be an integer between 1 and 120.", ex.Message);
    }

    private static ZaloMediaOptions Media(string? maxBytes = null)
        => ZaloMediaOptions.Load(name => name switch
        {
            "NX_S3_BUCKET" => "bucket",
            "NX_S3_ACCESS_KEY" => "access",
            "NX_S3_SECRET_KEY" => "secret",
            "NX_ZALO_MEDIA_MAX_BYTES" => maxBytes,
            _ => null,
        })!;

    [Fact]
    public void MediaOptions_MaxBytesAbove50MiB_Throws()
    {
        ConnectorConfigurationException ex = Assert.Throws<ConnectorConfigurationException>(() => Media("52428801"));

        Assert.Equal("NX_ZALO_MEDIA_MAX_BYTES must be at most 52428800.", ex.Message);
        Assert.Equal(52428800, Media("52428800").MaxBytes);
    }

    [Fact]
    public void MediaOptions_Defaults_ImageCap25MiB_VideoCap50MiB_Ceiling50MiB()
    {
        ZaloMediaOptions options = Media();

        Assert.Equal(26214400, options.MaxBytes);
        Assert.Equal(52428800, ZaloMediaOptions.VideoMaxBytes);
        Assert.Equal(26214400, ZaloMediaOptions.OutboundDocumentMaxBytes);
        Assert.Equal(52428800, options.DownloadCeilingBytes);
    }

    [Fact]
    public void MediaOptions_MaxBytes30MiB_CeilingStill50MiB()
    {
        ZaloMediaOptions options = Media((30 * 1024 * 1024).ToString(System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(30 * 1024 * 1024, options.MaxBytes);
        Assert.Equal(52428800, options.DownloadCeilingBytes);
    }
}
