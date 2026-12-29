using System.Globalization;
using HomeGuard.Common.Localization;

namespace HomeGuard.Application.Services;

/// <summary>
/// The wording of a reminder in the recipient's own language. The client's resources live
/// in the WASM project, so the server keeps its handful of phrases here.
/// </summary>
public static class NotificationText
{
    public static (string Title, string Body) Compose(
        string entityType, string name, DateOnly targetDate, DateOnly today,
        string? language, string? amount = null)
    {
        var lang    = AppLanguage.Normalize(language);
        var russian = lang == AppLanguage.Russian;

        var title = (entityType, russian) switch
        {
            (NotificationEntity.Warranty, true)              => $"Заканчивается гарантия: {name}",
            (NotificationEntity.Warranty, false)             => $"Warranty ending: {name}",
            (NotificationEntity.ServiceRecord, true)         => $"Обслуживание: {name}",
            (NotificationEntity.ServiceRecord, false)        => $"Service due: {name}",
            (NotificationEntity.Contract, true)              => $"Заканчивается срок договора: {name}",
            (NotificationEntity.Contract, false)             => $"Contract term ending: {name}",
            (NotificationEntity.ContractCancellation, true)  => $"Последний срок отказаться: {name}",
            (NotificationEntity.ContractCancellation, false) => $"Last chance to cancel: {name}",
            (NotificationEntity.Payment, true)               => $"Платёж: {name}",
            (NotificationEntity.Payment, false)              => $"Payment due: {name}",
            _ => name,
        };

        var days = targetDate.DayNumber - today.DayNumber;
        var date = targetDate.ToString(russian ? "d MMMM" : "MMMM d", CultureInfo.GetCultureInfo(lang));

        var when = (days, russian) switch
        {
            (0, true)  => "Сегодня",
            (0, false) => "Today",
            (1, true)  => "Завтра",
            (1, false) => "Tomorrow",
            (_, true)  => $"{date}, через {days} дн.",
            (_, false) => $"{date}, in {days} days",
        };

        return (title, amount is null ? when : $"{when} · {amount}");
    }
}
