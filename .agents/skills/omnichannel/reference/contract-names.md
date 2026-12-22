# Omnichannel contract names (prompt 24)

One-time pre-release cleanup: the redundant `Omni` prefix was dropped from every contract type, file and
`OmnichannelOpCode` constant. Opcode numbers are unchanged except the retired `0x4017`, `0x401A`, `0x4050`, `0x4051`, `0x4060` and `0x4061`.
Namespaces follow the folders (prompt 372): `Nx.Contracts.Omnichannel.<Feature>` for enums and wire records, `.<Feature>.C2S` / `.<Feature>.S2C` for packets;
the features are `Accounts`, `Linking`, `Capabilities`, `Conversations`, `Messages`, `Contacts`, `FriendRequests`, `Tags`, `QuickReplies` and `Routing`, and only `OmnichannelOpCode` and `ChannelKind` are in the module root. Prompt 52 later dropped the `Omni` prefix from the server-internal types as well; `Omnichannel*` names and `omni:` strings were kept, and the persisted `OmniMedia`/`OmniAgent` values were kept.

| Old | New | Note |
|:--|:--|:--|
| `AddOmniInternalNote` | `AddInternalNote` |  |
| `AddOmniInternalNoteReply` | `SendChannelMessageReply` | merged; opcode 0x4017 retired |
| `ArchiveOmniTag` | `ArchiveTag` |  |
| `BulkMarkOmniConversationsRead` | `— (removed)` | retired in 186; opcode stays unused |
| `BulkMarkOmniConversationsReadReply` | `— (removed)` | retired in 186; opcode stays unused |
| `BulkTagOmniConversations` | `BulkTagConversations` |  |
| `BulkTagOmniConversationsReply` | `— (removed)` | retired in 242; replies with MutationResult; opcode 0x4039 stays unused |
| `DeleteOmniQuickReply` | `DeleteQuickReplyTemplate` | renamed in prompt 127; opcode unchanged |
| `DeleteOmniQuickReplyTopic` | `— (removed)` | retired in 186; opcode stays unused |
| `GetOmniContact` | `GetContact` |  |
| `GetOmniContactReply` | `GetContactReply` |  |
| `GetOmniRoutingSettings` | `GetRoutingSettings` |  |
| `GetOmniRoutingSettingsReply` | `GetRoutingSettingsReply` |  |
| `ListOmniAgentAvailability` | `ListAgentAvailability` |  |
| `ListOmniAgentAvailabilityReply` | `ListAgentAvailabilityReply` |  |
| `ListOmniQuickReplies` | `ListQuickReplies` |  |
| `ListOmniQuickRepliesReply` | `ListQuickRepliesReply` |  |
| `ListOmniTags` | `ListTags` |  |
| `ListOmniTagsReply` | `ListTagsReply` |  |
| `MarkOmniConversationRead` | `MarkConversationRead` |  |
| `OmniAgentAvailability` | `AgentAvailability` |  |
| `OmniAgentAvailabilityChangedEvent` | `AgentAvailabilityChangedEvent` |  |
| `OmniAgentAvailabilityWire` | `AgentAvailabilityWire` |  |
| `OmniAssigneeFilter` | `AssigneeFilter` |  |
| `OmniContactChangedEvent` | `ContactChangedEvent` |  |
| `OmniContactIdentityWire` | `— (removed)` | retired in 186; opcode stays unused |
| `OmniContactWire` | `ContactWire` |  |
| `OmniConversationChangedEvent` | `ConversationChangedEvent` |  |
| `OmniConversationQueryWire` | `ConversationQueryWire` |  |
| `OmniConversationSort` | `ConversationSort` |  |
| `OmniConversationState` | `ConversationState` |  |
| `OmniConversationWire` | `ConversationWire` |  |
| `OmniDeliveryState` | `DeliveryState` |  |
| `OmniMessageDirection` | `MessageDirection` |  |
| `OmniMessageEvent` | `ChannelMessageEvent` | exception: avoids clash with Nx.Contracts.Chat |
| `OmniMessageWire` | `ChannelMessageWire` | exception: avoids clash with Nx.Contracts.Chat |
| `OmniOffHoursPolicy` | `OffHoursPolicy` |  |
| `OmniOnlinePolicy` | `OnlinePolicy` |  |
| `OmniPhoneFilter` | `PhoneFilter` |  |
| `OmniQuickRepliesChangedEvent` | `QuickRepliesChangedEvent` |  |
| `OmniQuickReplyScope` | `QuickReplyScope` |  |
| `OmniQuickReplyTemplate` | `QuickReplyRules` | moved to server/Nx.Domain/Omnichannel/QuickReplies |
| `OmniQuickReplyTopicWire` | `— (removed)` | retired in 186; opcode stays unused |
| `OmniQuickReplyWire` | `QuickReplyWire` |  |
| `OmniReaction` | `Reaction` |  |
| `OmniReplyFilter` | `ReplyFilter` |  |
| `OmniRoutingAgentWire` | `RoutingAgentWire` |  |
| `OmniRoutingMode` | `RoutingMode` |  |
| `OmniRoutingSettingsChangedEvent` | `RoutingSettingsChangedEvent` |  |
| `OmniRoutingSettingsWire` | `RoutingSettingsWire` |  |
| `OmniTagWire` | `TagWire` |  |
| `OmniTagsChangedEvent` | `TagsChangedEvent` |  |
| `OmniVisibilityMode` | `VisibilityMode` |  |
| `OmniWorkingDayWire` | `WorkingDayWire` |  |
| `QueryOmniConversations` | `QueryConversations` |  |
| `QueryOmniConversationsReply` | `QueryConversationsReply` |  |
| `ReactOmniMessage` | `ReactMessage` |  |
| `RecallOmniMessage` | `RecallChannelMessage` | `0x4065`; Zalo only; the retired 186 packet (`0x4062`) stays unused |
| `ReorderOmniTags` | `— (removed)` | retired in 186; opcode stays unused |
| `ResetOmniRoutingCycle` | `ResetRoutingCycle` |  |
| `SendOmniQuotedReply` | `— (removed)` | opcode 0x4060 retired; use SendReply.QuotedMessageId |
| `SendOmniQuotedReplyReply` | `— (removed)` | opcode 0x4061 retired; use SendReply.QuotedMessageId |
| `SendOmniReply` | `SendReply` |  |
| `SendOmniReplyReply` | `SendChannelMessageReply` | merged (opcode 0x4015) |
| `SendOmniTyping` | `— (removed)` | retired in 186; opcode stays unused |
| `SetOmniAgentAvailability` | `SetAgentAvailability` |  |
| `SetOmniConversationAssignees` | `SetConversationAssignees` |  |
| `SetOmniConversationState` | `— (removed)` | opcode 0x401A retired; the support-status control was removed |
| `SetOmniConversationTags` | `SetConversationTags` |  |
| `SetOmniRoutingSettings` | `SetRoutingSettings` |  |
| `SyncOmniConversation` | `SyncConversation` |  |
| `SyncOmniConversationReply` | `SyncConversationReply` |  |
| `SyncOmniConversations` | `SyncConversations` |  |
| `SyncOmniConversationsReply` | `SyncConversationsReply` |  |
| `TakeOmniConversation` | `— (removed)` | retired in 186; opcode stays unused |
| `UpdateOmniContact` | `UpdateContact` |  |
| `UpsertOmniQuickReply` | `UpsertQuickReplyTemplate` | renamed in prompt 127; opcode unchanged |
| `UpsertOmniQuickReplyReply` | `UpsertQuickReplyTemplateReply` | renamed in prompt 127; opcode unchanged |
| `UpsertOmniQuickReplyTopic` | `— (removed)` | retired in 186; opcode stays unused |
| `UpsertOmniQuickReplyTopicReply` | `— (removed)` | retired in 186; opcode stays unused |
| `UpsertOmniTag` | `UpsertTag` |  |
| `UpsertOmniTagReply` | `UpsertTagReply` |  |
| `SendReply` | `SendChannelMessage` | prompt 126; opcode 0x4014 unchanged |
| `QueryConversations` | — (removed) | prompt 126; opcodes 0x4050/0x4051 retired |
| `QueryConversationsReply` | — (removed) | prompt 126; opcodes 0x4050/0x4051 retired |
| `ConversationQueryWire` | — (removed) | prompt 126; opcodes 0x4050/0x4051 retired |
| `AssigneeFilter` | — (removed) | prompt 126; opcodes 0x4050/0x4051 retired |
| `PhoneFilter` | — (removed) | prompt 126; opcodes 0x4050/0x4051 retired |
| `ReplyFilter` | — (removed) | prompt 126; opcodes 0x4050/0x4051 retired |
| `ConversationSort` | — (removed) | prompt 126; opcodes 0x4050/0x4051 retired |
| `AgentAvailabilityWire.OpenAssigned` | — (removed) | prompt 126; `Unreplied` is now order 3 |

Domain mirror enums (`ChannelAccountState`, `ChannelKind`, `ConversationState`, `DeliveryState`, `MessageDirection`,
`QrLoginProgress`, `RoutingMode`, `OnlinePolicy`, `VisibilityMode`, `OffHoursPolicy`, `AgentAvailability`) were deleted;
`Nx.Domain` uses the contract enums directly (`QrLoginProgress` is now `QrLoginStatus`).
