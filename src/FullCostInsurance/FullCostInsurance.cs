using System.Reflection;
using FullCostInsurance;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Services.Commerce;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;

namespace FullCostInsurance;

/// <summary>
///     Soft-insert insurance pricing for SPT 4.1.6.
///
///     The insurance client lists every insurable item individually — weapon
///     attachments, magazines, armor plates and so on are separate entries,
///     each already priced correctly by vanilla SPT. The one exception is
///     soft armor inserts (soft_armor_front, helmet_top, collar, ...): they
///     never appear as separate insurance entries, the server even marks them
///     insured for free (InsuranceController.InsureSoftInserts) and they come
///     back together with the armor — but vanilla charges nothing for them,
///     while live EFT includes them in the armor's insurance price.
///
///     This mod postfixes InsuranceService.GetRoublePriceToInsureItemWithTrader
///     and recomputes the same vanilla formula (handbook price x trader
///     loyalty insurance coefficient, rounded up) over the item plus its soft
///     inserts, then applies the Charisma insurance discount (-0.1% per
///     skill level) that the client already assumes is included in the
///     server price but stock SPT never actually applies. Nothing else is
///     touched: no config, no database edits, trader coefficients, return
///     times/chances stay exactly as the server has them.
/// </summary>
public sealed record FullCostInsuranceMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.antimen.fullcostinsurance";
    public string Name { get; init; } = "Full-Cost Insurance";
    public string Author { get; init; } = "svm-eft13";
    public List<string>? Contributors { get; init; } = [];
    public Version Version { get; init; } = new("1.0.0");
    public Range SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; } = false;
    public List<string>? Incompatibilities { get; init; } = [];
    public Dictionary<string, Range>? ModDependencies { get; init; } = [];
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}

[Injectable(TypePriority = OnLoadOrder.Preload + 2)]
public sealed class FullCostInsuranceLoad(
    ISptLogger<FullCostInsuranceLoad> logger,
    ItemHelper itemHelper,
    TraderHelper traderHelper
) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            InsurancePricePatch.ItemHelper = itemHelper;
            InsurancePricePatch.TraderHelper = traderHelper;
            InsurancePricePatch.LogWarning = text => logger.Warning(text);

            var original = typeof(InsuranceService).GetMethod(
                nameof(InsuranceService.GetRoublePriceToInsureItemWithTrader),
                BindingFlags.Public | BindingFlags.Instance
            );
            if (original is null)
            {
                logger.Warning(
                    "[FullCostInsurance] InsuranceService.GetRoublePriceToInsureItemWithTrader not found " +
                    "(unexpected SPT version), vanilla insurance pricing kept."
                );
                return Task.CompletedTask;
            }

            new Harmony("com.antimen.fullcostinsurance").Patch(
                original,
                postfix: new HarmonyMethod(typeof(InsurancePricePatch), nameof(InsurancePricePatch.Postfix))
            );
            logger.Success(
                "[FullCostInsurance] Insurance premiums now include soft inserts (armor/helmets) " +
                "and the Charisma discount, as in live EFT."
            );
        }
        catch (Exception ex)
        {
            // Never take the whole server down over insurance pricing.
            logger.Warning($"[FullCostInsurance] Failed to apply the insurance price patch: {ex.Message}. Vanilla insurance pricing kept.");
        }

        return Task.CompletedTask;
    }
}

public static class InsurancePriceCalculator
{
    /// <summary>
    ///     Handbook price of the item plus its soft armor inserts (direct
    ///     children in soft-insert slots — the same set the server marks
    ///     insured in InsuranceController.InsureSoftInserts). Every other
    ///     attached item is a separate insurance entry in the client and is
    ///     priced on its own, so it must not be added here.
    /// </summary>
    public static double CalculateFullPrice(
        IEnumerable<Item> inventoryItems,
        Item root,
        Func<MongoId, double> priceOf,
        Func<string?, bool> isSoftInsertSlot
    )
    {
        var total = priceOf(root.Template);
        foreach (var item in inventoryItems)
        {
            if (item.ParentId == root.Id.ToString() && isSoftInsertSlot(item.SlotId))
            {
                total += priceOf(item.Template);
            }
        }

        return total;
    }

    /// <summary>
    ///     Charisma insurance discount: -0.1% per skill level (skill level is
    ///     progress / 100), truncated — the same formula the server itself
    ///     uses for operational-task replacement costs. Level 0 keeps the
    ///     premium unchanged.
    /// </summary>
    public static double ApplyCharismaDiscount(double premium, double charismaProgress)
    {
        var charismaLevel = Math.Truncate(charismaProgress / 100d);
        if (charismaLevel <= 0)
        {
            return premium;
        }

        return Math.Max(Math.Floor(premium * (1 - charismaLevel * 0.001d)), 1);
    }
}

public static class InsurancePricePatch
{
    internal static ItemHelper? ItemHelper;
    internal static TraderHelper? TraderHelper;
    internal static Action<string>? LogWarning;
    private static bool _errorLogged;

    /// <summary>
    ///     Postfix for InsuranceService.GetRoublePriceToInsureItemWithTrader.
    ///     Two live-EFT corrections on top of the vanilla result:
    ///     1. armor/helmets are priced together with their soft inserts;
    ///     2. the Charisma discount (-0.1% per skill level) is applied to
    ///     every premium. The game client already assumes the price it gets
    ///     from the server includes the Charisma discount (it reconstructs
    ///     the struck-through "old price" from it), but stock SPT never
    ///     applies the discount server-side, so the displayed discount is
    ///     fictional. Applying it here makes the displayed price, the
    ///     struck-through price and the charged amount all agree, as in live.
    ///     Any irregularity keeps the original vanilla result untouched.
    /// </summary>
    public static void Postfix(PmcData? pmcData, Item inventoryItem, MongoId traderId, ref double __result)
    {
        try
        {
            if (ItemHelper is null || TraderHelper is null || pmcData is null)
            {
                return;
            }

            var premium = __result;

            // 1. Soft inserts (armor/helmets only; everything else is a
            // separate insurance entry in the client and already priced).
            var items = pmcData.Inventory?.Items;
            if (items is not null)
            {
                var fullPrice = InsurancePriceCalculator.CalculateFullPrice(
                    items,
                    inventoryItem,
                    tpl => ItemHelper.GetStaticItemPrice(tpl),
                    slotId => slotId is not null && ItemHelper.IsSoftInsertId(slotId.ToLowerInvariant())
                );
                var rootPrice = ItemHelper.GetStaticItemPrice(inventoryItem.Template);
                var coefficient = TraderHelper.GetLoyaltyLevel(traderId, pmcData)?.InsurancePriceCoefficient;
                if (fullPrice > rootPrice && coefficient is not null)
                {
                    premium = Math.Max(Math.Ceiling(fullPrice * (coefficient.Value / 100d)), 1);
                }
            }

            // 2. Charisma discount on every premium.
            var charismaProgress = pmcData.GetSkillFromProfile(SkillTypes.Charisma)?.Progress ?? 0;
            __result = InsurancePriceCalculator.ApplyCharismaDiscount(premium, charismaProgress);
        }
        catch (Exception ex)
        {
            if (!_errorLogged)
            {
                _errorLogged = true;
                LogWarning?.Invoke($"[FullCostInsurance] Insurance price calculation failed once ({ex.Message}); vanilla prices are kept.");
            }
        }
    }
}
