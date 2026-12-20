// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Every client path that turns a message body into display text goes through
/// <c>MessageBodyDisplay</c>; every other raw <c>.Body</c> read is an explicit, justified allow-list entry.
/// </summary>
public sealed partial class MessageBodyDisplayGuardTests
{
    private const string MapperFile = "ui/Nx.UI.Core/Text/MessageBodyDisplay.cs";

    private static readonly string[] s_roots = ["ui/Nx.UI.ViewModels", "ui/Nx.UI.Showcase", "app/Nx.Shell/Services"];

    private static readonly (string File, string Substring, string Reason)[] s_allowList =
    [
        ("ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs", "sourceMessage.Body ?? string.Empty", "forward caption stays raw"),
        ("ui/Nx.UI.ViewModels/Workspace/MessageActionsViewModel.cs", "this.EditDraft = message.Body;", "edit draft stays raw"),
        ("ui/Nx.UI.ViewModels/Workspace/RoomSharedMediaViewModel.cs", "string.IsNullOrWhiteSpace(m.Body)", "URL scan reads the raw body"),
        ("ui/Nx.UI.ViewModels/Workspace/RoomSharedMediaViewModel.cs", "UrlPattern().Matches(m.Body)", "URL scan reads the raw body"),
        ("ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs", "                    msg.Body,\n", "system-event bubble (internal system events only)"),
        ("ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs", "string.IsNullOrEmpty(msg.Body)", "empty-body check; placeholder skips tokenizing first"),
        ("ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs", "string capturedBody = msg.Body;", "copy command payload stays raw (placeholder gets no copy command)"),
        ("ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs", "string.IsNullOrWhiteSpace(msg.Body)", "copy-command presence check"),
        ("ui/Nx.UI.ViewModels/Timeline/MentionSpanResolver.cs", "string body = msg.Body;", "mention tokenizer input (never reached for placeholders)"),
        ("ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs", "this.Body = body;", "already-mapped body parameter"),
        ("ui/Nx.UI.ViewModels/Workspace/MessageDetailsModalViewModel.cs", "this.Body = message.IsRecalled", "MessageDetails.Body property assignment; value comes from the mapper"),
        ("ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs", "PinnedMessagePreview = isPinned ? list[i].Body : null", "design-time pin preview, seed data never holds tokens"),
        ("ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs", "VietnameseTextFolder.ContainsFolded(msg.Body, query)", "design-time search filter"),
        ("app/Nx.Shell/Services/OmnichannelModelMapper.cs", "Body = m.IsRecalled ? string.Empty : m.Body,", "wire-to-model mapping keeps the raw body"),
        ("app/Nx.Shell/Services/WorkspaceModelMapper.cs", "Body = s.IsRecalled ? string.Empty : s.Body,", "wire-to-model mapping keeps the raw body"),
        ("app/Nx.Shell/Services/QuickReplySessionService.cs", "saved.Body, true)", "quick-reply template body"),
        ("app/Nx.Shell/Services/QuickReplySessionService.cs", "s.Body, isMine)", "quick-reply template body"),
    ];

    [GeneratedRegex(@"void OnWorkspaceIncomingMessage\(([^)]*)\)")]
    private static partial Regex IncomingSignature();

    private static readonly (string File, string Substring, string Reason)[] s_pinnedAllowList =
    [
        ("ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs", "PinnedMessagePreview = pinnedBody", "value already mapped where pinnedBody is read"),
        ("ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs", "PinnedMessagePreview = null", "clears the preview"),
        ("ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs", "IsNullOrWhiteSpace(room.PinnedMessagePreview)", "presence check only, no text is displayed"),
        ("ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs", "PinnedMessagePreview = isPinned ? list[i].Body : null", "design-time twin, seed data never holds tokens"),
        ("ui/Nx.UI.Showcase/ShowcaseSeedCatalog.cs", "PinnedMessagePreview = \"", "design-time seed literal"),
        ("app/Nx.Shell/Services/WorkspaceModelMapper.cs", "PinnedMessagePreview = string.IsNullOrEmpty(s.PinnedMessagePreview)", "wire-to-model mapping keeps the raw snapshot value"),
    ];

    [GeneratedRegex(@"\.Body\b")]
    private static partial Regex BodyRead();

