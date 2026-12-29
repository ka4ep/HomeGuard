using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeGuard.Infrastructure.Migrations;

/// <summary>
/// Reminders still waiting were created for midnight UTC and under the old correlation keys.
/// They are closed unsent; the scheduler, which runs at every start, creates them again for
/// the right hour.
/// </summary>
public partial class ResetPendingReminders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
        => migrationBuilder.Sql(
            """
            UPDATE ScheduledJobs SET Status = 2, CorrelationKey = NULL
            WHERE Status = 0 AND JobType = 'SendNotification';
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to undo: the scheduler recreates reminders by itself.
    }
}
