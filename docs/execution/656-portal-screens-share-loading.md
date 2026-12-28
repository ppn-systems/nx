# 656 — Portal screens share loading and busy state

- **Type:** refactor (portal)
- **Scope:** `wasm/`
- **Depends on:** nothing
- **Declared paths:** `wasm/Nx.Web.ViewModels/`, `wasm/Nx.Web/Pages/`, `wasm/Nx.Web/Components/`, `wasm/Nx.Web/Services/`, `tests/wasm/`

## Findings

- `TagsScreen`, `QuickRepliesScreen`, `EgressProxiesScreen`, `ProxyDirectory` and `AnnouncementsScreen` carry the same three flags and the same body around `LoadSequence.RunAsync`. Four of them and `ChannelAccountsScreen` repeat how they attach to a client's push and let go of the previous one.
- About 17 pages tell `UpdateBridge` that they are busy in `OnAfterRenderAsync` and take it back in `Dispose`, each with its key written twice. A page that forgets the second blocks updates of the portal.

## Decided

1. One object owns the flags of a list load, one the subscription to a client. Screens keep what is theirs: `TagsScreen` drops an answer older than a push, `QuickRepliesScreen` joins its hints.
2. `ReconnectingPage` tells the bridge, from a key and a condition the page gives. A page cannot forget to take it back.

## Definition of done

- Tests of both objects: a late answer of an earlier load changes nothing; a failure shows its text; after attaching to another client a push of the first does nothing.
- A test that a page which was busy when it was left no longer blocks an update, over every page with a key, and that finds a page added later.
- The portal smoke script passes. The PR gives the lines removed.

## Constraints

- Remove code rather than add layers. No compatibility path for an earlier build. A test that only pinned what you replace goes; name it in the PR.
- The findings come from reading code, not from measuring. Check each one first; where it proves wrong or worth nothing, leave the code and say so in the PR.
- D12 and the `admin-portal` skill: nothing new is stored in the browser and no text changes.
- The names pages bind to may change only together with every page that uses them.

## Verification

`Nx.Web.Tests`, `Nx.Architecture.Tests`, the publish and the smoke script of the `admin-portal` skill.

## Out of scope

How the portal looks, new screens, texts.
