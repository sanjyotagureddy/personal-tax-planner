using System.Globalization;
using TaxPlanner.Domain;
using TaxPlanner.Web.Services;

namespace TaxPlanner.Web.ViewModels;

public sealed record HighlightFact(string Label, string Value);

public sealed record ScenarioHighlight(
    string Title,
    string ColorVar,
    string Value,
    string Detail,
    IReadOnlyList<HighlightFact> Facts,
    string Explanation);

public sealed record ScenarioComponentRow(string Label, decimal Current, decimal Revised, string RowClass, string Note);

public sealed class ScenarioPreviewViewModel
{
    public required HikeScenarioResult Result { get; init; }
    public required SalarySummary Baseline { get; init; }
    public required SalarySummary Revised { get; init; }
    public required RegimeTaxResult BaseBest { get; init; }
    public required RegimeTaxResult NewBest { get; init; }
    public required decimal CashRaise { get; init; }
    public required decimal TaxIncrease { get; init; }
    public required decimal EmployeePfIncrease { get; init; }
    public required decimal KeepAmount { get; init; }
    public required decimal KeepShare { get; init; }
    public required decimal TaxShare { get; init; }
    public required decimal PfShare { get; init; }
    public required decimal BarKeepWidth { get; init; }
    public required decimal BarTaxWidth { get; init; }
    public required decimal BarPfWidth { get; init; }
    public required decimal OldTaxJump { get; init; }
    public required decimal NewTaxJump { get; init; }
    public required decimal OldSlabDelta { get; init; }
    public required decimal NewSlabDelta { get; init; }
    public required decimal OldRebateDelta { get; init; }
    public required decimal NewRebateDelta { get; init; }
    public required decimal OldSurchargeDelta { get; init; }
    public required decimal NewSurchargeDelta { get; init; }
    public required decimal OldMarginalReliefDelta { get; init; }
    public required decimal NewMarginalReliefDelta { get; init; }
    public required decimal OldCessDelta { get; init; }
    public required decimal NewCessDelta { get; init; }
    public required decimal OldRoundingDelta { get; init; }
    public required decimal NewRoundingDelta { get; init; }
    public required decimal HraDrop { get; init; }
    public required decimal BonusIncome { get; init; }
    public required decimal BonusDelta { get; init; }
    public required IReadOnlyList<ScenarioHighlight> Highlights { get; init; }
    public required IReadOnlyList<ScenarioComponentRow> ComponentRows { get; init; }

    public static string FormatSigned(decimal val) => (val > 0 ? "+" : "") + FormatInr.Currency(val);

    public static string SignedPct(decimal cur, decimal next) => cur == 0m
        ? "—"
        : (((next - cur) / cur) * 100m).ToString("+#0.00;-#0.00;0.00", CultureInfo.InvariantCulture) + "%";

    public static string SvgNum(decimal v) => v.ToString("F2", CultureInfo.InvariantCulture);

