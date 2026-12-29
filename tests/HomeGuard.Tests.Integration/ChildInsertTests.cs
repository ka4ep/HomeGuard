using FluentAssertions;
using HomeGuard.Domain.Entities;
using HomeGuard.Domain.Enums;
using HomeGuard.Infrastructure.Persistence;
using HomeGuard.Infrastructure.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HomeGuard.Tests.Integration;

/// <summary>
/// Children added to an already stored parent must be inserted. Ids are assigned by the
/// domain, and if EF believes it generates them, a new child with an id looks like an
/// existing row: EF issues an UPDATE that matches nothing and the whole save fails.
/// </summary>
public sealed class ChildInsertTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public ChildInsertTests()
    {
        _connection.Open();
        using var db = NewContext();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private HomeGuardDbContext NewContext() => new(
        new DbContextOptionsBuilder<HomeGuardDbContext>().UseSqlite(_connection).Options);

    [Fact]
    public async Task Plan_revision_and_payment_can_be_added_to_a_stored_contract()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = new DateOnly(2026, 11, 7);
        Guid id;

        await using (var db = NewContext())
        {
            var contract = Contract.Create(ContractKind.Insurance, "TV", start, "EUR");
            id = contract.Id;
            db.Contracts.Add(contract);
            await db.SaveChangesAsync(ct);
        }

        await using (var db = NewContext())
        {
            var contract = await db.Contracts
                .Include(c => c.Revisions).Include(c => c.Payments)
                .SingleAsync(c => c.Id == id, ct);

            var revision = contract.AddRevision(start, RevisionReason.Initial, start, 1, 19.08m, 12);
            contract.AddPayment(Payment.CreatePlanned(id, start, 19.08m, planRevisionId: revision.Id));
            await db.SaveChangesAsync(ct);
        }

        await using (var db = NewContext())
        {
            (await db.PlanRevisions.CountAsync(ct)).Should().Be(1);
            (await db.Payments.CountAsync(ct)).Should().Be(1);
        }
    }

    [Fact]
    public async Task Contract_list_carries_the_current_instalment()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = new DateOnly(2026, 11, 7);

        await using (var db = NewContext())
        {
            var contract = Contract.Create(ContractKind.Insurance, "TV", start, "EUR");
            contract.AddRevision(start, RevisionReason.Initial, start, 1, 19.08m, 12);
            db.Contracts.Add(contract);
            await db.SaveChangesAsync(ct);
        }

        await using (var db = NewContext())
        {
            var listed = await new ContractRepository(db).GetAllAsync(ct: ct);
            listed.Should().ContainSingle().Which.ActiveRevision!.EffectiveInstallment.Should().Be(19.08m);
        }
    }

    [Fact]
    public async Task Second_passkey_can_be_added_to_a_stored_user()
    {
        var ct = TestContext.Current.CancellationToken;
        Guid id;

        await using (var db = NewContext())
        {
            var user = AppUser.Create("Anna", "ru");
            id = user.Id;
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
        }

        await using (var db = NewContext())
        {
            var user = await db.Users.Include(u => u.Credentials).SingleAsync(u => u.Id == id, ct);
            user.AddCredential(PasskeyCredential.Create(id, [1, 2, 3], [4, 5, 6], "Phone", 0));
            await db.SaveChangesAsync(ct);
        }

        await using (var db = NewContext())
        {
            (await db.Credentials.CountAsync(ct)).Should().Be(1);
        }
    }
}
