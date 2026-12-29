using System.Globalization;
using HomeGuard.Application.Interfaces;
using HomeGuard.Application.Interfaces.Repositories;
using HomeGuard.Common.Localization;
using HomeGuard.Domain.Enums;

namespace HomeGuard.Application.Services;

/// <summary>
/// Sends one scheduled reminder. Jobs are created days ahead, so the entity is looked up
/// again first: a payment since paid, a date since moved or a record since deleted must not
/// ring anyone's phone.
/// </summary>
public sealed class NotificationDispatchService(
    IWarrantyRepository warranties,
    IServiceRecordRepository serviceRecords,
    IContractRepository contracts,
    IAppUserRepository users,
    INotificationSender sender)
{
    /// <summary>What the reminder says about its entity as it stands now.</summary>
    private sealed record Subject(string Name, string Url, decimal? Amount = null, string? Currency = null);

    /// <summary>Returns false when the reminder no longer applies and nothing was sent.</summary>
    public async Task<bool> DispatchAsync(
        NotificationJobPayload payload, DateOnly today, CancellationToken ct = default)
    {
        // The server was off on the day: "in -3 days" helps nobody, and an overdue payment
        // or service is already flagged on the home screen.
        if (payload.TargetDate < today) return false;

        if (await FindSubjectAsync(payload, ct) is not { } subject) return false;

        List<Exception>? failures = null;

        foreach (var user in await users.GetAllAsync(ct))
        {
            var culture = CultureInfo.GetCultureInfo(AppLanguage.Normalize(user.Language));
            var amount  = subject.Amount is { } a
                ? $"{a.ToString("N2", culture)} {subject.Currency}"
                : null;

            var (title, body) = NotificationText.Compose(
                payload.EntityType, subject.Name, payload.TargetDate, today, user.Language, amount);

            try
            {
                await sender.SendAsync(new PushNotification(
                    title, body, subject.Url,
                    Tag: $"hg-{payload.EntityType}-{payload.EntityId}"), user.Id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                (failures ??= []).Add(ex);       // the other people still get theirs
            }
        }

        // Fails the job, so the runner tries again. A device that did receive it only has the
        // notification replaced: the tag is the same.
        return failures is null
            ? true
            : throw new InvalidOperationException(
                string.Join("; ", failures.Select(f => f.Message)), failures[0]);
    }

    private async Task<Subject?> FindSubjectAsync(NotificationJobPayload payload, CancellationToken ct)
    {
        switch (payload.EntityType)
        {
            case NotificationEntity.Warranty:
            {
                var w = await warranties.GetWithDetailsAsync(payload.EntityId, ct);
                return w is not null
                    && w.Period.End == payload.TargetDate
                    && w.NotificationRules.Any(r => r.IsEnabled && r.Offset == payload.Offset)
                        ? new Subject(w.Name, $"/equipment/{w.EquipmentId}")
                        : null;
            }

            case NotificationEntity.ServiceRecord:
            {
                var r = await serviceRecords.GetWithDetailsAsync(payload.EntityId, ct);
                return r is { Status: ServiceStatus.Planned }
                    && r.ServiceDate == payload.TargetDate
                    && r.NotificationRules.Any(n => n.IsEnabled && n.Offset == payload.Offset)
                        ? new Subject(r.Title, $"/equipment/{r.EquipmentId}")
                        : null;
            }

            case NotificationEntity.Contract:
            {
                var c = await contracts.GetByIdAsync(payload.EntityId, ct);
                return c is { Status: ContractStatus.Active }
                    && c.EndDate == payload.TargetDate
                    && c.NotificationRules.Any(n => n.IsEnabled && n.Offset == payload.Offset)
                        ? new Subject(c.Name, $"/contracts/{c.Id}")
                        : null;
            }

            case NotificationEntity.ContractCancellation:
            {
                var c = await contracts.GetByIdAsync(payload.EntityId, ct);
                return c is { Status: ContractStatus.Active } && c.CancellationDeadline == payload.TargetDate
                    ? new Subject(c.Name, $"/contracts/{c.Id}")
                    : null;
            }

            case NotificationEntity.Payment:
            {
                var p = await contracts.GetPaymentAsync(payload.EntityId, ct);
                if (p is not { Status: PaymentStatus.Planned } || p.DueDate != payload.TargetDate) return null;

                // A payment has no page of its own; the contract's schedule is where it is confirmed.
                var c = await contracts.GetByIdAsync(p.ContractId, ct);
                return c is { Status: ContractStatus.Active }
                    ? new Subject(c.Name, $"/contracts/{c.Id}", p.AmountDue, c.Currency)
                    : null;
            }

            default:
                throw new InvalidOperationException($"Unknown notification entity: '{payload.EntityType}'");
        }
    }
}
