using HomeGuard.Application;
using FluentAssertions;
using HomeGuard.Application.Interfaces;
using HomeGuard.Application.Interfaces.Repositories;
using HomeGuard.Application.Services;
using HomeGuard.Domain.Entities;
using HomeGuard.Domain.Enums;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace HomeGuard.Tests.Unit;

public sealed class NotificationTests
{
    private static readonly DateOnly Today = HomeClock.Today;

    private readonly IContractRepository _contracts = Substitute.For<IContractRepository>();
    private readonly IWarrantyRepository _warranties = Substitute.For<IWarrantyRepository>();
    private readonly IServiceRecordRepository _records = Substitute.For<IServiceRecordRepository>();
    private readonly IAppUserRepository _users = Substitute.For<IAppUserRepository>();
    private readonly INotificationSender _sender = Substitute.For<INotificationSender>();
    private readonly IScheduledJobRepository _jobs = Substitute.For<IScheduledJobRepository>();

    private readonly List<ScheduledJob> _stored = [];
    private readonly List<(PushNotification Push, Guid User)> _sent = [];
    private readonly AppUser _ru = AppUser.Create("A", "ru");
    private readonly AppUser _en = AppUser.Create("B", "en");
    private readonly Contract _contract = Contract.Create(ContractKind.Loan, "Cupra", Today.AddMonths(-1), "EUR");
    private readonly Payment _payment;

    public NotificationTests()
    {
        _payment = Payment.CreatePlanned(_contract.Id, Today.AddDays(1), 250m);

        _contracts.GetByIdAsync(_contract.Id, Arg.Any<CancellationToken>()).Returns(_contract);
        _contracts.GetPaymentAsync(_payment.Id, Arg.Any<CancellationToken>()).Returns(_payment);
        _contracts.GetExpiringAsync(default, default, default).ReturnsForAnyArgs([]);
        _contracts.GetPaymentsDueWithContractAsync(default, default, default)
            .ReturnsForAnyArgs(_ => [(_payment, _contract)]);
        _warranties.GetExpiringAsync(default, default, default).ReturnsForAnyArgs([]);
        _records.GetDueSoonAsync(default, default, default).ReturnsForAnyArgs([]);
        _users.GetAllAsync(Arg.Any<CancellationToken>()).Returns([_ru, _en]);

        _jobs.AddAsync(Arg.Do<ScheduledJob>(_stored.Add), Arg.Any<CancellationToken>());
        _jobs.ExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(c => _stored.Any(j => j.CorrelationKey == c.Arg<string>()));
        _sender.SendAsync(
            Arg.Do<PushNotification>(_ => { }), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(c => { _sent.Add((c.Arg<PushNotification>(), c.Arg<Guid>())); return Task.CompletedTask; });
    }

    private Task Schedule() => new NotificationSchedulerService(
        _warranties, _records, _contracts, _jobs, Substitute.For<IUnitOfWork>())
        .RunAsync(TestContext.Current.CancellationToken);

    private Task<bool> Dispatch(DateOnly? target = null, DateOnly? today = null)
        => new NotificationDispatchService(_warranties, _records, _contracts, _users, _sender)
            .DispatchAsync(new NotificationJobPayload(
                _payment.Id, NotificationEntity.Payment, "Cupra",
                target ?? _payment.DueDate, NotificationOffset.OneDayBefore),
                today ?? Today, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_reminder_already_sent_is_not_scheduled_again()
    {
        await Schedule();
        var count = _stored.Count;
        foreach (var job in _stored) { job.MarkRunning(); job.MarkCompleted(); }

        await Schedule();

        count.Should().BePositive();
        _stored.Should().HaveCount(count);
    }

    [Fact]
    public async Task A_moved_payment_gets_reminders_for_its_new_date()
    {
        await Schedule();
        var count = _stored.Count;

        _payment.Reschedule(Today.AddDays(10));
        await Schedule();

        _stored.Should().HaveCount(count + 3);
    }

    [Fact]
    public async Task Everyone_gets_it_in_their_language_with_a_working_link()
    {
        (await Dispatch()).Should().BeTrue();

        var ru = _sent.Single(s => s.User == _ru.Id).Push;
        ru.Title.Should().Be("Платёж: Cupra");
        ru.Body.Should().Be("Завтра · 250,00 EUR");
        ru.Url.Should().Be($"/contracts/{_contract.Id}");
        _sent.Single(s => s.User == _en.Id).Push.Body.Should().Be("Tomorrow · 250.00 EUR");
    }

    [Fact]
    public async Task A_paid_moved_or_past_payment_is_not_mentioned()
    {
        (await Dispatch(target: Today.AddDays(5))).Should().BeFalse();                 // moved since
        (await Dispatch(today: _payment.DueDate.AddDays(1))).Should().BeFalse();       // server was off

        _payment.MarkPaid(Today);
        (await Dispatch()).Should().BeFalse();
        _sent.Should().BeEmpty();
    }

    [Fact]
    public async Task One_failed_delivery_fails_the_job_but_not_the_other_person()
    {
        _sender.SendAsync(Arg.Any<PushNotification>(), _ru.Id, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("offline"));

        await FluentActions.Awaiting(() => Dispatch()).Should().ThrowAsync<InvalidOperationException>();
        _sent.Should().Contain(s => s.User == _en.Id);
    }

    [Theory]
    [InlineData("ru", "14 января, через 7 дн.")]
    [InlineData("en", "January 14, in 7 days")]
    public void A_date_further_off_is_spelled_out(string language, string expected)
        => NotificationText.Compose(NotificationEntity.Warranty, "X",
                new DateOnly(2027, 1, 14), new DateOnly(2027, 1, 7), language)
            .Body.Should().Be(expected);
}
