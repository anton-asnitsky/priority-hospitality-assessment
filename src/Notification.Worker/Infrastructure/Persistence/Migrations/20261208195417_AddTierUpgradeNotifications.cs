using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notification.Worker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTierUpgradeNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Notifications_Kind",
                table: "Notifications");

            migrationBuilder.AlterColumn<Guid>(
                name: "BookingId",
                table: "Notifications",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notifications_BookingId",
                table: "Notifications",
                sql: "(\"Kind\" = 'TierUpgrade') = (\"BookingId\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notifications_Kind",
                table: "Notifications",
                sql: "\"Kind\" IN ('Confirmation', 'Change', 'Cancellation', 'TierUpgrade')");
        }

        /// <inheritdoc />
        /// <remarks>
        /// Rolling back deletes the send-log rows of tier-upgrade e-mails: they have no booking, so the column cannot be
        /// NOT NULL again while they exist (DBA review, F-71).
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM \"Notifications\" WHERE \"Kind\" = 'TierUpgrade';");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notifications_BookingId",
                table: "Notifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notifications_Kind",
                table: "Notifications");

            migrationBuilder.AlterColumn<Guid>(
                name: "BookingId",
                table: "Notifications",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notifications_Kind",
                table: "Notifications",
                sql: "\"Kind\" IN ('Confirmation', 'Change', 'Cancellation')");
        }
    }
}
