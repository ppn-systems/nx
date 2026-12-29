# 695 — Money on the customer card reads like money

- **Type:** improvement, app (desktop and phone); the owner finds the amount "too raw" for a sales tool
- **Scope:** how the amount of a deal is shown and typed, and what a customer has bought so far. No server, wire or store change.
- **Depends on:** 680 (customer care card), merged
- **Declared paths:** `ui/Nx.UI.ViewModels/Workspace/Omnichannel/`, `ui/Nx.UI.Components/{Views/Details,Behaviors,Themes}/`, `ui/Nx.UI.Core/{Localization,Resources}/`, `ui/Nx.UI.Showcase/`, `tests/app/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`

## Findings

- `CustomerCareViewModel.NeedText` joins the need and the amount to one plain line, "Gói 150 nhân sự · 45.000.000": no unit, no weight, no word for what the number is.
- The won editor and the need editor show a bare number field. An agent types all six to eight digits.
- The history writes the amount as the last part of a grey line.
- `CustomerCareText.TryReadPasted` takes `VND`, `đ` and `d`, not the sign `₫` (U+20AB) that this prompt starts to show, so a copied amount would be refused.
- The card already holds the closed deals of the customer; what somebody has bought so far is not said anywhere.

## Decided

1. **One place** writes money: `CustomerCareText`. Full form `45.000.000 ₫` (no-break space before the sign); short form for narrow places `45 triệu`, `1,25 tỷ`, `850.000 ₫` below one million; in English `45M ₫`, `1.25B ₫`. The short form never rounds to another value than it says: when two decimals do not hold the amount exactly, use the full form. 688 (customers screen) will use both.
2. **Open deal, at rest** (owner decision while the work ran, replaces the first version): the card shows no amount and no label for it. Only the need, as text. Without a need, with or without an amount, the quiet row "Thêm nhu cầu". A tap on the need opens the editor, caret in the need: the need, and "Giá trị dự kiến" with the amount field and the suggestions of points 3 to 5.
3. **Typing:** the field shows `₫` at its right end, inside the frame, not part of the text. While fewer than seven digits are typed, up to three one-tap suggestions stand below: the typed number times 1.000, 10.000 … as far as it gives a usual amount (45 → 45.000 ₫, 450.000 ₫, 4.500.000 ₫, 45.000.000 ₫: choose the three most useful and say in the PR which rule you took). None for an empty field or 0, none above 13 digits. A suggestion is a button with an accessible name and can be reached by keyboard. Never change what was typed by itself.
4. The number keyboard opens on the phone, if the field does not ask for it yet.
5. **Có đơn:** the label of the field is "Giá trị đơn".
6. **History:** amounts of closed deals are only inside the opened history. A won deal shows its amount semibold at the right end of its row, full form; a lost one keeps it in the grey line.
7. **Bought so far:** when the customer has at least one won deal, one line above the history: "Đã mua 2 lần", no sum. It counts only won deals with what the card already holds. If the server's page of closed deals can be cut off, do not show a wrong count: leave the line away when the page is full. The folded card does not get it.
8. Long values: 13 digits and a 200-character need break or shrink nothing at the panel's narrowest width and on a 360 px phone. The amount never wraps in the middle.
9. Screen reader: at rest no name says an amount. A suggestion and a won amount in the history say the number and "đồng", once.
10. The blue palette stays. Texts short, no parentheses, both resx files.

## Definition of done

- Tests for both forms and both languages with their edges (0, 999.999, 1.000.000, an amount two decimals cannot hold, 13 digits), the suggestions, a pasted `45.000.000 ₫`, the count with none, one, several and a full page, realtime change of the amount while the editor is open (existing behaviour stays).
- Headless view tests: no amount in the resting card, folded or open; which field gets the caret, a suggestion by keyboard, the narrow widths.
- Pictures in one PR comment, light and dark, desktop and 360 px phone: the card at rest, the editor with suggestions, `Có đơn`, the history opened.

## Verification

`Nx.UI.Tests` by filter (care, brand of texts, snapshots of the card), `Nx.Architecture.Tests`.
