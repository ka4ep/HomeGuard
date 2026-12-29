using FluentAssertions;
using HomeGuard.Application.Interfaces;
using HomeGuard.Application.Interfaces.Repositories;
using HomeGuard.Application.Services;
using HomeGuard.Common.Sync;
using HomeGuard.Domain.Entities;
using HomeGuard.Domain.Enums;
using NSubstitute;
using Xunit;

namespace HomeGuard.Tests.Unit;

public sealed class SyncProcessorTests
{
    private readonly IContractRepository _contracts = Substitute.For<IContractRepository>();
    private readonly Dictionary<Guid, SyncAck> _recorded = [];
    private readonly SyncProcessorService _sync;

    public SyncProcessorTests()
    {
        var store = Substitute.For<IProcessedOperationStore>();
        store.GetCachedAckAsync(default, default).ReturnsForAnyArgs(c => _recorded.GetValueOrDefault(c.Arg<Guid>()));
        store.RecordAsync(default, default, default!, default!, default).ReturnsForAnyArgs(c =>
        {
            _recorded[c.ArgAt<Guid>(0)] = c.Arg<SyncAck>();
            return Task.CompletedTask;
        });

        // Only the contract service is exercised here.
        _sync = new SyncProcessorService(
            store, null!, null!, new ContractService(_contracts, Substitute.For<IUnitOfWork>()));
    }

    private async Task<SyncAckStatus> Send(Guid id, string type, string json)
        => (await _sync.ProcessBatchAsync(Guid.NewGuid(),
            new SyncBatchRequest([new OutboxEntry(id, type, json, DateTimeOffset.UtcNow)]),
            TestContext.Current.CancellationToken)).Acks.Single().Status;

    [Fact]
    public async Task The_client_json_is_understood_and_a_replay_is_a_duplicate()
    {
        var id = Guid.NewGuid();
        const string json = """{"kind":"Lease","name":"Cupra","startDate":"2026-01-15","currency":"EUR"}""";

        (await Send(id, SyncOperationTypes.CreateContract, json)).Should().Be(SyncAckStatus.Committed);
        (await Send(id, SyncOperationTypes.CreateContract, json)).Should().Be(SyncAckStatus.Duplicate);

        await _contracts.Received(1).AddAsync(
            Arg.Is<Contract>(c => c.Kind == ContractKind.Lease && c.Name == "Cupra"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_rejected_entry_stays_rejected_until_it_can_be_applied()
    {
        var id = Guid.NewGuid();
        var contract = Contract.Create(ContractKind.Other, "X", new DateOnly(2026, 1, 1), "EUR");
        var json = $$"""{"contractId":"{{contract.Id}}","dueDate":"2026-02-01","amountDue":5,"kind":"Fee"}""";

        (await Send(id, SyncOperationTypes.CreatePayment, json)).Should().Be(SyncAckStatus.Rejected);
        (await Send(id, SyncOperationTypes.CreatePayment, json)).Should().Be(SyncAckStatus.Rejected);

        _contracts.GetWithDetailsAsync(contract.Id, Arg.Any<CancellationToken>()).Returns(contract);
        (await Send(id, SyncOperationTypes.CreatePayment, json)).Should().Be(SyncAckStatus.Committed);
    }
}
