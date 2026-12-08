using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notification.Worker.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-62 (ADR 0015 step 4): <c>GuestErased</c> deletes the guest's send log rows, so notification_app may now DELETE
    /// from <c>Notifications</c> (served by <c>IX_Notifications_GuestId</c>). Still no UPDATE: a log row never changes.
    /// </summary>
    public partial class AllowErasurePurge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""GRANT DELETE ON "Notifications" TO notification_app;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""REVOKE DELETE ON "Notifications" FROM notification_app;""");
        }
    }
}
