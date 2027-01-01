using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;
namespace TaxPlanner.Domain.Planning;

public static class HikeSolver
{
    private static readonly SalaryComponentCode[] BalancerFallbackOrder =
    [
        SalaryComponentCode.Basket,
        SalaryComponentCode.Hra,
        SalaryComponentCode.OtherCash,
        SalaryComponentCode.Basic,
    ];

    /// <summary>Selects the current employer's latest salary period, falling back to the latest overall period if all are marked previous.</summary>
    public static SalaryPeriod? SelectBaselinePeriod(IReadOnlyList<SalaryPeriod> periods) =>
        periods
            .Where(p => !p.IsPreviousEmployer)
            .OrderByDescending(p => p.StartDate)
            .FirstOrDefault()
        ?? periods.OrderByDescending(p => p.StartDate).FirstOrDefault();

    /// <summary>Replaces <paramref name="baselinePeriod"/> with <paramref name="revisedPeriod"/> (split at <paramref name="effectiveDate"/> if mid-period) while keeping all other periods intact.</summary>
    public static List<SalaryPeriod> ReplacePeriod(
        IReadOnlyList<SalaryPeriod> allPeriods,
        SalaryPeriod baselinePeriod,
        SalaryPeriod revisedPeriod,
        DateOnly? effectiveDate)
    {
        var otherPeriods = allPeriods.Where(p => !ReferenceEquals(p, baselinePeriod)).ToList();
        if (otherPeriods.Count == allPeriods.Count)
        {
            var removed = false;
            otherPeriods = [];
            foreach (var p in allPeriods)
            {
                if (!removed && p == baselinePeriod)
                {
                    removed = true;
                    continue;
                }
                otherPeriods.Add(p);
            }
        }

        var result = new List<SalaryPeriod>(otherPeriods);
        if (effectiveDate.HasValue && effectiveDate.Value > baselinePeriod.StartDate)
        {
            var eff = effectiveDate.Value;
            if (baselinePeriod.EndDate is null || eff <= baselinePeriod.EndDate.Value)
            {
                result.Add(baselinePeriod with { EndDate = eff.AddDays(-1) });
                result.Add(revisedPeriod with { StartDate = eff });
            }
            else
            {
                result.Add(baselinePeriod);
            }
        }
        else
        {
            result.Add(revisedPeriod);
        }

        return result;
    }

