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
/// Caps the size of the <c>SocketWorkspaceSession</c> facade partials so extracted concerns cannot grow back, and
/// keeps the extracted collaborators small and free of back-references to the facade. File-based on purpose: the
/// architecture project does not reference <c>Nx.Shell</c>.
/// </summary>
public sealed partial class SocketWorkspaceSessionStructureTests
{
    // Measured after prompt 85 (lines counted as '\n'); lower these when you extract more, never raise them.
    private static readonly Dictionary<string, int> s_partialLines = new(StringComparer.Ordinal)
    {
        ["SocketWorkspaceSession.cs"] = 309,
        ["SocketWorkspaceSession.ChannelContacts.cs"] = 24,
        ["SocketWorkspaceSession.ChannelGuards.cs"] = 26,
        ["SocketWorkspaceSession.Connection.cs"] = 81,
        ["SocketWorkspaceSession.Contacts.cs"] = 56,
        ["SocketWorkspaceSession.LocalCache.cs"] = 85,
        ["SocketWorkspaceSession.Management.cs"] = 188,
        ["SocketWorkspaceSession.MessageActions.cs"] = 22,
        ["SocketWorkspaceSession.Omnichannel.cs"] = 86,
        ["SocketWorkspaceSession.QuickReplies.cs"] = 42,
        ["SocketWorkspaceSession.Tags.cs"] = 39,
    };

    // Measured line counts; keys use '/' for sub-folders of the services folder.
    private static readonly Dictionary<string, int> s_collaboratorLines = new(StringComparer.Ordinal)
    {
        ["QuickReplySessionService.cs"] = 270,
        ["OverseeSessionService.cs"] = 134,
        ["ContactSessionService.cs"] = 107,
        ["ProfileSessionService.cs"] = 105,
        ["RoomManagementSessionService.cs"] = 217,
        ["AttachmentSessionService.cs"] = 182,
        ["MessageSearchSessionService.cs"] = 98,
        ["SocketCallGuard.cs"] = 38,
        ["Abstractions/IWorkspaceSessionState.cs"] = 22,
        ["ChannelRoomStore.cs"] = 113,
        ["TagSessionService.cs"] = 278,
        ["ChannelContactSessionService.cs"] = 111,
        ["ChannelContactMergeService.cs"] = 40,
        ["ChannelReactionSessionService.cs"] = 117,
        ["ChannelAccountRegistry.cs"] = 122,
        ["MemberDirectoryService.cs"] = 118,
        ["OmnichannelColorMapper.cs"] = 52,
        ["MessageActionSessionService.cs"] = 29,
        ["ChatReactionSessionService.cs"] = 124,
        ["ReactionSessionService.cs"] = 34,
        ["RoomListPushService.cs"] = 161,
        ["RoomCacheEviction.cs"] = 54,
        ["RoomSyncSessionService.cs"] = 210,
        ["ChatMessageSendService.cs"] = 144,
        ["ConversationLabelSessionService.cs"] = 69,
        ["OmnichannelRoomSessionService.cs"] = 223,
        ["OmnichannelPushMapper.cs"] = 72,
    };

    private static readonly string[] s_forbiddenInCollaborators =
    [
        "SocketWorkspaceSession",
        "Dispatcher",
        "Task.Run",
        "System.Reflection",
        "ILogger",
        "SynchronizationContext",
        "ConfigureAwait(true)",
        "Subscribe",
        "IUIDispatcher",
    ];

    private static readonly string[] s_forwardingPartials =
    [
        "SocketWorkspaceSession.Management.cs",
        "SocketWorkspaceSession.QuickReplies.cs",
        "SocketWorkspaceSession.Contacts.cs",
        "SocketWorkspaceSession.Tags.cs",
        "SocketWorkspaceSession.ChannelContacts.cs",
        "SocketWorkspaceSession.MessageActions.cs",
    ];

    private static string ServicesFolder
        => Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services");

