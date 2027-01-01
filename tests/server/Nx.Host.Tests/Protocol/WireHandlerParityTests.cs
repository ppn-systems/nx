// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nx.Contracts.Tests;
using Nx.Handlers.Security;
using Xunit;

namespace Nx.Host.Tests.Protocol;

/// <summary>Data-driven parity between wire contracts, handler methods, Startup registration and server senders.</summary>
public sealed class WireHandlerParityTests
{
    [Fact]
    public void EveryC2SRequest_HasExactlyOneHandlerMethod()
    {
        IReadOnlyList<Type> requests = GetPackets(".C2S");
        IReadOnlyList<(MethodInfo Method, ushort OpCode)> methods = GetHandlerMethods();
        Assert.NotEmpty(requests);
        Assert.NotEmpty(methods);

        List<string> problems = [];
        foreach (Type request in requests)
        {
            ushort opCode = StaticOpCode(request);
            int count = methods.Count(m => m.OpCode == opCode);
            if (count == 0)
            {
                problems.Add($"Missing handler: {request.Name} (0x{opCode:X4}).");
            }
            else if (count > 1)
            {
                problems.Add($"Duplicate handlers ({count}): {request.Name} (0x{opCode:X4}).");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void EveryHandlerMethod_OpcodeMatchesItsPacketParameter()
    {
        IReadOnlyList<(MethodInfo Method, ushort OpCode)> methods = GetHandlerMethods();
        Assert.NotEmpty(methods);

        List<string> problems = [];
        foreach ((MethodInfo method, ushort opCode) in methods)
        {
            string name = $"{method.DeclaringType!.Name}.{method.Name}";
            ParameterInfo[] parameters = method.GetParameters();
            Type? packet = parameters.Length == 1
                && parameters[0].ParameterType.IsGenericType
                && parameters[0].ParameterType.GetGenericTypeDefinition() == typeof(IPacketContext<>)
                ? parameters[0].ParameterType.GetGenericArguments()[0]
                : null;

            if (packet is null)
            {
                problems.Add($"{name}: expected a single IPacketContext<T> parameter.");
            }
            else if (!packet.IsClass || !typeof(IPacketStaticOpcode).IsAssignableFrom(packet))
            {
                problems.Add($"{name}: {packet.Name} has no static opcode.");
            }
            else if (packet.Namespace is null || !packet.Namespace.EndsWith(".C2S", StringComparison.Ordinal))
            {
                problems.Add($"{name}: {packet.FullName} is not a C2S packet.");
            }
            else if (StaticOpCode(packet) != opCode)
            {
                problems.Add($"{name}: [PacketOpcode(0x{opCode:X4})] but {packet.Name} is 0x{StaticOpCode(packet):X4}.");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void EveryHandlerClass_IsRegisteredInHostComposition()
    {
        string hostRoot = RepositoryFiles.PathOf("server/Nx.Host");
        string startup = File.ReadAllText(Path.Combine(hostRoot, "Startup.cs"))
            + File.ReadAllText(Path.Combine(hostRoot, "Composition", "HandlerRegistration.cs"));
        IReadOnlyList<Type> handlerClasses = GetHandlerClasses();
        Assert.NotEmpty(handlerClasses);

        string[] missing = [.. handlerClasses
            .Where(t => !startup.Contains($"new {t.Name}(", StringComparison.Ordinal))
            .Select(static t => t.Name)];

        Assert.True(missing.Length == 0, $"Handler classes not registered in Startup.cs or Composition/HandlerRegistration.cs: {string.Join(", ", missing)}.");
    }

    [Fact]
    public void EveryS2CEvent_HasAServerSender()
    {
        IReadOnlyList<Type> events = [.. GetPackets(".S2C").Where(static t => t.Name.EndsWith("Event", StringComparison.Ordinal))];
        IReadOnlyList<string> sources = ReadHandlerSources();
        Assert.NotEmpty(events);

        string[] missing = [.. events
            .Where(e => !sources.Any(s => s.Contains($"PacketFactory<{e.Name}>.Acquire", StringComparison.Ordinal)))
            .Select(static e => e.Name)];

        Assert.True(missing.Length == 0, $"S2C events with no PacketFactory<T>.Acquire sender: {string.Join(", ", missing)}.");
    }

    [Fact]
    public void EveryS2CReply_IsUsedByAHandler()
    {
        IReadOnlyList<Type> replies = [.. GetPackets(".S2C").Where(static t => !t.Name.EndsWith("Event", StringComparison.Ordinal))];
        IReadOnlyList<string> sources = ReadHandlerSources();
        Assert.NotEmpty(replies);

        string[] missing = [.. replies
            .Where(r => !sources.Any(s => ContainsWholeWord(s, r.Name)))
            .Select(static r => r.Name)];

        Assert.True(missing.Length == 0, $"S2C replies never referenced under server/Nx.Handlers: {string.Join(", ", missing)}.");
    }

    // Handlers that deliberately declare no RBAC node, with what protects them instead.
    private static readonly Dictionary<string, string> s_handlersWithoutRbacNode = new(StringComparer.Ordinal)
    {
        ["WireHelloHandlers.HandleWireHelloAsync"] = "Version check before any session exists.",
        ["IdentityHandlers.HandleSignInWithPasswordAsync"] = "Pre-authentication: there is no member yet.",
        ["IdentityHandlers.HandleAuthenticateSessionAsync"] = "Pre-authentication: the session token is the credential.",
        ["AnnouncementHandlers.HandleListMyAnnouncementsAsync"] = "Every signed-in member reads what is announced to the whole organization.",
        ["AnnouncementHandlers.HandleDismissAnnouncementAsync"] = "Every signed-in member closes an announcement for their own account only.",
        ["AnnouncementHandlers.HandleListAnnouncementsAsync"] = "Typed Forbidden reply; AnnouncementService requires organization.announcement.manage.",
        ["AuditLogHandlers.HandleListAuditLogAsync"] = "Typed Forbidden reply; AuditLogService requires compliance.audit.read.",
        ["StorageUsageHandlers.HandleRequestStorageUsageAsync"] = "Typed Forbidden reply; StorageUsageService requires organization.settings.manage.",
        ["StorageUsageHandlers.HandleRequestStorageLevelAsync"] = "Typed Forbidden reply; StorageUsageService requires organization.settings.manage.",
        ["ChatOverseeHandlers.HandleListOverseeRoomsAsync"] = "Typed Forbidden reply; RoomOverseeService requires compliance.oversee.read.",
        ["ChatOverseeHandlers.HandleReadOverseeRoomHistoryAsync"] = "Typed Forbidden reply; RoomOverseeService requires compliance.oversee.read.",
        ["DataSubjectHandlers.HandleCreateDataSubjectRequestAsync"] = "Typed Forbidden reply; DataSubjectService requires the compliance export node, or the erase node and an administrator's rank.",
        ["MemberAdminHandlers.HandleListMembersForAdminAsync"] = "Typed Forbidden reply; MemberAdminService requires the member administration nodes.",
        ["MemberAdminHandlers.HandleListMemberDeviceSessionsAsync"] = "Typed Forbidden reply; MemberAdminService requires the session nodes.",
        ["OrganizationSettingsHandlers.HandleGetOrganizationChatSettingsAsync"] = "Typed Forbidden reply; the service requires organization.settings.manage.",
        ["LocalDataKeyShareHandlers.HandleGetLocalDataKeyShareAsync"] = "Every signed-in member reads their own value; the database is asked whether they may.",
        ["PrivacyNoticeHandlers.HandleGetPrivacyNoticeStatusAsync"] = "Every signed-in member reads their own acknowledgement.",
        ["PrivacyNoticeHandlers.HandleAcknowledgePrivacyNoticeAsync"] = "Every signed-in member records their own acknowledgement.",
        ["DataSubjectHandlers.HandleListDataSubjectRequestsAsync"] = "Typed Forbidden reply; DataSubjectService requires a compliance export or erase node.",
        ["DataSubjectHandlers.HandleGetDataSubjectExportDownloadAsync"] = "Typed Forbidden reply; DataSubjectService requires the compliance export node.",
        ["ChatMessageActionHandlers.HandleRecallMessageAsync"] = "RoomMessageActionService chooses between own-message and room moderation rights.",
        ["ChatReactionHandlers.HandleRemoveReactionAsync"] = "Removes only the caller's own reaction, after a room membership check.",
        ["OmnichannelContactHandlers.HandleGetContactAsync"] = "ContactService requires the conversation read node and contact visibility.",
        ["OmnichannelContactHandlers.HandleListPhoneDuplicatesAsync"] = "ContactService requires the conversation read node and contact visibility.",
        ["OmnichannelFollowUpHandlers.HandleGetAsync"] = "Typed Forbidden reply; FollowUpService requires the conversation read node and contact visibility.",
        ["OmnichannelFollowUpHandlers.HandleSetForContactAsync"] = "Typed Forbidden reply; FollowUpService requires the conversation handle node and contact visibility.",
        ["OmnichannelFollowUpHandlers.HandleSetAsync"] = "Typed Forbidden reply; FollowUpService requires the conversation handle node and contact visibility.",
        ["OmnichannelFollowUpHandlers.HandleFinishAsync"] = "Typed Forbidden reply; FollowUpService requires the conversation handle node and contact visibility.",
        ["OmnichannelInboxFilterHandlers.HandleListAsync"] = "Typed Forbidden reply; InboxFilterService requires the conversation read node; the statement applies conversation visibility.",
        ["OmnichannelInboxFilterHandlers.HandleCountsAsync"] = "Typed Forbidden reply; InboxFilterService requires the conversation read node; the statement applies conversation visibility.",
        ["OmnichannelCustomerHandlers.HandleListAsync"] = "Typed Forbidden reply; CustomerListService requires the conversation read node; the statement applies contact visibility.",
        ["OmnichannelCustomerHandlers.HandleListClosedAsync"] = "Typed Forbidden reply; CustomerListService requires the conversation read node; the statement applies contact visibility.",
        ["OmnichannelCustomerHandlers.HandleTotalsAsync"] = "Typed Forbidden reply; CustomerListService requires the conversation read node; the statement applies contact visibility.",
        ["OmnichannelCustomerBookHandlers.HandleListAsync"] = "Typed Forbidden reply; CustomerBookService requires the conversation read node; the statement applies contact visibility.",
        ["OmnichannelCustomerBookHandlers.HandleCreateAsync"] = "Typed Forbidden reply; CustomerBookService requires the conversation handle node.",
        ["OmnichannelCustomerBookHandlers.HandleGetDetailsAsync"] = "Typed Forbidden reply; CustomerBookService requires the conversation read node and contact visibility.",
        ["OmnichannelCustomerBookHandlers.HandleSetDetailsAsync"] = "Typed Forbidden reply; CustomerBookService requires the conversation handle node and contact visibility.",
        ["OmnichannelCustomerBookHandlers.HandleImportAsync"] = "Typed Forbidden reply; CustomerBookService requires the conversation assign node.",
        ["OmnichannelCustomerBookHandlers.HandleExportAsync"] = "Typed Forbidden reply; CustomerBookService requires the compliance export and conversation assign nodes.",
        ["OmnichannelFriendRequestHandlers.HandleFindChannelFriendByPhoneAsync"] = "ChannelFriendRequestService requires the friend request node.",
        ["OmnichannelFriendRequestHandlers.HandleSendChannelFriendRequestAsync"] = "ChannelFriendRequestService requires the friend request node.",
        ["OmnichannelFriendRequestHandlers.HandleUndoChannelFriendRequestAsync"] = "ChannelFriendRequestService requires the friend request node.",
        ["OmnichannelFriendRequestHandlers.HandleGetChannelFriendRequestAsync"] = "ChannelFriendRequestService requires the friend request node.",
        ["FileLibraryHandlers.HandleListLibraryFilesAsync"] = "Typed Forbidden reply; FileLibraryService requires compliance.file.read.",
        ["FileLibraryHandlers.HandleRequestLibraryFiguresAsync"] = "Typed Forbidden reply; FileLibraryService requires compliance.file.read.",
        ["FileLibraryHandlers.HandleRequestLibraryLinksAsync"] = "Typed Forbidden reply; FileLibraryService requires compliance.file.read.",
        ["FileDeletionHandlers.HandleDeleteLibraryFilesAsync"] = "Typed Forbidden reply; FileDeletionService requires compliance.file.read and compliance.file.delete.",
        ["StaffFileHandlers.HandleListStaffFilesAsync"] = "Typed Forbidden reply; StaffFileService requires staff.record.read.",
        ["StaffFileHandlers.HandleRequestStaffFileUploadAsync"] = "Typed Forbidden reply; StaffFileService requires staff.record.read and manage.",
        ["StaffFileHandlers.HandleCompleteStaffFileUploadAsync"] = "Typed Forbidden reply; StaffFileService requires staff.record.read and manage.",
        ["StaffFileHandlers.HandleOpenStaffFileAsync"] = "Typed Forbidden reply; StaffFileService requires staff.record.read and reveal.",
        ["StaffFileHandlers.HandleDownloadStaffFileAsync"] = "Typed Forbidden reply; StaffFileService requires staff.record.read and reveal.",
        ["StaffRecordHandlers.HandleCountStaffRemindersAsync"] = "Typed Forbidden reply; StaffRecordService requires staff.record.read.",
        ["StaffRecordHandlers.HandleListStaffRemindersAsync"] = "Typed Forbidden reply; StaffRecordService requires staff.record.read.",
        ["StaffRecordHandlers.HandleGetStaffRecordAsync"] = "Typed Forbidden reply; StaffRecordService requires staff.record.read.",
        ["StaffRecordHandlers.HandleRevealStaffValueAsync"] = "Typed Forbidden reply; StaffRecordService requires staff.record.read and staff.record.reveal.",
        ["StaffRecordHandlers.HandleGetStaffRetentionAsync"] = "Typed Forbidden reply; StaffRecordService requires staff.record.read.",
        ["StaffRecordHandlers.HandleListPeopleAsync"] = "Typed Forbidden reply; StaffRecordService requires staff.record.read or organization.member.read and decides per caller what is shown of records and accounts.",
        ["StaffRecordHandlers.HandleEnsureStaffRecordAsync"] = "Typed Forbidden reply; StaffRecordService requires staff.record.read, manage and organization.member.read.",
        ["StaffRecordHandlers.HandleMergeStaffRecordsAsync"] = "Typed Forbidden reply; StaffRecordService requires staff.record.read, manage and an administrator's rank.",
    };

    [Fact]
    public void EveryHandlerMethod_DeclaresPacketPermissionAndRbacNodeOrIsAllowListed()
    {
        IReadOnlyList<(MethodInfo Method, ushort OpCode)> methods = GetHandlerMethods();
        Assert.NotEmpty(methods);

        List<string> problems = [];
        HashSet<string> withoutNode = new(StringComparer.Ordinal);
        foreach ((MethodInfo method, _) in methods)
        {
            string name = $"{method.DeclaringType!.Name}.{method.Name}";
            if (method.GetCustomAttribute<PacketPermissionAttribute>() is null)
            {
                problems.Add($"{name}: missing [PacketPermission].");
            }

            if (method.GetCustomAttribute<RequirePermissionAttribute>() is null)
            {
                _ = withoutNode.Add(name);
                if (!s_handlersWithoutRbacNode.ContainsKey(name))
                {
                    problems.Add($"{name}: missing [RequirePermission] and not on the allow-list.");
                }
            }
        }

        problems.AddRange(s_handlersWithoutRbacNode.Keys
            .Where(k => !withoutNode.Contains(k))
            .Select(static k => $"{k}: stale allow-list entry."));
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // A handler without its own limit draws from one bucket per connection, shared with every other such handler
    // and with the Nalix system packets (handshake, resume, time sync), so a normal workspace load could drain it.
    [Fact]
    public void EveryHandlerMethod_DeclaresItsOwnRateLimit()
    {
        IReadOnlyList<(MethodInfo Method, ushort OpCode)> methods = GetHandlerMethods();
        Assert.NotEmpty(methods);

        string[] missing = [.. methods
            .Where(static m => m.Method.GetCustomAttribute<PacketRateLimitAttribute>() is null)
            .Select(static m => $"{m.Method.DeclaringType!.Name}.{m.Method.Name}")];

        Assert.True(missing.Length == 0, $"Handler methods without [PacketRateLimit]: {string.Join(", ", missing)}.");
    }

    // The dispatcher treats a handler without either attribute as one that asks for nothing, so nothing else would notice.
    [Fact]
    public void EveryHandlerMethod_RequiresEncryption()
    {
        IReadOnlyList<(MethodInfo Method, ushort OpCode)> methods = GetHandlerMethods();
        Assert.NotEmpty(methods);

        string[] missing = [.. methods
            .Where(static m => m.Method.GetCustomAttribute<PacketEncryptionAttribute>() is not { IsEncrypted: true })
            .Select(static m => $"{m.Method.DeclaringType!.Name}.{m.Method.Name}")];

        Assert.True(missing.Length == 0, $"Handler methods without [PacketEncryption(true)]: {string.Join(", ", missing)}.");
    }

    [Fact]
    public void EveryHandlerMethod_DeclaresATimeout()
    {
        IReadOnlyList<(MethodInfo Method, ushort OpCode)> methods = GetHandlerMethods();
        Assert.NotEmpty(methods);

        string[] missing = [.. methods
            .Where(static m => m.Method.GetCustomAttribute<PacketTimeoutAttribute>() is null)
            .Select(static m => $"{m.Method.DeclaringType!.Name}.{m.Method.Name}")];

        Assert.True(missing.Length == 0, $"Handler methods without [PacketTimeout]: {string.Join(", ", missing)}.");
    }

    private static IReadOnlyList<Type> GetPackets(string namespaceSuffix)
        => [.. Directory.GetFiles(AppContext.BaseDirectory, "Nx.Contracts.*.dll")
            .Select(static f => Assembly.LoadFrom(f))
            .SelectMany(static a => a.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && typeof(IPacket).IsAssignableFrom(t)
                && t.Namespace is not null && t.Namespace.EndsWith(namespaceSuffix, StringComparison.Ordinal))
            .OrderBy(static t => t.FullName, StringComparer.Ordinal)];

    private static ushort StaticOpCode(Type packet)
        => (ushort)packet.GetProperty(nameof(IPacketStaticOpcode.StaticOpCode), BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    private static IReadOnlyList<Type> GetHandlerClasses()
        => [.. typeof(Nx.Handlers.Protocol.WireHelloHandlers).Assembly.GetTypes()
            .Where(static t => t.IsClass && t.GetCustomAttribute<PacketHandlerAttribute>() is not null)
            .OrderBy(static t => t.FullName, StringComparer.Ordinal)];

    private static IReadOnlyList<(MethodInfo Method, ushort OpCode)> GetHandlerMethods()
        => [.. GetHandlerClasses()
            .SelectMany(static t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Select(static m => (Method: m, Attribute: m.GetCustomAttribute<PacketOpcodeAttribute>()))
            .Where(static x => x.Attribute is not null)
            .Select(static x => (x.Method, x.Attribute!.OpCode))];

    private static IReadOnlyList<string> ReadHandlerSources()
        => [.. Directory.GetFiles(RepositoryFiles.PathOf("server/Nx.Handlers"), "*.cs", SearchOption.AllDirectories)
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(static f => File.ReadAllText(f))];

    private static bool ContainsWholeWord(string text, string word)
    {
        int index = 0;
        while ((index = text.IndexOf(word, index, StringComparison.Ordinal)) >= 0)
        {
            bool startOk = index == 0 || !IsIdentifierChar(text[index - 1]);
            int end = index + word.Length;
            bool endOk = end >= text.Length || !IsIdentifierChar(text[end]);
            if (startOk && endOk)
            {
                return true;
            }

            index = end;
        }

        return false;
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
