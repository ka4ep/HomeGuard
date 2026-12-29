using HomeGuard.Application;
using FluentAssertions;
using HomeGuard.Application.Interfaces;
using HomeGuard.Application.Interfaces.Repositories;
using HomeGuard.Application.Services;
using HomeGuard.Domain.Entities;
using HomeGuard.Domain.Enums;
using NSubstitute;
using Xunit;

namespace HomeGuard.Tests.Unit;

/// <summary>What happens to the schedule when a payment is moved or deleted, or the term runs out.</summary>
public sealed class PaymentScheduleChangeTests
{
    private static readonly DateOnly Today = HomeClock.Today;
    private static readonly DateOnly Start = new DateOnly(Today.Year, Today.Month, 1).AddMonths(1);

    private readonly IContractRepository _repo = Substitute.For<IContractRepository>();
    private readonly ContractService _svc;

    public PaymentScheduleChangeTests()
        => _svc = new ContractService(_repo, Substitute.For<IUnitOfWork>());

    private Contract Plan(
        ContractKind kind = ContractKind.Subscription, int? count = null,
        DateOnly? end = null, RenewalMode renewal = RenewalMode.None,
        decimal? residual = null, DateOnly? residualDue = null, decimal? principal = null)
    {
        var c = Contract.Create(kind, "Plan", Start, "EUR", endDate: end, renewal: renewal);
        c.AddRevision(Start, RevisionReason.Initial, Start, 1, 100m, count,
            remainingPrincipal: principal, residualAmount: residual, residualDueDate: residualDue);
        _repo.GetWithDetailsAsync(c.Id, Arg.Any<CancellationToken>()).Returns(c);
        return c;
    }

    private Payment Stored(Contract c, DateOnly due, PaymentKind kind = PaymentKind.Scheduled)
    {
        var p = Payment.CreatePlanned(c.Id, due, 100m, kind);
        c.AddPayment(p);
        _repo.GetPaymentAsync(p.Id, Arg.Any<CancellationToken>()).Returns(p);
        return p;
    }

    private static List<DateOnly> Dates(Contract c, int months = 5)
        => [.. ContractService.BuildSchedule(c, Start, Start.AddMonths(months)).Select(e => e.DueDate)];

    // ── Moving ───────────────────────────────────────────────────────────────

    [Fact]
    public void A_moved_payment_does_not_leave_a_projection_behind()
    {
        var c = Plan(count: 3);
        var p = Stored(c, Start);

        p.Reschedule(Start.AddDays(5));
        p.Reschedule(Start.AddDays(9));          // moved twice: still the same instalment

        Dates(c).Should().Equal(Start.AddDays(9), Start.AddMonths(1), Start.AddMonths(2));
    }

    [Fact]
    public void A_payment_moved_out_of_the_window_still_covers_its_date()
    {
        var c = Plan();
        Stored(c, Start).Reschedule(Start.AddMonths(8).AddDays(3));

        Dates(c, months: 1).Should().Equal(Start.AddMonths(1));
    }

    [Fact]
    public void Moving_onto_another_instalment_keeps_both()
    {
        var c = Plan(count: 2);
        Stored(c, Start).Reschedule(Start.AddMonths(1));

        Dates(c).Should().Equal(Start.AddMonths(1), Start.AddMonths(1));
    }

    [Fact]
    public void Correcting_a_date_that_was_never_on_the_plan_covers_the_right_one()
    {
        var c = Plan(count: 2);
        Stored(c, Start.AddDays(3)).Reschedule(Start);

        Dates(c).Should().Equal(Start, Start.AddMonths(1));
    }

    [Fact]
    public void The_next_payment_is_the_earliest_one_even_when_another_was_moved_away()
    {
        var c = Plan();
        Stored(c, Start).Reschedule(Start.AddMonths(3).AddDays(5));

        ContractService.BuildSummary(c).NextDueDate.Should().Be(Start.AddMonths(1));
    }

    [Fact]
    public void An_instalment_paid_early_still_counts_for_its_own_revision()
    {
        var c = Plan(ContractKind.Loan, count: 3, principal: 300m);
        var p = Stored(c, Start);
        p.Reschedule(Start.AddDays(-4));
        p.MarkPaid(Start.AddDays(-4));

        LoanMath.TryGetPosition(c)!.Balance.Should().Be(200m);
        ContractService.BuildSummary(c).InstallmentsRemaining.Should().Be(2);
    }

