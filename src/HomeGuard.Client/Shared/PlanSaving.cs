using HomeGuard.Client.Services;

namespace HomeGuard.Client.Common;

public static class PlanSaving
{
    /// <summary>
    /// Saves the first plan of a contract. Instalments already paid become the opening
    /// position, cut off at the due date of the first unpaid one — the plan itself keeps
    /// the original first date and the full count, as printed on the paperwork.
    /// </summary>
    public static async Task<bool> SaveFirstPlanAsync(
        this ContractApiClient api, Guid contractId, ContractKind kind,
        PlanFormModel plan, DateOnly startDate, OpeningPositionDto? existing)
    {
        if (plan.InstallmentAmount is not { } amount) return false;

        var first = plan.FirstDate(startDate);
        var paid  = plan.AlreadyPaid ?? 0;

        if (paid > 0)
        {
            // What the household recorded earlier is kept while the count it belongs to is.
            var unchanged = existing?.InstallmentsPaid == paid ? existing : null;
            var opening = await api.SetOpeningAsync(contractId, new SetOpeningDto(
                first.AddMonths(paid * plan.IntervalMonths), paid,
                unchanged?.AmountPaid ?? paid * amount,
                unchanged?.RemainingBalance));
            if (opening is null) return false;
        }
        else if (existing is { InstallmentsPaid: > 0 })
        {
            if (!await api.ClearOpeningAsync(contractId)) return false;
        }

        var loanLike = kind is ContractKind.Loan or ContractKind.Lease;
        var revision = await api.AddRevisionAsync(contractId, new AddRevisionDto(
            EffectiveFrom:      first,
            Reason:             RevisionReason.Initial,
            FirstDueDate:       first,
            IntervalMonths:     plan.IntervalMonths,
            InstallmentAmount:  amount,
            InstallmentCount:   plan.InstallmentCount,
            RemainingPrincipal: loanLike ? plan.Principal : null,
            AnnualInterestRate: loanLike ? plan.AnnualInterestRate : null,
            ResidualAmount:     kind == ContractKind.Lease ? plan.ResidualAmount : null,
            ResidualDueDate:    kind == ContractKind.Lease ? plan.ResidualDueDate : null));

        return revision is not null;
    }
}
