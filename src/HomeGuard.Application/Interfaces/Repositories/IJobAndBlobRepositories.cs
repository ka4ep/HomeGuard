using HomeGuard.Domain.Entities;
using HomeGuard.Domain.Enums;

namespace HomeGuard.Application.Interfaces.Repositories;

public interface IBlobEntryRepository : IRepository<BlobEntry>
{
    Task<IReadOnlyList<BlobEntry>> GetByOwnerAsync(Guid ownerEntityId, CancellationToken ct = default);

    /// <summary>Blobs that need to be uploaded to NextCloud.</summary>
    Task<IReadOnlyList<BlobEntry>> GetPendingSyncAsync(CancellationToken ct = default);
}

public interface IRecurringRuleRepository : IRepository<RecurringRule>
{
    Task<IReadOnlyList<RecurringRule>> GetByEquipmentAsync(Guid equipmentId, CancellationToken ct = default);

    Task<IReadOnlyList<RecurringRule>> GetActiveAsync(CancellationToken ct = default);
}

public interface IScheduledJobRepository : IRepository<ScheduledJob>
{
    /// <summary>
    /// Jobs in Pending status whose RunAfter ≤ <paramref name="now"/>, up to <paramref name="limit"/> rows.
    /// </summary>
    Task<IReadOnlyList<ScheduledJob>> GetReadyJobsAsync(
        DateTimeOffset now, int limit = 20, CancellationToken ct = default);

    /// <summary>
    /// True if a job with this key was ever created, whatever became of it — a reminder that
    /// has already been sent must not be scheduled again.
    /// </summary>
    Task<bool> ExistsAsync(string correlationKey, CancellationToken ct = default);

    /// <summary>Jobs left in Running by a process that stopped halfway through them.</summary>
    Task<IReadOnlyList<ScheduledJob>> GetRunningAsync(CancellationToken ct = default);
}