    [Fact]
    public void SocketWorkspaceSession_PartialsStayWithinMeasuredBudget()
    {
        List<string> violations = [];
        string[] onDisk = [.. Directory.GetFiles(ServicesFolder, "SocketWorkspaceSession*.cs")
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        int total = 0;
        foreach (string name in onDisk)
        {
            if (!s_partialLines.TryGetValue(name, out int cap))
            {
                violations.Add($"{name}: not a pinned partial; extract into a collaborator instead of adding a partial.");
                continue;
            }

            int lines = CountLines(File.ReadAllText(Path.Combine(ServicesFolder, name)));
            total += lines;
            if (lines > cap)
            {
                violations.Add($"{name}: {lines} lines exceeds the pinned {cap}.");
            }
        }

        if (total > s_partialLines.Values.Sum())
        {
            violations.Add($"Total {total} exceeds the pinned sum {s_partialLines.Values.Sum()}.");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Collaborators_AreSmallAndDoNotReferenceTheFacade()
    {
        List<string> violations = [];
        foreach ((string name, int cap) in s_collaboratorLines)
        {
            string path = CollaboratorPath(name);
            if (!File.Exists(path))
            {
                violations.Add($"{name}: missing.");
                continue;
            }

            string text = File.ReadAllText(path);
            int lines = CountLines(text);
            if (lines > cap)
            {
                violations.Add($"{name}: {lines} lines exceeds the pinned {cap}.");
            }

            foreach (string token in s_forbiddenInCollaborators.Where(t => text.Contains(t, StringComparison.Ordinal)))
            {
                violations.Add($"{name}: contains forbidden token '{token}'.");
            }

            if (FacadeInterface().IsMatch(text))
            {
                violations.Add($"{name}: references IWorkspaceSession.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ForwardingPartials_ContainNoLogic()
    {
        List<string> violations = [];
        Regex logic = ForwardingLogic();
        foreach (string name in s_forwardingPartials)
        {
            string text = File.ReadAllText(Path.Combine(ServicesFolder, name));
            foreach (Match match in logic.Matches(text))
            {
                violations.Add($"{name}: contains '{match.Value.Trim()}'.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void NewTypes_HaveNoNxOrCorePrefix()
    {
        List<string> violations = [];
        foreach (string name in s_collaboratorLines.Keys)
        {
            string text = File.ReadAllText(CollaboratorPath(name));
            foreach (Match match in DeclaredType().Matches(text))
            {
                string type = match.Groups["name"].Value;
                if (type.StartsWith("Nx", StringComparison.Ordinal)
                    || type.StartsWith("Core", StringComparison.Ordinal)
                    || type.EndsWith("Core", StringComparison.Ordinal)
                    || type.EndsWith("Admin", StringComparison.Ordinal))
                {
                    violations.Add($"{name}: type '{type}' uses a forbidden Nx/Core/Admin affix.");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Facade_OwnsOnlyThePersistLock()
    {
        List<string> violations = [];
        foreach (string path in Directory.GetFiles(ServicesFolder, "SocketWorkspaceSession*.cs"))
        {
            string name = Path.GetFileName(path);
            string text = File.ReadAllText(path);
            foreach (Match match in LockDeclaration().Matches(text).Where(m => m.Groups["name"].Value != "_persistLock"))
            {
                violations.Add($"{name}: declares lock '{match.Groups["name"].Value}'; it belongs to a collaborator.");
            }

            foreach (Match match in LockStatement().Matches(text).Where(m => m.Groups["name"].Value != "_persistLock"))
            {
                violations.Add($"{name}: takes lock '{match.Groups["name"].Value}'.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ChannelRoomStore_IsTheOnlyOwnerOfTheRoomDictionary()
    {
        List<string> violations = [];
        foreach (string path in Directory.GetFiles(ServicesFolder, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(ServicesFolder, path);
            string text = File.ReadAllText(path);
            if (name != "ChannelRoomStore.cs" && text.Contains("ConcurrentDictionary<Guid, ConversationRoomItem>", StringComparison.Ordinal))
            {
                violations.Add($"{name}: owns a room dictionary; only ChannelRoomStore may.");
            }

            if (name.StartsWith("SocketWorkspaceSession", StringComparison.Ordinal) && text.Contains("_channelRooms", StringComparison.Ordinal))
            {
                violations.Add($"{name}: mentions _channelRooms.");
            }
        }

        Assert.True(File.ReadAllText(CollaboratorPath("ChannelRoomStore.cs")).Contains("ConcurrentDictionary<Guid, ConversationRoomItem>", StringComparison.Ordinal));
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ChannelCollaborators_DependOnlyOnTheStore()
    {
        string[] channel = ["TagSessionService.cs", "ChannelContactSessionService.cs", "ChannelAccountRegistry.cs", "MemberDirectoryService.cs", "OmnichannelRoomSessionService.cs"];
        string[] withStore = ["TagSessionService.cs", "ChannelContactSessionService.cs", "ChannelAccountRegistry.cs", "OmnichannelRoomSessionService.cs"];
        string[] others =
        [
            "QuickReplySessionService", "ContactSessionService", "ProfileSessionService", "RoomManagementSessionService",
            "TagSessionService", "ChannelContactSessionService", "ChannelAccountRegistry", "MemberDirectoryService",
            "OmnichannelRoomSessionService",
        ];

        // The room sync service reads the account states and member names it enriches rooms with.
        string[] roomSyncMayUse = ["ChannelAccountRegistry", "MemberDirectoryService"];
        List<string> violations = [];
        foreach (string name in channel)
        {
            string text = File.ReadAllText(CollaboratorPath(name));
            string self = Path.GetFileNameWithoutExtension(name);
            bool isRoomSync = self == "OmnichannelRoomSessionService";
            foreach (string other in others.Where(o => o != self && !(isRoomSync && roomSyncMayUse.Contains(o)) && ContainsWord(text, o)))
            {
                violations.Add($"{name}: mentions collaborator '{other}'.");
            }

            bool usesStore = ContainsWord(text, "ChannelRoomStore");
            if (usesStore != withStore.Contains(name))
            {
                violations.Add($"{name}: ChannelRoomStore usage is {usesStore}, expected {withStore.Contains(name)}.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void LabelRaises_StayLazy()
    {
        const string Lazy = "this.OmnichannelLabelsChanged?.Invoke(this.BuildLabels());";
        string tags = File.ReadAllText(CollaboratorPath("TagSessionService.cs"));
        int count = tags.Split(Lazy).Length - 1;
        Assert.True(count >= 4, $"TagSessionService.cs has {count} lazy label raises, expected at least 4.");

        List<string> violations = [];
        foreach (string path in Directory.GetFiles(ServicesFolder, "SocketWorkspaceSession*.cs"))
        {
            if (File.ReadAllText(path).Contains("BuildLabels", StringComparison.Ordinal))
            {
                violations.Add($"{Path.GetFileName(path)}: builds labels; only TagSessionService may.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void NoSubscriptionFieldsInTheFacade()
    {
        List<string> violations = [];
        foreach (string path in Directory.GetFiles(ServicesFolder, "SocketWorkspaceSession*.cs"))
        {
            foreach (string hit in FindDisposableFields(File.ReadAllText(path)))
            {
                violations.Add($"{Path.GetFileName(path)}: declares '{hit}'; keep subscriptions in _subscriptions.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Theory]
    [InlineData("private readonly IDisposable _a;")]
    [InlineData("private IDisposable? _b;")]
    [InlineData("private readonly IDisposable[] _c = [];")]
    [InlineData("private readonly List<IDisposable> _d = [];")]
    [InlineData("private IAsyncDisposable _e;")]
    [InlineData("private CancellationTokenSource? _f;")]
    [InlineData("IDisposable x;")]
    public void FindDisposableFields_FlagsEveryDisposableFieldShape(string declaration)
        => Assert.Single(FindDisposableFields("class C { " + declaration + " }"));

    [Theory]
    [InlineData("class C {\nprivate IDisposable? _x;\n}")]
    [InlineData("class C {\n  private IDisposable? _x;\n}")]
    [InlineData("class C {\n    private IDisposable? _x;\n}")]
    [InlineData("class C {\n        private IDisposable? _x;\n}")]
    [InlineData("class C {\n\tprivate IDisposable? _x;\n}")]
    [InlineData("class C { class Inner { private IDisposable? _x; } }")]
    [InlineData("class C { struct Inner { private IDisposable? _x; } }")]
    [InlineData("class C { record Inner { private IDisposable? _x; } }")]
    [InlineData("class C { class A { class B { private IDisposable? _x; } } }")]
    [InlineData("namespace N;\nclass C { class Inner { void M() { int a = 1; } private IAsyncDisposable? _x = null; } }")]
    [InlineData("class C { void M(int a = 5) { } private IDisposable? _x; }")]
    [InlineData("class C { private readonly Action _a = () => { IDisposable l = Create(); }; private IDisposable? _x; }")]
    public void FindDisposableFields_IsIndentationAgnosticAndScansNestedTypes(string source)
        => Assert.Single(FindDisposableFields(source));

    [Fact]
    public void NoSubscriptionFieldsInTheFacade_ScansNestedTypes()
        => Assert.Equal(
            ["private IDisposable? _leak;"],
            FindDisposableFields("class C { class Inner { private IDisposable? _leak; } }"));

    [Fact]
    public void FindDisposableFields_IgnoresLocalsParametersAndComments()
    {
        const string Source = """
            public sealed class Sample
            {
                private readonly List<IDisposable> _subscriptions = [];

                // private IDisposable _x;
                /* IDisposable _y; */
                private const string Text = "IDisposable _z;";
                private void Run(IDisposable d)
                {
                    IDisposable s = Create();
                    s.Dispose();
                }

                private sealed class Nested
                {
                    private readonly List<IDisposable> _subscriptions = [];

                    private void Run()
                    {
                        IDisposable s = Create();
                        using (IDisposable u = Create())
                        {
                            IDisposable inner = u;
                        }

                        Action a = () => { IDisposable l = Create(); };
                    }
                }
            }
            """;

        Assert.Empty(FindDisposableFields(Source));
    }

    [Fact]
    public void MovedComments_ArePreserved()
    {
        (string File, string Needle, int Times)[] expected =
        [
            ("TagSessionService.cs", "The tag exists on the server: return it with the failure so a retry updates it instead of re-creating.", 1),
            ("ChannelContactSessionService.cs", "An empty name would clear the server override, so it is refused here.", 1),
            ("ChannelAccountRegistry.cs", "A conversation cannot send when its account is known and not Active", 1),
            ("ChannelAccountRegistry.cs", "A failed account list never fails the room sync; the previous states stay.", 1),
            ("MemberDirectoryService.cs", "Returns member id to display name, refreshing the cached directory when an id is unknown.", 1),
            ("ChannelRoomStore.cs", "Best-effort cache write.", 2),
            ("ChatMessageSendService.cs", "The cache is best-effort; a failed write never fails the send.", 1),
            ("ChatMessageSendService.cs", "The server refused because the account cannot send; remember it so the composer shows the same state.", 1),
            ("OmnichannelRoomSessionService.cs", "Fall through to the cached omnichannel rooms.", 1),
        ];
        List<string> violations = [];
        foreach ((string file, string needle, int times) in expected)
        {
            int found = File.ReadAllText(CollaboratorPath(file)).Split(needle).Length - 1;
            if (found < times)
            {
                violations.Add($"{file}: expected {times} x '{needle}', found {found}.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    private static bool ContainsWord(string text, string word)
    {
        int index = text.IndexOf(word, StringComparison.Ordinal);
        while (index >= 0)
        {
            bool startOk = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            int end = index + word.Length;
            bool endOk = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (startOk && endOk)
            {
                return true;
            }

            index = text.IndexOf(word, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private static string CollaboratorPath(string name)
        => Path.Combine(ServicesFolder, name.Replace('/', Path.DirectorySeparatorChar));

    private static int CountLines(string text) => text.Count(c => c == '\n');

    [GeneratedRegex(@"\bLock\s+(?<name>_\w+)")]
    private static partial Regex LockDeclaration();

    [GeneratedRegex(@"\block\s*\(\s*(?<name>[\w.]+)\s*\)")]
    private static partial Regex LockStatement();

    [GeneratedRegex(@"^\s*(?:\[[^\]]*\]\s*)*(?:(?:private|internal|protected|public|static|readonly|volatile)\s+)*(?:IDisposable|IAsyncDisposable|CancellationTokenSource|(?:List|IList|IReadOnlyList|HashSet)<IDisposable>|IDisposable\[\])\??\s+(?<name>_?\w+)\s*(?:;|=(?!>))")]
    private static partial Regex DisposableField();

    [GeneratedRegex(@"\b(?:class|struct|interface|record)\s+[A-Za-z_@]")]
    private static partial Regex TypeDeclaration();

    /// <summary>
    /// Finds member-level disposable fields in any type (top-level or nested, any indentation), except the
    /// whitelisted <c>_subscriptions</c> list. Locals, parameters, comments and string literals are never member-level.
    /// </summary>
    /// <param name="source">C# source text.</param>
    /// <returns>The matching declarations.</returns>
    internal static IReadOnlyList<string> FindDisposableFields(string source)
    {
        List<string> hits = [];
        foreach (string statement in MemberLevelStatements(source))
        {
            Match match = DisposableField().Match(statement);
            if (match.Success && match.Groups["name"].Value != "_subscriptions") // the one allowed holder of every subscription
            {
                hits.Add(statement.Trim());
            }
        }

        return hits;
    }

    /// <summary>
    /// Splits <paramref name="source"/> into the <c>;</c>-terminated statements whose innermost enclosing block is a
    /// type body, tracking braces (not indentation) and ignoring comments, string/char literals and initialiser braces.
    /// </summary>
    private static List<string> MemberLevelStatements(string source)
    {
        List<string> result = [];
        Stack<bool> isTypeBlock = new();
        System.Text.StringBuilder statement = new();
        int initializerDepth = 0;
        int i = 0;
        while (i < source.Length)
        {
            char c = source[i];
            char next = i + 1 < source.Length ? source[i + 1] : '\0';

            if (c == '/' && next == '/')
            {
                i = SkipLine(source, i);
                continue;
            }

            if (c == '/' && next == '*')
            {
                int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 2;
                _ = statement.Append(' ');
                continue;
            }

            if (c == '#' && OnlyWhitespaceBeforeOnLine(source, i))
            {
                i = SkipLine(source, i);
                continue;
            }

            if (c == '"')
            {
                i = SkipString(source, i);
                if (initializerDepth == 0)
                {
                    _ = statement.Append("\"\"");
                }

                continue;
            }

            if (c == '\'')
            {
                int j = i + 1;
                if (j < source.Length && source[j] == '\\')
                {
                    j++;
                }

                j++;
                while (j < source.Length && source[j] != '\'' && source[j] != '\n')
                {
                    j++;
                }

                i = j + 1;
                if (initializerDepth == 0)
                {
                    _ = statement.Append("''");
                }

                continue;
            }

            i++;
            switch (c)
            {
                case '{':
                    if (initializerDepth > 0)
                    {
                        initializerDepth++;
                        break;
                    }

                    string header = statement.ToString();
                    if (TypeDeclaration().IsMatch(header))
                    {
                        isTypeBlock.Push(true);
                        _ = statement.Clear();
                    }
                    else if (HasTopLevelAssignment(header))
                    {
                        initializerDepth = 1; // object/collection initialiser or lambda body inside a field statement
                        _ = statement.Append("{}");
                    }
                    else
                    {
                        isTypeBlock.Push(false);
                        _ = statement.Clear();
                    }

                    break;
                case '}':
                    if (initializerDepth > 0)
                    {
                        initializerDepth--;
                        break;
                    }

                    if (isTypeBlock.Count > 0)
                    {
                        _ = isTypeBlock.Pop();
                    }

                    _ = statement.Clear();
                    break;
                case ';':
                    if (initializerDepth > 0)
                    {
                        break;
                    }

                    if (isTypeBlock.Count > 0 && isTypeBlock.Peek())
                    {
                        result.Add(statement.Append(';').ToString());
                    }

                    _ = statement.Clear();
                    break;
                default:
                    if (initializerDepth == 0)
                    {
                        _ = statement.Append(c);
                    }

                    break;
            }
        }

        return result;
    }

    private static int SkipLine(string source, int index)
    {
        int end = source.IndexOf('\n', index);
        return end < 0 ? source.Length : end;
    }

    private static bool OnlyWhitespaceBeforeOnLine(string source, int index)
    {
        for (int j = index - 1; j >= 0 && source[j] != '\n'; j--)
        {
            if (!char.IsWhiteSpace(source[j]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns the index just after the string literal (regular, verbatim or raw) that starts at <paramref name="index"/>.</summary>
    private static int SkipString(string source, int index)
    {
        int quotes = 0;
        while (index + quotes < source.Length && source[index + quotes] == '"')
        {
            quotes++;
        }

        bool verbatim = (index > 0 && source[index - 1] == '@') || (index > 1 && source[index - 1] == '$' && source[index - 2] == '@');
        if (verbatim)
        {
            int j = index + 1;
            while (j < source.Length)
            {
                if (source[j] == '"')
                {
                    if (j + 1 < source.Length && source[j + 1] == '"')
                    {
                        j += 2;
                        continue;
                    }

                    return j + 1;
                }

                j++;
            }

            return source.Length;
        }

        if (quotes >= 3)
        {
            int end = source.IndexOf(new string('"', quotes), index + quotes, StringComparison.Ordinal);
            return end < 0 ? source.Length : end + quotes;
        }

        if (quotes == 2)
        {
            return index + 2; // empty string
        }

        int k = index + 1;
        while (k < source.Length && source[k] != '"' && source[k] != '\n')
        {
            k += source[k] == '\\' ? 2 : 1;
        }

        return k + 1;
    }

    /// <summary>True when <paramref name="header"/> contains a plain <c>=</c> outside parentheses and brackets (not <c>==</c>, <c>=&gt;</c>, <c>&lt;=</c>...).</summary>
    private static bool HasTopLevelAssignment(string header)
    {
        int depth = 0;
        for (int j = 0; j < header.Length; j++)
        {
            char c = header[j];
            if (c is '(' or '[')
            {
                depth++;
            }
            else if (c is ')' or ']')
            {
                depth--;
            }
            else if (c == '=' && depth == 0)
            {
                char before = j > 0 ? header[j - 1] : ' ';
                char after = j + 1 < header.Length ? header[j + 1] : ' ';
                if (before is not ('=' or '!' or '<' or '>') && after is not ('=' or '>'))
                {
                    return true;
                }
            }
        }

        return false;
    }

    [GeneratedRegex(@"\bIWorkspaceSession\b")]
    private static partial Regex FacadeInterface();

    [GeneratedRegex(@"\b(await |async |try\b|lock \(|_socket\b|_store\b)")]
    private static partial Regex ForwardingLogic();

    [GeneratedRegex(@"\b(?:class|interface|record|struct|enum)\s+(?<name>\w+)")]
    private static partial Regex DeclaredType();
}
