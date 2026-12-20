// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the single Zalo inbound content classifier and its privacy rules.</summary>
public sealed class ZaloInboundClassifierStructureTests
{
    private const string Root = "satellites/Nx.Connector.Zalo/";

    [Fact]
    public void Mapper_AsksTheClassifier_AndNeverPassesRawContent()
    {
        string text = Read(Root + "Inbound/ZaloInboundMapper.cs");

        Assert.Contains("ZaloContentClassifier.Classify(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Content as string", text, StringComparison.Ordinal);
        Assert.DoesNotContain("history.Content,", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ILogger")]
    [InlineData("Task")]
    [InlineData("Nx.Abstractions")]
    [InlineData("Nx.Infrastructure")]
    [InlineData("GetRawText")]
    [InlineData("ToJsonString")]
    [InlineData("RawJson")]
    public void Classifier_IsPureAndNeverTouchesRawJson(string forbidden)
        => Assert.DoesNotContain(forbidden, Read(Root + "Inbound/ZaloContentClassifier.cs"), StringComparison.Ordinal);

    [Theory]
    [InlineData("GetString")]
    [InlineData("GetValue<")]
    [InlineData("GetRawText")]
    [InlineData("ToJsonString")]
    [InlineData("ToString()")]
    [InlineData("RawJson")]
    public void ShapeLog_NeverReadsValues(string forbidden)
        => Assert.DoesNotContain(forbidden, Read(Root + "Inbound/ZaloContentShapeLog.cs"), StringComparison.Ordinal);

    [Fact]
    public void ShapeLog_FiltersNamesThroughSafeToken()
        => Assert.Contains("SafeToken(", Read(Root + "Inbound/ZaloContentShapeLog.cs"), StringComparison.Ordinal);

    [Theory]
    [InlineData("recommened")]
    [InlineData("chat.recommended")]
    public void CallAndLinkCardDecision_LivesInOneFile(string literal)
    {
        string[] owners = Directory
            .EnumerateFiles(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Zalo"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains(literal, StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray()!;

        Assert.Equal(["ZaloContentClassifier.cs"], owners);
    }

    [Fact]
    public void LogContentShapes_DefaultsOff()
    {
        string text = Read(Root + "Configuration/ZaloConnectorOptions.cs");

        Assert.Contains("public bool LogContentShapes { get; init; }", text, StringComparison.Ordinal);
        Assert.DoesNotContain("LogContentShapes { get; init; } = true", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Program_WiresTheContentShapeFlagIntoTheMapper()
    {
        string text = Read(Root + "Program.cs");
        const string flag = "new ZaloContentShapeLog(logger, options.LogContentShapes)";

        Assert.Contains(flag, text, StringComparison.Ordinal);
        Assert.DoesNotContain("new ZaloContentShapeLog(logger, true)", text, StringComparison.Ordinal);
        string line = text.Split('\n').Single(static l => l.Contains("new(inboundEvents, logger, rehoster, avatars,", StringComparison.Ordinal));
        Assert.Contains(flag, line, StringComparison.Ordinal);
    }

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));
}
