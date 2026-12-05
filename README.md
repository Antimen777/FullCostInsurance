# Full-Cost Insurance — a server mod for SPT 4.1.6

Fixes two insurance price discrepancies: **soft armor and helmet inserts**
and the **charisma discount**.

How insurance works in the client: every insurable item is a separate
entry with its own price (weapon attachments, magazines, armor plates, etc.
are sent by the client individually, and vanilla SPT prices them correctly).
The only exception is soft inserts (`soft_armor_front`, `helmet_top`, `collar`,
etc.): they are not a separate entry in insurance, the SPT server even marks
them as insured for free (`InsuranceController.InsureSoftInserts`), and they come
back together with the armor — but vanilla charges **0 ₽** for them, while live EFT
includes their value in the armor's insurance price. This mod adds exactly that
amount — and nothing else.

No `SPT_Data` files are modified; trader coefficients, return time and chance
are not touched. There is no config and none is needed: the mod is either
installed or not.

## What changes

- Armor/helmet premium = `ceil((item handbook price + handbook prices of its
  soft inserts) × trader insurance coefficient / 100)` — the same vanilla
  formula and the same coefficient of your trader and loyalty level.
- **The charisma discount is applied in the calculation**: −0.1% per skill level
  (the same formula the server uses for replacing operational tasks),
  on every insurance entry. In stock SPT the discount is shown only by the
  client — it assumes the server has already returned a discounted price, and
  reconstructs the struck-through "old price" by dividing by (1 − bonus); the server,
  however, charges the price without the discount, i.e. the discount is fake (with charisma 5, PACA at 4203 ₽
  is displayed as "4224 → 4203", while 4203 ₽ is charged with no
  discount at all). With the mod the server returns the price with the discount
  right away: the struck-through price, the final price, and the charged amount
  all match, as in live.
- Everything else is calculated exactly as in vanilla SPT, entry by entry:
  a weapon with attachments under full insurance costs the sum of its parts'
  prices (without double counting), plates are insured as a separate entry,
  as in the client.

Example (PACA Soft Armor with all aramid inserts: 1313 + 24950 =
26263 ₽ base, Prapor LL1, stock coefficient 16%):

| Charisma | Vanilla SPT | With the mod |
|---|---|---|
| 0 | 211 ₽ | **4203 ₽** |
| 5 (−0.5%) | 211 ₽ (screen shows "223 → 211") | **4181 ₽** (screen shows "4203 → 4181") |

## Installation

1. Extract the archive into the SPT server root.
2. Start the server. The log will show:
   `[FullCostInsurance] Insurance premium for armor/helmets now includes soft inserts ...`

The mod folder must contain `FullCostInsurance.dll` and **`0Harmony.dll`** —
the mod patches the price calculation via Harmony, and the library is bundled.

Uninstalling — just remove the `user/mods/FullCostInsurance/` folder; profiles and the
database are not affected.

## Compatibility

- SPT 4.1.x (SptVersion `~4.1.0`), Harmony 2.4.3 on .NET 10.
- Prices are taken from the current handbook: if another mod (SVM with live prices,
  LiveTraderAssorts) changed the handbook prices of inserts, insurance will be calculated from
  the new prices. The coefficient is taken as current for the player's trader/LL.
- On any calculation error, the vanilla price silently remains, and the error is written to
  the log once.