    public static ScenarioPreviewViewModel From(HikeScenarioResult model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var b = model.BaselineSummary;
        var s = model.RevisedSummary;
        var bt = model.BaselineTax;
        var t = model.TaxResult;
        var baseBest = bt.RecommendedRegime == TaxRegime.New ? bt.NewRegime : bt.OldRegime;
        var newBest = t.RecommendedRegime == TaxRegime.New ? t.NewRegime : t.OldRegime;

        var bonusDelta = t.NewRegime.BonusIncome - bt.NewRegime.BonusIncome;
        var cashRaise = model.BaseChangeAmount + bonusDelta;
        var taxIncrease = newBest.TotalTaxRounded - baseBest.TotalTaxRounded;
        var empPfIncrease = s.EmployeePf - b.EmployeePf;
        var keepAmount = model.AnnualPostTaxIncrement;

        var oldTaxJump = t.OldRegime.TotalTaxRounded - bt.OldRegime.TotalTaxRounded;
        var newTaxJump = t.NewRegime.TotalTaxRounded - bt.NewRegime.TotalTaxRounded;
        var oldSlabDelta = t.OldRegime.SlabTax - bt.OldRegime.SlabTax;
        var newSlabDelta = t.NewRegime.SlabTax - bt.NewRegime.SlabTax;
        var oldRebateDelta = (bt.OldRegime.Rebate + bt.OldRegime.RebateMarginalRelief) - (t.OldRegime.Rebate + t.OldRegime.RebateMarginalRelief);
        var newRebateDelta = (bt.NewRegime.Rebate + bt.NewRegime.RebateMarginalRelief) - (t.NewRegime.Rebate + t.NewRegime.RebateMarginalRelief);
        var oldSrDelta = t.OldRegime.Surcharge - bt.OldRegime.Surcharge;
        var newSrDelta = t.NewRegime.Surcharge - bt.NewRegime.Surcharge;
        var oldMrDelta = bt.OldRegime.SurchargeMarginalRelief - t.OldRegime.SurchargeMarginalRelief;
        var newMrDelta = bt.NewRegime.SurchargeMarginalRelief - t.NewRegime.SurchargeMarginalRelief;
        var oldCessDelta = t.OldRegime.Cess - bt.OldRegime.Cess;
        var newCessDelta = t.NewRegime.Cess - bt.NewRegime.Cess;
        var oldRoundDelta = oldTaxJump - (oldSlabDelta + oldRebateDelta + oldSrDelta + oldMrDelta + oldCessDelta);
        var newRoundDelta = newTaxJump - (newSlabDelta + newRebateDelta + newSrDelta + newMrDelta + newCessDelta);

        var hraDrop = bt.OldRegime.HraExemption - t.OldRegime.HraExemption;
        var oldLeadBefore = bt.NewRegime.TotalTaxRounded - bt.OldRegime.TotalTaxRounded;
        var oldLeadAfter = t.NewRegime.TotalTaxRounded - t.OldRegime.TotalTaxRounded;

        var denom = Math.Max(1m, Math.Abs(cashRaise));
        var keepShare = cashRaise > 0 ? Math.Max(0m, keepAmount / denom) : 0m;
        var taxShare = cashRaise > 0 ? Math.Max(0m, taxIncrease / denom) : 0m;
        var pfShare = cashRaise > 0 ? Math.Max(0m, empPfIncrease / denom) : 0m;
        var barTotal = Math.Max(1m, Math.Max(0m, keepAmount) + Math.Max(0m, taxIncrease) + Math.Max(0m, empPfIncrease));

        var highlights = new List<ScenarioHighlight>();
        if (bonusDelta != 0m)
        {
            highlights.Add(new ScenarioHighlight(
                "Bonus changed",
                "var(--forest)",
                FormatSigned(bonusDelta),
                $"{FormatInr.Currency(bt.NewRegime.BonusIncome)} → {FormatInr.Currency(t.NewRegime.BonusIncome)}",
                [
                    new("Baseline bonus", FormatInr.Currency(bt.NewRegime.BonusIncome)),
                    new("Scenario bonus", FormatInr.Currency(t.NewRegime.BonusIncome)),
                    new("Change", FormatSigned(bonusDelta)),
                ],
                "Included in total taxable income, surcharge tier, and marginal relief calculations."));
        }

        if (t.OldRegime.SurchargeRate > bt.OldRegime.SurchargeRate)
        {
            highlights.Add(new ScenarioHighlight(
                "Surcharge triggered (Old)",
                "var(--terra-dark)",
                FormatSigned(oldSrDelta + oldMrDelta),
                $"Crossed {FormatInr.Percent(bt.OldRegime.SurchargeRate, 0)} → {FormatInr.Percent(t.OldRegime.SurchargeRate, 0)} tier",
                [
                    new("Taxable income", $"{FormatInr.Currency(bt.OldRegime.TaxableIncomeRounded)} → {FormatInr.Currency(t.OldRegime.TaxableIncomeRounded)}"),
                    new("Surcharge rate", $"{FormatInr.Percent(bt.OldRegime.SurchargeRate, 0)} → {FormatInr.Percent(t.OldRegime.SurchargeRate, 0)}"),
                    new("Gross surcharge Δ", FormatSigned(oldSrDelta)),
                    new("Marginal relief Δ", FormatSigned(oldMrDelta)),
                    new("Net impact", FormatSigned(oldSrDelta + oldMrDelta)),
                ],
                "Surcharge applies to your entire slab tax once taxable income crosses the threshold, cushion-adjusted by marginal relief."));
        }

        if (t.NewRegime.SurchargeRate > bt.NewRegime.SurchargeRate)
        {
            highlights.Add(new ScenarioHighlight(
                "Surcharge triggered (New)",
                "var(--terra-dark)",
                FormatSigned(newSrDelta + newMrDelta),
                $"Crossed {FormatInr.Percent(bt.NewRegime.SurchargeRate, 0)} → {FormatInr.Percent(t.NewRegime.SurchargeRate, 0)} tier",
                [
                    new("Taxable income", $"{FormatInr.Currency(bt.NewRegime.TaxableIncomeRounded)} → {FormatInr.Currency(t.NewRegime.TaxableIncomeRounded)}"),
                    new("Surcharge rate", $"{FormatInr.Percent(bt.NewRegime.SurchargeRate, 0)} → {FormatInr.Percent(t.NewRegime.SurchargeRate, 0)}"),
                    new("Gross surcharge Δ", FormatSigned(newSrDelta)),
                    new("Marginal relief Δ", FormatSigned(newMrDelta)),
                    new("Net impact", FormatSigned(newSrDelta + newMrDelta)),
                ],
                "Surcharge applies to your entire slab tax once taxable income crosses the threshold, cushion-adjusted by marginal relief."));
        }

        if (oldMrDelta > 1000m)
        {
            highlights.Add(new ScenarioHighlight(
                "Marginal relief lost (Old)",
                "var(--terra-dark)",
                FormatSigned(oldMrDelta),
                $"{FormatInr.Currency(bt.OldRegime.SurchargeMarginalRelief)} → {FormatInr.Currency(t.OldRegime.SurchargeMarginalRelief)}",
                [
                    new("Relief before", FormatInr.Currency(bt.OldRegime.SurchargeMarginalRelief)),
                    new("Relief after", FormatInr.Currency(t.OldRegime.SurchargeMarginalRelief)),
                    new("Extra tax", FormatSigned(oldMrDelta)),
                ],
                "As taxable income rises past the surcharge threshold, the marginal-relief cushion shrinks until full surcharge applies."));
        }

        if (newMrDelta > 1000m)
        {
            highlights.Add(new ScenarioHighlight(
                "Marginal relief lost (New)",
                "var(--terra-dark)",
                FormatSigned(newMrDelta),
                "Less surcharge cushion on raise",
                [
                    new("Relief before", FormatInr.Currency(bt.NewRegime.SurchargeMarginalRelief)),
                    new("Relief after", FormatInr.Currency(t.NewRegime.SurchargeMarginalRelief)),
                    new("Extra tax", FormatSigned(newMrDelta)),
                ],
                "As taxable income rises past the surcharge threshold, the marginal-relief cushion shrinks until full surcharge applies."));
        }

        if (hraDrop > 500m)
        {
            highlights.Add(new ScenarioHighlight(
                "HRA exemption dropped",
                "var(--warn)",
                $"−{FormatInr.Currency(hraDrop)}/yr",
                "Rent fixed while Basic rose",
                [
                    new("Basic change", FormatSigned(s.Basic - b.Basic)),
                    new("HRA exempt before", FormatInr.Currency(bt.OldRegime.HraExemption)),
                    new("HRA exempt after", FormatInr.Currency(t.OldRegime.HraExemption)),
                    new("Lost exemption", $"−{FormatInr.Currency(hraDrop)}/yr"),
                ],
                "Because rent stayed fixed while Basic rose, \"rent − 10% of Basic\" shrank and increased taxable income under Old Regime."));
        }

        if (oldTaxJump > newTaxJump + 1000m)
        {
            var detail = oldLeadBefore > 0 && oldLeadAfter > 0
                ? $"Lead: {FormatInr.Currency(oldLeadBefore)} → {FormatInr.Currency(oldLeadAfter)}"
                : oldLeadBefore > 0 && oldLeadAfter <= 0
                    ? $"Flipped to New by {FormatInr.Currency(Math.Abs(oldLeadAfter))}/yr"
                    : "More tax in Old vs New";
            var leadFact = oldLeadBefore > 0 && oldLeadAfter > 0
                ? new HighlightFact("Old regime lead", $"{FormatInr.Currency(oldLeadBefore)} → {FormatInr.Currency(oldLeadAfter)}/yr")
                : oldLeadBefore > 0 && oldLeadAfter <= 0
                    ? new HighlightFact("Regime flipped", $"New cheaper by {FormatInr.Currency(Math.Abs(oldLeadAfter))}/yr")
                    : new HighlightFact("Difference", FormatSigned(oldTaxJump - newTaxJump));
            highlights.Add(new ScenarioHighlight(
                "Old taxed harder",
                "var(--terra-dark)",
                FormatSigned(oldTaxJump - newTaxJump),
                detail,
                [
                    new("Old Regime tax Δ", FormatSigned(oldTaxJump)),
                    new("New Regime tax Δ", FormatSigned(newTaxJump)),
                    new("Gap (Old − New)", FormatSigned(oldTaxJump - newTaxJump)),
                    leadFact,
                ],
                "The same raise generates higher incremental tax under Old Regime than New Regime."));
        }

        if (s.EmployerNps > 0 && b.EmployerNps == 0)
        {
            highlights.Add(new ScenarioHighlight(
                "Moved to Employer NPS",
                "var(--forest)",
                $"{FormatInr.Currency(s.EmployerNps)}/yr",
                "Tax-free now, locked till retirement",
                [
                    new("Annual NPS", $"{FormatInr.Currency(s.EmployerNps)}/yr"),
                    new("Monthly carve-out", $"{FormatInr.Currency(s.EmployerNps / 12m)}/mo"),
                ],
                "Employer NPS (Sec. 124(1)) lowers taxable income in New Regime but reduces monthly in-hand cash because it is locked in Tier-I NPS."));
        }

        var rows = new ScenarioComponentRow[]
        {
            new("Basic Salary", b.Basic, s.Basic, "", ""),
            new("Basket of Allowances", b.Basket, s.Basket, "", ""),
            new("Wages (Basic + Basket)", b.Wages, s.Wages, "row-highlight", $"{FormatInr.Percent(b.WagesToRemunerationRatio, 1)} → {FormatInr.Percent(s.WagesToRemunerationRatio, 1)} of remun."),
            new("HRA", b.Hra, s.Hra, "", ""),
            new("Base Salary (Gross Cash)", b.BaseSalaryGross, s.BaseSalaryGross, "row-highlight", ""),
            new("Employer PF", b.EmployerPf, s.EmployerPf, "", ""),
            new("Remuneration (Base + PF)", b.Remuneration, s.Remuneration, "", ""),
            new("Gratuity", b.Gratuity, s.Gratuity, "", ""),
            new("Employer NPS (Sec. 124(1))", b.EmployerNps, s.EmployerNps, "", s.EmployerNps > 0 ? "Locked in NPS" : ""),
            new("Annual CTC", b.AnnualCtc, s.AnnualCtc, "row-highlight", ""),
        };

        return new ScenarioPreviewViewModel
        {
            Result = model,
            Baseline = b,
            Revised = s,
            BaseBest = baseBest,
            NewBest = newBest,
            CashRaise = cashRaise,
            TaxIncrease = taxIncrease,
            EmployeePfIncrease = empPfIncrease,
            KeepAmount = keepAmount,
            KeepShare = keepShare,
            TaxShare = taxShare,
            PfShare = pfShare,
            BarKeepWidth = (Math.Max(0m, keepAmount) / barTotal) * 600m,
            BarTaxWidth = (Math.Max(0m, taxIncrease) / barTotal) * 600m,
            BarPfWidth = (Math.Max(0m, empPfIncrease) / barTotal) * 600m,
            OldTaxJump = oldTaxJump,
            NewTaxJump = newTaxJump,
            OldSlabDelta = oldSlabDelta,
            NewSlabDelta = newSlabDelta,
            OldRebateDelta = oldRebateDelta,
            NewRebateDelta = newRebateDelta,
            OldSurchargeDelta = oldSrDelta,
            NewSurchargeDelta = newSrDelta,
            OldMarginalReliefDelta = oldMrDelta,
            NewMarginalReliefDelta = newMrDelta,
            OldCessDelta = oldCessDelta,
            NewCessDelta = newCessDelta,
            OldRoundingDelta = oldRoundDelta,
            NewRoundingDelta = newRoundDelta,
            HraDrop = hraDrop,
            BonusIncome = t.NewRegime.BonusIncome,
            BonusDelta = bonusDelta,
            Highlights = highlights,
            ComponentRows = rows,
        };
    }
}
