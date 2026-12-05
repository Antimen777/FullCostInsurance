# Building

## Structure

```
insurance_mod/
  FullCostInsurance-1.0.0-SPT-4.1.x.zip   ready-to-install package for the server root
  release/FullCostInsurance/              package contents without the user/mods structure
  src/FullCostInsurance/
    FullCostInsurance.csproj              net10.0, SPTushonka.* 4.1.2 packages + Lib.Harmony 2.4.3
    FullCostInsurance.cs                  mod metadata + calculator + Harmony postfix
```

The mod has no config: its behaviour is singular (add soft inserts
to the armor/helmet price), there is nothing to configure.

## Building the DLL

Requires the .NET SDK 10:

```bash
cd src/FullCostInsurance
dotnet build -c Release
# output: bin/Release/net10.0/FullCostInsurance.dll
```

`0Harmony.dll` from the Lib.Harmony 2.4.3 package must be placed in the release folder
next to the DLL (after building any project with that package, it is located
in that project's `bin`).

## Version notes

- For the 4.1 branch, the SPTushonka.* packages are published on nuget.org only up to 4.1.2;
  the 4.1.6 server binds the mod to its own newer assemblies when loading it.
  All APIs used (`InsuranceService.GetRoublePriceToInsureItemWithTrader`,
  `ItemHelper.GetStaticItemPrice`, `ItemHelper.IsSoftInsertId`,
  `TraderHelper.GetLoyaltyLevel`, `IOnLoad`) are unchanged in 4.1.6 — verified
  by an end-to-end test on a real server.
- **Lib.Harmony must be 2.4.3+**: 2.3.3 crashes on .NET 10
  (`Cannot create an instance of System.Reflection.Emit.LocalBuilder`)
  when applying the patch.

## Verification

1. Calculator unit harness: armor with inserts and a plate (inserts are
   counted, the plate is not — it is a separate entry), weapon with attachments
   (root only — attachments are insured as separate entries), helmet with an insert,
   bare magazine; charisma discount (levels 0/5/51, progress boundary);
   + registration of the Harmony postfix on the SPT method.
2. End-to-end test on the 4.1.6 server via the real API
   (`/client/insurance/items/list/cost`), Edge of Darkness profile,
   Prapor LL1 (stock coefficient of the test database 16%):
   PACA with inserts 211 ₽ (vanilla) → 4203 ₽ (mod); AK-74M — 4189 ₽ as in
   vanilla, while full weapon insurance as a list of "root + 8 attachment entries" gives
   5734 ₽ — the exact sum of vanilla prices across entries (without double
   counting); a rig with contents — unchanged (3812 ₽). With charisma level 5
   in the profile: PACA 4181 ₽, AK-74M 4168 ₽ (discount applied by the server).
