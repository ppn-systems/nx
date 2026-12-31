// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Resources;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Xunit;
using Nx.UI.Tests.Fixtures;

namespace Nx.UI.Tests.Text;

public sealed partial class LocalizationResxTests
{
    [Fact]
    public void StringsResx_VietnameseAndEnglish_HaveExactKeyAndPlaceholderParity()
    {
        ResourceManager rm = new("Nx.UI.Core.Resources.Strings", typeof(LocalizationService).Assembly);
        ResourceSet? viSet = rm.GetResourceSet(CultureInfo.GetCultureInfo("vi-VN"), createIfNotExists: true, tryParents: true);
        ResourceSet? enSet = rm.GetResourceSet(CultureInfo.GetCultureInfo("en"), createIfNotExists: true, tryParents: false);

        Assert.NotNull(viSet);
        Assert.NotNull(enSet);

        Dictionary<string, string> viEntries = ReadEntries(viSet);
        Dictionary<string, string> enEntries = ReadEntries(enSet);

        Assert.NotEmpty(viEntries);
        Assert.Equal(
            new HashSet<string>(viEntries.Keys, StringComparer.Ordinal),
            new HashSet<string>(enEntries.Keys, StringComparer.Ordinal));

        foreach (KeyValuePair<string, string> kv in viEntries)
        {
            Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"vi-VN resource '{kv.Key}' is empty.");
            string enVal = enEntries[kv.Key];
            Assert.False(string.IsNullOrWhiteSpace(enVal), $"en-US resource '{kv.Key}' is empty.");

            HashSet<string> viPlaceholders = ExtractPlaceholders(kv.Value);
            HashSet<string> enPlaceholders = ExtractPlaceholders(enVal);
            Assert.Equal(viPlaceholders, enPlaceholders);
        }
    }

    // The parity test cannot see a key that is missing from both files: the key itself is then shown.
    [Theory]
    [InlineData("MentionLimitExceededFormat", 1)]
    [InlineData("RateLimitedNotice", 0)]
    [InlineData("ErrorSignInRateLimitedMessage", 0)]
    [InlineData("ErrorSignInServerBusyMessage", 0)]
    [InlineData("ErrorSignInUpdateRequiredMessage", 0)]
    [InlineData("ErrorSignInFailedMessage", 0)]
    [InlineData("ErrorDeviceStorageMessage", 0)]
    [InlineData("ErrorDeviceStorageTitle", 0)]
    public void Key_HasItsOwnTextInBothLanguages(string key, int placeholders)
    {
        LocalizationService loc = new();
        string vietnamese = loc.Get(key);
        loc.Locale = AppLocale.English;
        string english = loc.Get(key);

        Assert.NotEqual(key, vietnamese);
        Assert.NotEqual(key, english);
        Assert.NotEqual(vietnamese, english);
        Assert.Equal(placeholders, ExtractPlaceholders(vietnamese).Count);
        Assert.Equal(placeholders, ExtractPlaceholders(english).Count);
    }

    [Fact]
    public void LocalizationService_SetLocale_RaisesPropertyChangedAndSwitchesStrings()
    {
        LocalizationService loc = new();
        List<string?> changedProps = [];
        loc.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        string viTitle = loc.HeroTitle;
        loc.Locale = AppLocale.English;
        string enTitle = loc.HeroTitle;

        Assert.NotEqual(viTitle, enTitle);
        Assert.Contains(string.Empty, changedProps);
        Assert.Equal(AppLocale.English, loc.Locale);
    }

    [Fact]
    public void NoAxamlViews_ContainHardcodedVietnameseText()
    {
        string repoRoot = RepositoryFolder.Root;
        string componentsDir = Path.Combine(repoRoot, "ui", "Nx.UI.Components");
        List<string> violations = [];

        foreach (string file in Directory.EnumerateFiles(componentsDir, "*.axaml", SearchOption.AllDirectories))
        {
            string normalized = file.Replace('\\', '/');
            if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string content = XmlCommentRegex().Replace(File.ReadAllText(file), string.Empty);
            if (VietnameseDiacriticRegex().IsMatch(content))
            {
                violations.Add(Path.GetRelativePath(repoRoot, file).Replace('\\', '/'));
            }
        }

        Assert.True(
            violations.Count == 0,
            $"AXAML files must bind to .resx-backed properties instead of hardcoded Vietnamese text:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void NoViewModelsComponentsOrShell_ContainHardcodedVietnameseStrings()
    {
        string repoRoot = RepositoryFolder.Root;
        string[] targetDirs =
        [
            Path.Combine(repoRoot, "ui", "Nx.UI.ViewModels"),
            Path.Combine(repoRoot, "ui", "Nx.UI.Components"),
            Path.Combine(repoRoot, "ui", "Nx.UI.Core", "Text"),
            Path.Combine(repoRoot, "ui", "Nx.UI.Core", "Localization"),
            Path.Combine(repoRoot, "app", "Nx.Shell"),
        ];

        List<string> violations = [];
        foreach (string dir in targetDirs)
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || normalized.EndsWith("/VietnameseTextFolder.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                if (VietnameseDiacriticRegex().IsMatch(File.ReadAllText(file)))
                {
                    violations.Add(Path.GetRelativePath(repoRoot, file).Replace('\\', '/'));
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"UI C# files must read localized text from .resx instead of hardcoded Vietnamese strings:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public async System.Threading.Tasks.Task NoUserFacingStringsOrShowcaseData_ContainTechnicalJargon()
    {
        string[] bannedTerms =
        [
            "Nalix",
            "WebSocket",
            "wss://",
            "ws://",
            "X25519",
            "TOFU",
            "Known Hosts",
            "MitM",
            "Slug",
            "PostgreSQL",
            "Postgres",
            "Native AOT",
            "Testcontainers",
            "Avalonia",
            "SyncRoom",
            "fan-out",
            "0002_chat_core",
            "nx_runtime",
            "Entra",
            "mã hóa đầu cuối",
            "encrypted Nalix",
        ];

        ResourceManager rm = new("Nx.UI.Core.Resources.Strings", typeof(LocalizationService).Assembly);
        ResourceSet? viSet = rm.GetResourceSet(CultureInfo.GetCultureInfo("vi-VN"), createIfNotExists: true, tryParents: true);
        ResourceSet? enSet = rm.GetResourceSet(CultureInfo.GetCultureInfo("en"), createIfNotExists: true, tryParents: false);
        Assert.NotNull(viSet);
        Assert.NotNull(enSet);

        List<string> violations = [];
        CheckResourceDictionary("Strings.resx", ReadEntries(viSet), bannedTerms, violations);
        CheckResourceDictionary("Strings.en.resx", ReadEntries(enSet), bannedTerms, violations);

        ShowcaseWorkspaceSession showcase = new();
        await using (showcase.ConfigureAwait(true))
        {
            IReadOnlyList<ConversationRoomItem> rooms = await showcase.LoadRoomsAsync().ConfigureAwait(true);
            foreach (ConversationRoomItem room in rooms)
            {
                CheckText($"Room[{room.Title}].Title", room.Title, bannedTerms, violations);
                CheckText($"Room[{room.Title}].Topic", room.Topic, bannedTerms, violations);
                CheckText($"Room[{room.Title}].LastMessagePreview", room.LastMessagePreview, bannedTerms, violations);
                CheckText($"Room[{room.Title}].PinnedMessagePreview", room.PinnedMessagePreview, bannedTerms, violations);

                IReadOnlyList<ChatMessageItem> messages = await showcase.LoadMessagesAsync(room.RoomId).ConfigureAwait(true);
                foreach (ChatMessageItem msg in messages)
                {
                    CheckText($"Room[{room.Title}].Msg[{msg.RoomSeq}]", msg.Body, bannedTerms, violations);
                    CheckText($"Room[{room.Title}].Msg[{msg.RoomSeq}].AttachmentTitle", msg.Attachment?.PreviewTitle, bannedTerms, violations);
                    CheckText($"Room[{room.Title}].Msg[{msg.RoomSeq}].AttachmentSummary", msg.Attachment?.PreviewSummary, bannedTerms, violations);
                }
            }

            IReadOnlyList<QuickReplyTemplate> quickReplies = (await showcase.LoadQuickRepliesAsync().ConfigureAwait(true)).Templates;
            foreach (QuickReplyTemplate qr in quickReplies)
            {
                CheckText($"QuickReply[{qr.Shortcut}].Title", qr.Title, bannedTerms, violations);
                CheckText($"QuickReply[{qr.Shortcut}].Content", qr.Content, bannedTerms, violations);
            }
        }

        Assert.True(
            violations.Count == 0,
            $"User-facing strings and showcase content must not contain technical jargon:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static void CheckText(string label, string? value, string[] bannedTerms, List<string> violations)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        for (int i = 0; i < bannedTerms.Length; i++)
        {
            string term = bannedTerms[i];
            if (value.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"{label} contains '{term}': {value}");
            }
        }
    }

    private static void CheckResourceDictionary(
        string fileName,
        Dictionary<string, string> entries,
        string[] bannedTerms,
        List<string> violations)
    {
        foreach (KeyValuePair<string, string> kv in entries)
        {
            for (int i = 0; i < bannedTerms.Length; i++)
            {
                string term = bannedTerms[i];
                if (kv.Value.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add($"{fileName}[{kv.Key}] contains '{term}': {kv.Value}");
                }
            }
        }
    }

    private static Dictionary<string, string> ReadEntries(ResourceSet set)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in set)
        {
            if (entry.Key is string key && entry.Value is string val)
            {
                result[key] = val;
            }
        }

        return result;
    }

    private static HashSet<string> ExtractPlaceholders(string text)
    {
        HashSet<string> placeholders = new(StringComparer.Ordinal);
        foreach (Match match in PlaceholderRegex().Matches(text))
        {
            _ = placeholders.Add(match.Value);
        }

        return placeholders;
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlCommentRegex();

    [GeneratedRegex(@"[àáảãạăắằẳẵặâấầẩẫậèéẻẽẹêếềểễệìíỉĩịòóỏõọôốồổỗộơớờởỡợùúủũụưứừửữựỳýỷỹỵđÀÁẢÃẠĂẮẰẲẴẶÂẤẦẨẪẬÈÉẺẼẸÊẾỀỂỄỆÌÍỈĨỊÒÓỎÕỌÔỐỒỔỖỘƠỚỜỞỠỢÙÚỦŨỤƯỨỪỬỮỰỲÝỶỸỴĐ]")]
    private static partial Regex VietnameseDiacriticRegex();
}