    // ── Deleting ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Deleting_a_planned_instalment_skips_it_and_deleting_again_gives_it_back()
    {
        var c = Plan(count: 2);
        var p = Stored(c, Start);

        await _svc.DeletePaymentAsync(p.Id, TestContext.Current.CancellationToken);

        p.Status.Should().Be(PaymentStatus.Skipped);
        _repo.DidNotReceive().RemovePayment(p);
        ContractService.BuildSchedule(c, Start, Start).Should().ContainSingle()
            .Which.Status.Should().Be(PaymentStatus.Skipped);

        await _svc.DeletePaymentAsync(p.Id, TestContext.Current.CancellationToken);
        _repo.Received(1).RemovePayment(p);
    }

    [Theory]
    [InlineData(PaymentKind.Fee, 0)]          // not an instalment
    [InlineData(PaymentKind.Scheduled, 3)]    // not a date the plan would bring back
    public async Task Anything_the_plan_would_not_bring_back_is_really_deleted(PaymentKind kind, int offset)
    {
        var c = Plan();
        var p = Stored(c, Start.AddDays(offset), kind);

        await _svc.DeletePaymentAsync(p.Id, TestContext.Current.CancellationToken);

        _repo.Received(1).RemovePayment(p);
    }

    // ── Editing ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Editing_a_payment_saves_its_kind_note_and_the_amount_that_was_paid()
    {
        var c = Plan();
        var p = Stored(c, Start);
        p.MarkPaid(Start);

        await _svc.UpdatePaymentAsync(
            new UpdatePaymentCommand(p.Id, Start, 120m, PaymentKind.Fee, " late fee "),
            TestContext.Current.CancellationToken);

        p.Kind.Should().Be(PaymentKind.Fee);
        p.Note.Should().Be("late fee");
        p.AmountPaid.Should().Be(120m);
    }

    // ── End of the term ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(RenewalMode.None, 3)]
    [InlineData(RenewalMode.Manual, 3)]
    [InlineData(RenewalMode.Auto, 6)]
    public void Charges_stop_after_the_end_date_unless_the_contract_renews_itself(RenewalMode mode, int expected)
        => Dates(Plan(end: Start.AddMonths(2), renewal: mode)).Should().HaveCount(expected);

    [Fact]
    public void A_loan_with_a_fixed_count_is_owed_in_full_whatever_the_end_date_says()
        => Dates(Plan(ContractKind.Loan, count: 4, end: Start.AddMonths(1))).Should().HaveCount(4);

    [Fact]
    public void A_closed_contract_projects_nothing_from_today_on()
    {
        var c = Plan();
        c.SetStatus(ContractStatus.Cancelled);
        Dates(c).Should().BeEmpty();
    }

    // ── Residual ─────────────────────────────────────────────────────────────

    [Fact]
    public void A_lease_residual_is_on_the_schedule_once()
    {
        var due = Start.AddMonths(3).AddDays(10);
        var c   = Plan(ContractKind.Lease, count: 3, residual: 5_000m, residualDue: due, principal: 5_300m);

        var row = ContractService.BuildSchedule(c, Start, due).Single(e => e.Kind == PaymentKind.Residual);
        row.DueDate.Should().Be(due);
        row.Amount.Should().Be(5_000m);

        Stored(c, due, PaymentKind.Residual).Reschedule(due.AddDays(2));
        ContractService.BuildSchedule(c, Start, due.AddDays(5))
            .Should().ContainSingle(e => e.Kind == PaymentKind.Residual);
    }

    [Fact]
    public void A_residual_without_a_date_falls_due_with_the_last_instalment()
    {
        var c = Plan(ContractKind.Lease, count: 3, residual: 5_000m);

        ContractService.BuildSchedule(c, Start, Start.AddYears(1))
            .Single(e => e.Kind == PaymentKind.Residual).DueDate.Should().Be(Start.AddMonths(2));
    }

    [Fact]
    public void Paying_the_residual_clears_the_balance_and_keeps_the_total()
    {
        var c = Plan(ContractKind.Lease, count: 1, residual: 900m, principal: 1_000m);
        var before = ContractService.BuildSummary(c).TotalCost;
        Stored(c, Start).MarkPaid(Start);
        Stored(c, Start, PaymentKind.Residual).MarkPaid(Start, 900m);

        var summary = ContractService.BuildSummary(c);
        summary.RemainingBalance.Should().Be(0m);
        summary.TotalCost.Should().Be(before).And.Be(1_000m);
        summary.NextDueDate.Should().BeNull();
    }
}
