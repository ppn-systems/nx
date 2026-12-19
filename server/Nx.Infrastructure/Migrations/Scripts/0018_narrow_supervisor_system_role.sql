-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Prompt 185: narrow the built-in Supervisor system role from the chat.* wildcard to the member-level chat grants (keeps omnichannel.*). Only a row that still equals the previously seeded array is rewritten; custom or hand-edited rows are never touched.

-- organization_role is FORCE ROW LEVEL SECURITY and its policy needs the nx.organization_id GUC, which a migration does not set:
-- lift FORCE for this single cross-organization data fix and restore it immediately (same transaction).
ALTER TABLE organization_role NO FORCE ROW LEVEL SECURITY;
UPDATE organization_role
   SET permissions = ARRAY['session.manage_own','profile.password.change_own','organization.member.read','organization.role.read','chat.direct.open','chat.channel.join_public','chat.channel.create_public','chat.channel.create_private','chat.message.post','chat.message.edit_own','chat.message.delete_own','chat.message.pin','chat.mention.all','chat.room.manage_members','omnichannel.*']
 WHERE slug = 'supervisor'
   AND is_system
   AND permissions = ARRAY['session.manage_own','profile.password.change_own','organization.member.read','organization.role.read','chat.*','omnichannel.*'];
ALTER TABLE organization_role FORCE ROW LEVEL SECURITY;
