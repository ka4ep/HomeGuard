using Microsoft.Extensions.DependencyInjection;

namespace HomeGuard.Application.Services;

/// <summary>Registers Application-layer services into the DI container.</summary>
public static class ApplicationServiceExtensions
{
    public static IServiceCollection AddHomeGuardApplication(this IServiceCollection services)
    {
        services.AddScoped<EquipmentService>();
        services.AddScoped<WarrantyService>();
        services.AddScoped<ServiceRecordService>();
        services.AddScoped<NotificationSchedulerService>();
        services.AddScoped<NotificationDispatchService>();
        services.AddScoped<SyncProcessorService>();
        services.AddScoped<RecurringRuleService>();
        services.AddScoped<RecurringRuleMaterializationService>();
        services.AddScoped<MeterReadingService>();
        services.AddScoped<ContractService>();
        services.AddScoped<PaymentMaterializationService>();
        services.AddScoped<AttentionService>();
        return services;
    }
}
