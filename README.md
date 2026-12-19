# Sentinel Exchange

Install **Sentinel Exchange** from the [Sentinel Dalamud repository](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json). Open it with `/sexchange`. Hub, Workshop and all other Sentinel plugins are optional. Appearance offers Modern 3 Obsidian by default and Modern 2. Lists, wishlists, tracker placement, spending settings and receipts are local to each character.

## Find a reward

- **Wallet** shows the current character's currencies and inventory tokens. Gold marks a balance at the configured cap warning. Select **Rewards** beside a currency to see its uses. **Affordable unlocks** prioritizes currencies near cap and wishlisted items. It only suggests confirmed missing unlocks with enough currency and no copy in the four main bags.
- **Rewards** searches by item, store, NPC or zone. Select the ownership label to inspect the offer. **Missing unlocks** requires a known unlock state. **Almost affordable** means at least 80% of each payment. A held item and a permanent unlock are tracked separately. Unknown ownership stays unknown. **Next offer** changes the price or shop and **Next** cycles through its known vendors.
- Check required quests, ranks, seasonal availability and the live vendor price in game. Affordability only checks amounts. Map and flag buttons require a known location. The nearest aetheryte is an estimate on the same map.
- Item buttons can open Goals, the Workshop recipe browser, Glamour or Atlas. On a token offer, **Copy ID and open Farms** copies the payment item ID to the clipboard and opens Farms. Paste the ID into the active farm's exchange settings and enter the displayed cost. Opening a companion never starts production or shopping.

## Approve a purchase

1. Add a single-payment offer to a shopping list. Set the number of **items**, a cumulative spending limit, and the amount to keep in your wallet. A one-time order subtracts previously verified purchases. Maintain stock subtracts the current bag count. Partial spending requires explicitly enabling the option. Quantities must match the vendor's bundle size.
2. Visit the vendor and open the relevant shop tab yourself. Choose **Review** and check the exact quote. **Submit once** can request a single native purchase at a matching ordinary gil shop or a supported scrip exchange. It requires an unambiguous live row, one item per unit, sufficient space and an exact payment. It never accepts a separate game prompt. Confirm any required prompt yourself after reading it.
3. **Verify manual** starts a 45-second observation window. Make exactly one matching transaction in game. This mode only compares the inventory and currency changes. Avoid moving items or spending currency elsewhere during verification.
4. Every purchase requires review by default. To authorize a list at one vendor, change **Settings → Purchase confirmation** to **Approve list**, then review and approve that specific run. The plugin checks each enabled outstanding row again, in order, and attempts at most one transaction per row. A changed vendor, unavailable row, insufficient funds or missing receipt stops the run. A new run requires new approval. Workshop requests always need individual review.
5. **History** records the actual item and payment changes. Use `/sexchange stop` to cancel a request and stop the list. This cannot withdraw an action already sent to the game. Cancel any remaining game dialog separately. An interrupted delivery blocks the same item until you check the game balances and acknowledge the entry in History. Check list totals before ordering again.

## Appraisals and Workshop

Open **Appraisals** to compare collectability thresholds, payouts, carried items and available scrip capacity. All applicable carried tiers must fit under a known cap. The appraiser must be open. For **Submit once**, select the exact item in the game first. Native submission additionally requires an exact localized selection, a matching appraiser event and only eligible copies of this one collectable type in the four bags. If these checks fail, review the item and use **Verify manual**. Each receipt requires one less item and a matching positive scrip gain. No items are discarded.

The client supplies the catalog through Lumina sheets for gil, special, Grand Company and collectable shops. The currency manager and inventory supply balances. Shop and unlock details vary by client version. Missing mappings, dynamic or special-event stock, incomplete NPC routes and unknown currency caps may restrict coverage. HQ inputs, compound costs and multi-reward bundles are for reference. There is no automatic movement or NPC menu navigation. Native vendor and appraiser behavior requires validation in game after API or game updates.

## Local APIs

- `Sentinel.SentinelExchange.Summary.v1` returns a compact status string for Hub.
- `Sentinel.SentinelExchange.Lookup.v1` takes a native item ID as `uint`, opens the reward browser and returns whether the command was accepted.
- `Sentinel.SentinelExchange.Order.v1` accepts and returns a JSON string on the framework thread. It requires an active character. Allow the game data index to finish loading first. Read requests never authorize a purchase.

| Op | Inputs | Result |
| --- | --- | --- |
| search | Optional Item, Search, Shop, Currency, Territory, Offset | Total and Rows with single-payment offers, vendor identity, location, Cost, Yield, Held, Owned, Balance and Cap |
| appraisals | Item | Rows with Shop, Currency, Low, Mid, High, First, Second and Third |
| balance | Currency | Balance and nullable Cap |
| buy | Unique GUID Id, Item, Currency, Shop, Quantity, exact total Limit, optional Reserve | Pending review or refusal |
| turnin | Unique GUID Id, Item, Currency, Shop, Quantity of 1, optional MinRating | Pending review or refusal |
| status, cancel | Existing GUID Id | Current or terminal receipt |

A request can move from Accepted to Purchasing or TurningIn and then Completed. Refusals include InsufficientCurrency, CurrencyCapped, InventoryFull, VendorUnavailable, Cancelled and Failed. Check Id, Status, Review, Quantity, Spent and Earned before advancing. Reuse the original Id to query or cancel uncertain work. Exchange persists accepted requests before dispatch, holds the shared Sentinel activity lease during verification and never replays an interrupted action. Never retry an uncertain delivery with a fresh ID.

## Build and check

Use .NET 10 and the Dalamud API 15 development libraries on Windows. Set `DALAMUD_HOME` for a nonstandard location.

```sh
python .github/package.py prepare
dotnet restore tests/Tests.csproj --locked-mode
dotnet build tests/Tests.csproj -c Release --no-restore
dotnet run --project tests/Tests.csproj -c Release --no-build
python .github/package.py check
```

Tests exercise synthetic offers, cap and reserve boundaries, ownership, quantity limits, duplicate requests, interrupted transactions, character isolation and native ImGui rendering. In game, first compare a small gil purchase, a single scrip purchase and a single appraisal with the native shop and receipt. Test wrong tabs, a full inventory, a cap boundary, an interrupted request and switching characters. Validate the map flag and companion buttons before approving a list.

Technical references include [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs), [GatherBuddy Reborn's appraiser UI observations](https://github.com/FFXIV-CombatReborn/GatherBuddyReborn) and [ADS shop protocol notes](https://github.com/McVaxius/ADS/blob/main/docs/SHOP_PURCHASING.md). Exchange has no runtime dependency on those plugins.
