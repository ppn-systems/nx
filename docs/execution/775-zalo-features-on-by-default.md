# 775 — The Zalo features work without setting a variable

> **Type:** feat
> **Scope:** omnichannel
> **Depends on:** 751 (merged). 753 runs beside this one and adds `NX_CHANNEL_FRIEND_ANSWER_ENABLED`; keep your lines apart
> **Declared paths:**
> - `server/Nx.Domain/Omnichannel/ChannelPollSettings.cs`, `server/Nx.Domain/Omnichannel/ChannelFriendRequestSettings.cs`
> - `server/Nx.Host/Configuration/HostOptions.cs`, `server/Nx.Host/Composition/OmnichannelComposition.cs` (comments and defaults only)
> - `satellites/Nx.Connector.Zalo/Configuration/ZaloConnectorOptions.cs`
> - `deploy/.env.example`, `deploy/docker-compose.yml`, `docs/deploy/secrets-and-variables.md`, `docs/pdp-compliance.md`
> - `.agents/skills/omnichannel/SKILL.md`, `.agents/skills/omnichannel/reference/zalo-personal.md`
> - `tests/server/**`, `tests/satellites/Nx.Connector.Zalo.Tests/**`, `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs`

Read the `omnichannel`, `deploy-and-ci`, `testing`, `agent-instructions` and `csharp-conventions` skills first.

Owner decision 2026-12-31: the features of Zalo personal that are built are on for everybody; the owner does not want to set a variable for each. This replaces the rules "off by default", "Never flip a default" and "enabled per account only after it was verified on a real account". It changes nothing else of D16.

## Findings (read at `65b5d3fe`)

| Variable | Read by | Default now |
|:--|:--|:--|
| `NX_CHANNEL_POLL_READ_ENABLED` | Host, `ChannelPollSettings` | off |
| `NX_CHANNEL_POLL_ACTIONS_ENABLED` | Host, `ChannelPollSettings` | off; the Host stops at start when it is on and reading is off |
| `NX_FRIEND_REQUEST_ENABLED` | Host, `ChannelFriendRequestSettings` | off |
| `NX_ZALO_HISTORY_LOAD` | connector, `ZaloConnectorOptions.HistoryLoadEnabled` | off |
| `NX_ZALO_CONVERSATION_MARKER_SYNC` | connector, `ZaloConnectorOptions.ConversationMarkerSyncEnabled` | off |

`docker-compose.yml` passes an unset variable as an empty string, so empty has to mean "on" as well. The connector's `ParseFlag` reads any unknown text as off and is shared with `NX_ZALO_LOG_CONTENT_SHAPES`, which stays off by default.

## Tasks

1. Unset or empty means on for the five variables, in the parsers and in every default of the settings types. `0` or `false` turns one off; `1` and `true` stay valid, so a value that is set today keeps its meaning.
2. An invalid value never turns a feature on: the Host refuses to start as it does now; the connector does the same for its two variables, with a message that names the variable only.
3. `NX_CHANNEL_POLL_READ_ENABLED=0` alone turns acting off too and the Host starts. Only acting set to on explicitly together with reading set to off is refused.
4. What waits in the database when the connector first starts with marker sync on: trace the pending rows of `omni_conversation_marker_push` and the pull. Intents older than their lifetime must be dropped, not sent, and the rest must go out under the existing spacing and claim limit. If either is not so, open a `blocked` issue.
5. Tests: a new instance with no variable has all five on; each is off with `0`; invalid text is refused; `NX_ZALO_LOG_CONTENT_SHAPES` stays off when unset. Tests that relied on "off" by default now set it explicitly; none is deleted.
6. `deploy/.env.example`, compose comments and `docs/deploy/secrets-and-variables.md`: say "leave empty: on; `0` turns it off". The two sections with the checks after prompts 750 and 751 stay as an optional check, without the steps that turn a switch on.
7. The two skill files: replace the replaced rules by the decision above with its date, in one place each. State there that a new Zalo feature the owner approved ships on by default with a variable that turns it off. The limits, pauses, audit rows, permissions and the list of calls never used stay as they are.

## Constraints

- No limit, spacing, pause, cooldown, permission or at-most-once rule changes. Nothing becomes automatic: everything is still asked for by an agent, apart from marker sync, which works as it is built.
- `omnichannel.friend_request.send` stays an explicit permission.
- `NX_RETENTION_PURGE_CLEARED_HISTORY` and `NX_STORAGE_ENCRYPTED_AT_REST` are not switches of this kind and stay as they are.
- No request to Zalo.

## Definition of done

- [ ] With none of the five variables set, and with all of them empty, all five features are on
- [ ] Each can be turned off by its own variable
- [ ] The PR states the answer to task 4 with the lines read
- [ ] Every command below exits `0`

## Verification

Build `server/Nx.Host` and `satellites/Nx.Connector.Zalo`; build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/satellites/Nx.Connector.Zalo.Tests` and `tests/architecture/Nx.Architecture.Tests` (`--filter "Category!=Integration"` without Docker; CI runs the rest).

## Out of scope

- Answering friend requests that arrive (753), and new features.