    [Fact]
    public void EveryBodyRead_GoesThroughTheMapper_OrIsAllowListed()
    {
        List<string> offenders = [];
        foreach ((string rel, string[] lines) in SourceFiles())
        {
            for (int i = 0; i < lines.Length; i++)
            {
                if (IsUnmappedBodyRead(rel, lines, i))
                {
                    offenders.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Unmapped `.Body` reads (use MessageBodyDisplay.Resolve or allow-list):\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void EveryPinnedPreviewRead_GoesThroughTheMapper_OrIsAllowListed()
    {
        List<string> offenders = [];
        foreach ((string rel, string[] lines) in SourceFiles())
        {
            for (int i = 0; i < lines.Length; i++)
            {
                if (IsUnmappedPinnedRead(rel, lines[i]))
                {
                    offenders.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Unmapped `PinnedMessagePreview` reads:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void PinnedScanner_FlagsARawPreviewAssignment()
    {
        Assert.True(IsUnmappedPinnedRead("ui/Nx.UI.ViewModels/Synthetic.cs", "this.PinnedBannerText = room.PinnedMessagePreview ?? string.Empty;"));
        Assert.False(IsUnmappedPinnedRead("ui/Nx.UI.ViewModels/Synthetic.cs", "this.PinnedBannerText = MessageBodyDisplay.Resolve(room.PinnedMessagePreview, k, loc);"));
    }

    [Fact]
    public void PinnedAllowList_EntriesAreLive()
    {
        foreach ((string file, string substring, string reason) in s_pinnedAllowList)
        {
            string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, file));
            Assert.True(text.Contains(substring, StringComparison.Ordinal), $"Stale pinned allow-list entry in {file}: '{substring}' ({reason})");
        }
    }

    [Fact]
    public void AllowList_EntriesAreLive()
    {
        foreach ((string file, string substring, string reason) in s_allowList)
        {
            string full = Path.Combine(RepositoryLayout.Root, file);
            Assert.True(File.Exists(full), $"Allow-list file missing: {file} ({reason})");
            string text = File.ReadAllText(full).Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.True(text.Contains(substring, StringComparison.Ordinal), $"Stale allow-list entry in {file}: '{substring}' ({reason})");
        }
    }

    [Fact]
    public void Scanner_FlagsAnUnmappedBodyRead()
    {
        Assert.True(IsUnmappedBodyRead("ui/Nx.UI.ViewModels/Synthetic.cs", ["string s = msg.Body;"], 0));
        Assert.False(IsUnmappedBodyRead("ui/Nx.UI.ViewModels/Synthetic.cs", ["string s = MessageBodyDisplay.Resolve(msg.Body, kind, loc);"], 0));
    }

    [Fact]
    public void RawTokens_AppearOnlyInTheMapper()
    {
        string[] tokens = ["\"[call.missed]\"", "\"[call.answered]\"", "\"[unsupported]\""];
        List<string> offenders = [];
        foreach (string root in new[] { "ui", "app" })
        {
            foreach (string file in EnumerateCs(root))
            {
                string rel = RepositoryLayout.Relative(file);
                if (rel == MapperFile)
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                offenders.AddRange(tokens.Where(t => text.Contains(t, StringComparison.Ordinal)).Select(t => $"{rel}: {t}"));
            }
        }

        Assert.Empty(offenders);
        string mapper = File.ReadAllText(Path.Combine(RepositoryLayout.Root, MapperFile));
        Assert.All(tokens, t => Assert.Contains(t, mapper, StringComparison.Ordinal));
    }

    [Fact]
    public void ToastAndPushPaths_TakeNoBody()
    {
        string workspace = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs"));
        Assert.Contains("Action<Guid, string, string>? _onIncomingNotificationCandidate", workspace, StringComparison.Ordinal);

        string shell = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs"));
        Match match = IncomingSignature().Match(shell);
        Assert.True(match.Success);
        Assert.Equal("string scopeKey, Guid roomId, string roomTitle, string senderName", match.Groups[1].Value);
    }

    [Theory]
    [InlineData("ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs")]
    [InlineData("ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs")]
    [InlineData("ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs")]
    [InlineData("ui/Nx.UI.ViewModels/Workspace/ShareMessageModalViewModel.cs")]
    [InlineData("ui/Nx.UI.ViewModels/Workspace/MessageDetailsModalViewModel.cs")]
    [InlineData("ui/Nx.UI.ViewModels/Workspace/SidebarMessageSearchViewModel.cs")]
    [InlineData("ui/Nx.UI.ViewModels/Workspace/RoomInChatSearchViewModel.cs")]
    public void DisplaySites_CallTheMapper(string file)
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, file));
        Assert.Contains("MessageBodyDisplay.Resolve(", text, StringComparison.Ordinal);
    }

    private static bool IsUnmappedPinnedRead(string rel, string line)
        => line.Contains("PinnedMessagePreview", StringComparison.Ordinal)
            && !line.Contains("MessageBodyDisplay.", StringComparison.Ordinal)
            && !s_pinnedAllowList.Any(e => e.File == rel && line.Contains(e.Substring, StringComparison.Ordinal));

    private static bool IsUnmappedBodyRead(string rel, string[] lines, int index)
    {
        string line = lines[index];
        if (!BodyRead().IsMatch(line) || line.Contains("MessageBodyDisplay.", StringComparison.Ordinal))
        {
            return false;
        }

        string trimmedLine = line + "\n";
        return !s_allowList.Any(e => e.File == rel && (line.Contains(e.Substring.TrimEnd('\n'), StringComparison.Ordinal) || trimmedLine.Contains(e.Substring, StringComparison.Ordinal)));
    }

    private static IEnumerable<(string Rel, string[] Lines)> SourceFiles()
    {
        foreach (string root in s_roots)
        {
            foreach (string file in EnumerateCs(root))
            {
                yield return (RepositoryLayout.Relative(file), File.ReadAllLines(file));
            }
        }
    }

    private static IEnumerable<string> EnumerateCs(string root)
        => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, root), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}