    public static HikeScenarioResult Solve(
        TaxCalculationInput baselineInput,
        SalaryPeriod baselinePeriod,
        HikeScenarioRequest request)
    {
        var rule = baselineInput.RuleProfile;
        var taxYear = TaxYear.Parse(baselineInput.TaxYear);

        // Always annualise the baseline period so partial-year periods (e.g. Oct–Mar) are scaled accurately.
        var fullYearBaseline = baselinePeriod with { StartDate = taxYear.StartDate, EndDate = taxYear.EndDate };
        var baselineSummary = SalaryCalculator.SummarizePeriods(baselineInput.TaxYear, [fullYearBaseline], rule);
        var baselineTax = TaxEngine.Compare(baselineInput);

        var basic = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.Basic);
        var basket = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.Basket);
        var hra = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.Hra);
        var otherCash = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.OtherCash);
        var employerPf = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.EmployerPf);
        var gratuity = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.Gratuity);
        var employerNps = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.EmployerNps);
        var employeePf = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.EmployeePf);
        var superann = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.Superannuation);
        var otherCtc = SalaryCalculator.SumComponent(baselinePeriod, SalaryComponentCode.OtherCtc);

        var warnings = new List<ValidationWarning>();

        var overrides = request.FixedOrOverrideAmounts ?? new Dictionary<SalaryComponentCode, decimal>();
        bool IsLocked(SalaryComponentCode code) => overrides.ContainsKey(code);

        var factor = request.Basis == HikeBasis.BaseSalary
            ? (request.TargetAmount.HasValue && baselineSummary.BaseSalaryGross > 0m
                ? request.TargetAmount.Value / baselineSummary.BaseSalaryGross
                : 1m + ((request.HikePercent ?? 0m) / 100m))
            : (request.TargetAmount.HasValue && baselineSummary.AnnualCtc > 0m
                ? request.TargetAmount.Value / baselineSummary.AnnualCtc
                : 1m + ((request.HikePercent ?? 0m) / 100m));

        var newBasic = IsLocked(SalaryComponentCode.Basic) ? overrides[SalaryComponentCode.Basic] : RoundingHelper.RoundRupee(basic * factor);
        var newBasket = IsLocked(SalaryComponentCode.Basket) ? overrides[SalaryComponentCode.Basket] : RoundingHelper.RoundRupee(basket * factor);
        var newHra = IsLocked(SalaryComponentCode.Hra) ? overrides[SalaryComponentCode.Hra] : RoundingHelper.RoundRupee(hra * factor);
        var newOtherCash = IsLocked(SalaryComponentCode.OtherCash) ? overrides[SalaryComponentCode.OtherCash] : RoundingHelper.RoundRupee(otherCash * factor);
        var newGratuity = IsLocked(SalaryComponentCode.Gratuity) ? overrides[SalaryComponentCode.Gratuity] : RoundingHelper.RoundRupee(gratuity * factor);
        var newEmployerNps = IsLocked(SalaryComponentCode.EmployerNps) ? overrides[SalaryComponentCode.EmployerNps] : RoundingHelper.RoundRupee(employerNps * factor);
        var newSuperann = IsLocked(SalaryComponentCode.Superannuation) ? overrides[SalaryComponentCode.Superannuation] : RoundingHelper.RoundRupee(superann * factor);
        var newOtherCtc = IsLocked(SalaryComponentCode.OtherCtc) ? overrides[SalaryComponentCode.OtherCtc] : RoundingHelper.RoundRupee(otherCtc * factor);

        decimal RecalculatePf(decimal oldPf, decimal newScaledPf, decimal oldBasicForPf, decimal newBasicForPf)
        {
            if (baselinePeriod.PfMode != PfCalculationMode.StatutoryCeiling)
                return newScaledPf;

            var oldCap = SalaryCalculator.CalculateAnnualEmployerPf(oldBasicForPf, PfCalculationMode.StatutoryCeiling, baselinePeriod.PfRate, rule);
            var voluntaryAboveCap = Math.Max(0m, oldPf - oldCap);
            var newCap = SalaryCalculator.CalculateAnnualEmployerPf(newBasicForPf, PfCalculationMode.StatutoryCeiling, baselinePeriod.PfRate, rule);
            return newCap + voluntaryAboveCap;
        }

        var newEmployerPf = IsLocked(SalaryComponentCode.EmployerPf)
            ? overrides[SalaryComponentCode.EmployerPf]
            : RecalculatePf(employerPf, RoundingHelper.RoundRupee(employerPf * factor), basic, newBasic);
        var newEmployeePf = IsLocked(SalaryComponentCode.EmployeePf)
            ? overrides[SalaryComponentCode.EmployeePf]
            : RecalculatePf(employeePf, RoundingHelper.RoundRupee(employeePf * factor), basic, newBasic);

        void ApplyBalanceDelta(SalaryComponentCode target, decimal delta)
        {
            switch (target)
            {
                case SalaryComponentCode.Basket: newBasket += delta; break;
                case SalaryComponentCode.Hra: newHra += delta; break;
                case SalaryComponentCode.Basic: newBasic += delta; break;
                case SalaryComponentCode.OtherCash: newOtherCash += delta; break;
            }
        }

        decimal GetComponentValue(SalaryComponentCode target) => target switch
        {
            SalaryComponentCode.Basket => newBasket,
            SalaryComponentCode.Hra => newHra,
            SalaryComponentCode.Basic => newBasic,
            SalaryComponentCode.OtherCash => newOtherCash,
            _ => 0m,
        };

        SalaryComponentCode? ResolveBalancer(SalaryComponentCode preferred)
        {
            if (BalancerFallbackOrder.Contains(preferred) && !IsLocked(preferred))
                return preferred;

            foreach (var candidate in BalancerFallbackOrder)
            {
                if (!IsLocked(candidate))
                    return candidate;
            }
            return null;
        }

        var preferredBalancer = request.BalancingComponent ?? SalaryComponentCode.Basket;
        if (request.ComponentMode == ComponentMode.Proportional && overrides.Count == 0)
        {
            var targetCtc = request.Basis == HikeBasis.Ctc && request.TargetAmount.HasValue
                ? request.TargetAmount.Value
                : RoundingHelper.RoundRupee(baselineSummary.AnnualCtc * factor);
            var roundedSum = newBasic + newBasket + newHra + newOtherCash + newEmployerPf + newGratuity + newEmployerNps + newSuperann + newOtherCtc;
            var drift = targetCtc - roundedSum;
            if (drift != 0m)
            {
                var balancer = ResolveBalancer(preferredBalancer);
                if (balancer.HasValue)
                    ApplyBalanceDelta(balancer.Value, drift);
            }

            if (request.HikePercent.HasValue)
            {
                warnings.Add(new ValidationWarning(
                    "ProportionalBasisNote",
                    WarningSeverity.Info,
                    "With proportional scaling and no locked components, applying the same % on Base Salary or CTC yields the same result (apart from ₹1 rounding)."));
            }
        }
        else if (request.Basis == HikeBasis.Ctc)
        {
            var targetCtc = request.TargetAmount ?? RoundingHelper.RoundRupee(baselineSummary.AnnualCtc * factor);
            var currentTotal = newBasic + newBasket + newHra + newOtherCash + newEmployerPf + newGratuity + newEmployerNps + newSuperann + newOtherCtc;
            var delta = targetCtc - currentTotal;
            if (delta != 0m)
            {
                var balancer = ResolveBalancer(preferredBalancer);
                if (balancer is null)
                {
                    warnings.Add(new ValidationWarning(
                        "NoFreeBalancingComponent",
                        WarningSeverity.Warning,
                        string.Create(IndianFormat.Culture, $"All cash balancing components are locked; revised CTC (₹{currentTotal:N0}) differs from target CTC (₹{targetCtc:N0}) by ₹{delta:N0}.")));
                }
                else
                {
                    if (balancer.Value != preferredBalancer)
                    {
                        warnings.Add(new ValidationWarning(
                            "BalancerSubstituted",
                            WarningSeverity.Info,
                            $"Preferred balancing component '{preferredBalancer}' is locked; balanced target CTC delta into '{balancer.Value}' instead."));
                    }

                    ApplyBalanceDelta(balancer.Value, delta);

                    // If balancing adjusted Basic under StatutoryCeiling mode, keep PF cap accurate and re-absorb the small delta.
                    if (balancer.Value == SalaryComponentCode.Basic && baselinePeriod.PfMode == PfCalculationMode.StatutoryCeiling)
                    {
                        var pfBefore = newEmployerPf;
                        if (!IsLocked(SalaryComponentCode.EmployerPf))
                            newEmployerPf = RecalculatePf(employerPf, newEmployerPf, basic, newBasic);
                        if (!IsLocked(SalaryComponentCode.EmployeePf))
                            newEmployeePf = RecalculatePf(employeePf, newEmployeePf, basic, newBasic);
                        var pfDiff = newEmployerPf - pfBefore;
                        if (pfDiff != 0m)
                            ApplyBalanceDelta(balancer.Value, -pfDiff);
                    }

                    if (GetComponentValue(balancer.Value) < 0m)
                    {
                        warnings.Add(new ValidationWarning(
                            "NegativeComponentBalance",
                            WarningSeverity.Error,
                            string.Create(IndianFormat.Culture, $"Solving backwards to target CTC ₹{targetCtc:N0} produced a negative value in balancing component '{balancer.Value}'.")));
                    }
                }
            }
        }

        var targets = new Dictionary<SalaryComponentCode, decimal>
        {
            [SalaryComponentCode.Basic] = newBasic,
            [SalaryComponentCode.Basket] = newBasket,
            [SalaryComponentCode.Hra] = newHra,
            [SalaryComponentCode.OtherCash] = newOtherCash,
            [SalaryComponentCode.EmployerPf] = newEmployerPf,
            [SalaryComponentCode.Gratuity] = newGratuity,
            [SalaryComponentCode.EmployerNps] = newEmployerNps,
            [SalaryComponentCode.EmployeePf] = newEmployeePf,
            [SalaryComponentCode.Superannuation] = newSuperann,
            [SalaryComponentCode.OtherCtc] = newOtherCtc,
        };

        var revisedPeriod = RebuildPeriodPreservingComponents(baselinePeriod, targets);
        var effectivePeriods = ReplacePeriod(baselineInput.SalaryPeriods, baselinePeriod, revisedPeriod, request.EffectiveDate);

        var fullYearRevised = revisedPeriod with { StartDate = taxYear.StartDate, EndDate = taxYear.EndDate };
        var revisedSummary = SalaryCalculator.SummarizePeriods(baselineInput.TaxYear, [fullYearRevised], rule);
        var scenarioInput = baselineInput with
        {
            SalaryPeriods = effectivePeriods,
            BonusItems = request.Bonuses ?? baselineInput.BonusItems
        };
        var taxResult = TaxEngine.Compare(scenarioInput);

        warnings.AddRange(taxResult.SharedWarnings.Where(w => warnings.All(e => e.Code != w.Code)));

        var baseChange = revisedSummary.BaseSalaryGross - baselineSummary.BaseSalaryGross;
        var basePct = baselineSummary.BaseSalaryGross > 0m ? (baseChange / baselineSummary.BaseSalaryGross) * 100m : 0m;
        var ctcChange = revisedSummary.AnnualCtc - baselineSummary.AnnualCtc;
        var ctcPct = baselineSummary.AnnualCtc > 0m ? (ctcChange / baselineSummary.AnnualCtc) * 100m : 0m;

        var baseBest = baselineTax.RecommendedRegime == TaxRegime.New ? baselineTax.NewRegime : baselineTax.OldRegime;
        var scenBest = taxResult.RecommendedRegime == TaxRegime.New ? taxResult.NewRegime : taxResult.OldRegime;

        var annualInc = scenBest.AnnualTakeHome - baseBest.AnnualTakeHome;
        var monthlyInc = annualInc / 12m;
        var incTax = scenBest.TotalTaxRounded - baseBest.TotalTaxRounded;
        var effPostTaxHikePct = baseBest.AnnualTakeHome > 0m ? (annualInc / baseBest.AnnualTakeHome) * 100m : 0m;

        var effectiveMonthCount = taxYear.Months.Count(m =>
        {
            var active = SalaryCalculator.FindActivePeriod(effectivePeriods, m.Year, m.Month);
            return active is not null && active.StartDate == (request.EffectiveDate.HasValue && request.EffectiveDate.Value > baselinePeriod.StartDate ? request.EffectiveDate.Value : revisedPeriod.StartDate)
                && active.EmployerName == revisedPeriod.EmployerName
                && ReferenceEquals(active.Components, revisedPeriod.Components);
        });
        if (effectiveMonthCount <= 0)
            effectiveMonthCount = 12;

        // Post-effective monthly increment compares full-year baseline vs full-year revised so mid-year hikes don't look artificially halved.
        decimal postEffectiveMonthlyInc;
        if (effectiveMonthCount < 12)
        {
            var fullYearBaseInput = baselineInput with { SalaryPeriods = [fullYearBaseline] };
            var fullYearScenInput = baselineInput with
            {
                SalaryPeriods = [fullYearRevised],
                BonusItems = request.Bonuses ?? baselineInput.BonusItems
            };
            var fyBaseTax = TaxEngine.Compare(fullYearBaseInput);
            var fyScenTax = TaxEngine.Compare(fullYearScenInput);
            var fyBaseBest = fyBaseTax.RecommendedRegime == TaxRegime.New ? fyBaseTax.NewRegime : fyBaseTax.OldRegime;
            var fyScenBest = fyScenTax.RecommendedRegime == TaxRegime.New ? fyScenTax.NewRegime : fyScenTax.OldRegime;
            postEffectiveMonthlyInc = RoundingHelper.RoundRupee((fyScenBest.AnnualTakeHome - fyBaseBest.AnnualTakeHome) / 12m);
        }
        else
        {
            postEffectiveMonthlyInc = RoundingHelper.RoundRupee(monthlyInc);
        }

        return new HikeScenarioResult(
            request.Name,
            baselineSummary,
            baselineTax,
            revisedPeriod,
            revisedSummary,
            baseChange,
            Math.Round(basePct, 2),
            ctcChange,
            Math.Round(ctcPct, 2),
            taxResult,
            annualInc,
            RoundingHelper.RoundRupee(monthlyInc),
            incTax,
            Math.Round(effPostTaxHikePct, 2),
            warnings,
            effectiveMonthCount,
            postEffectiveMonthlyInc);
    }

    private static SalaryPeriod RebuildPeriodPreservingComponents(
        SalaryPeriod baselinePeriod,
        Dictionary<SalaryComponentCode, decimal> targets)
    {
        var updated = new List<SalaryComponent>(baselinePeriod.Components.Count);
        var grouped = baselinePeriod.Components
            .Select((component, index) => (component, index))
            .GroupBy(x => x.component.Code)
            .ToDictionary(g => g.Key, g => g.Select(x => x.index).ToList());

        var newAmounts = new decimal[baselinePeriod.Components.Count];
        foreach (var (code, indices) in grouped)
        {
            var target = targets.TryGetValue(code, out var t) ? t : baselinePeriod.Components.Where(c => c.Code == code).Sum(c => c.AnnualAmount);
            if (indices.Count == 1)
            {
                newAmounts[indices[0]] = target;
                continue;
            }

            var oldSum = indices.Sum(i => baselinePeriod.Components[i].AnnualAmount);
            if (oldSum <= 0m)
            {
                newAmounts[indices[0]] = target;
                continue;
            }

            decimal running = 0m;
            for (var k = 0; k < indices.Count; k++)
            {
                var idx = indices[k];
                if (k == indices.Count - 1)
                {
                    newAmounts[idx] = target - running;
                }
                else
                {
                    var scaled = RoundingHelper.RoundRupee(baselinePeriod.Components[idx].AnnualAmount * (target / oldSum));
                    newAmounts[idx] = scaled;
                    running += scaled;
                }
            }
        }

        for (var i = 0; i < baselinePeriod.Components.Count; i++)
        {
            updated.Add(baselinePeriod.Components[i] with { AnnualAmount = newAmounts[i] });
        }

        foreach (var (code, target) in targets)
        {
            if (grouped.ContainsKey(code) || target == 0m)
                continue;

            updated.Add(CreateDefaultComponent(code, target));
        }

        return baselinePeriod with { Components = updated };
    }

    private static SalaryComponent CreateDefaultComponent(SalaryComponentCode code, decimal amount) => code switch
    {
        SalaryComponentCode.Basic => new(code, "Basic Salary", amount, PaidMonthly: true, Taxable: true, PfBasis: true, HraBasis: true),
        SalaryComponentCode.Basket => new(code, "Basket of Allowances", amount, PaidMonthly: true, Taxable: true),
        SalaryComponentCode.Hra => new(code, "House Rent Allowance (HRA)", amount, PaidMonthly: true, Taxable: true),
        SalaryComponentCode.OtherCash => new(code, "Other Taxable Cash Allowances", amount, PaidMonthly: true, Taxable: true),
        SalaryComponentCode.EmployeePf => new(code, "Employee PF", amount, PaidMonthly: true, Taxable: false),
        SalaryComponentCode.EmployerPf => new(code, "Employer PF", amount, PaidMonthly: false, Taxable: false),
        SalaryComponentCode.Gratuity => new(code, "Gratuity", amount, PaidMonthly: false, Taxable: false),
        SalaryComponentCode.EmployerNps => new(code, "Employer NPS (Sec. 124(1))", amount, PaidMonthly: false, Taxable: false),
        SalaryComponentCode.Superannuation => new(code, "Employer Superannuation", amount, PaidMonthly: false, Taxable: false),
        SalaryComponentCode.OtherCtc => new(code, "Other Non-Cash CTC", amount, PaidMonthly: false, Taxable: false),
        _ => new(code, code.ToString(), amount, PaidMonthly: false, Taxable: false),
    };
}
