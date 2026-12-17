using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz8_IncelemeDuzeltmeleri : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "exceed_max_duration",
                table: "reservations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "exceed_min_gap",
                table: "reservations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "exceed_open_limit",
                table: "reservations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "exceeded_gap_shortfall_hours",
                table: "reservations",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "exceeded_hours",
                table: "reservations",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "exceeded_open_count",
                table: "reservations",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "late_entered",
                table: "reservations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "machine_max_open_requests",
                table: "reservation_settings",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddCheckConstraint(
                name: "ck_reservation_settings_machine_open",
                table: "reservation_settings",
                sql: "machine_max_open_requests BETWEEN 1 AND 50");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reservation_settings_machine_open",
                table: "reservation_settings");

            migrationBuilder.DropColumn(
                name: "exceed_max_duration",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "exceed_min_gap",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "exceed_open_limit",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "exceeded_gap_shortfall_hours",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "exceeded_hours",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "exceeded_open_count",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "late_entered",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "machine_max_open_requests",
                table: "reservation_settings");
        }
    }
}
