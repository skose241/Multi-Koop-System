using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz6_AvansDuzeltmeleri : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_cash_movements_advance",
                table: "cash_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cash_movements_type",
                table: "cash_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_advance_requests_approved",
                table: "advance_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_advance_requests_paid",
                table: "advance_requests");

            migrationBuilder.AddColumn<string>(
                name: "fallback_body",
                table: "sms_outbox",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fallback_title",
                table: "sms_outbox",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "opening_difference",
                table: "cash_days",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "previous_closing_amount",
                table: "cash_days",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pay_client_id",
                table: "advance_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "reversal_entry_id",
                table: "advance_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reverse_reason",
                table: "advance_requests",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "reversed_at",
                table: "advance_requests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "reversed_by_user_id",
                table: "advance_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_cash_movements_advance",
                table: "cash_movements",
                columns: new[] { "advance_request_id", "type" },
                unique: true,
                filter: "advance_request_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cash_movements_type",
                table: "cash_movements",
                sql: "(type = 'ManualIn' AND direction = 'In' AND advance_request_id IS NULL AND description IS NOT NULL) OR (type = 'ManualOut' AND direction = 'Out' AND advance_request_id IS NULL AND description IS NOT NULL) OR (type = 'AdvancePayout' AND direction = 'Out' AND advance_request_id IS NOT NULL) OR (type = 'AdvanceReversal' AND direction = 'In' AND advance_request_id IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_advance_requests_reversed_by_user_id",
                table: "advance_requests",
                column: "reversed_by_user_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_advance_requests_approved",
                table: "advance_requests",
                sql: "status NOT IN ('Approved', 'Paid', 'Reversed') OR (expires_at IS NOT NULL AND decided_by_user_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_advance_requests_paid",
                table: "advance_requests",
                sql: "(status IN ('Paid', 'Reversed')) = (paid_at IS NOT NULL AND ledger_entry_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_advance_requests_reversed",
                table: "advance_requests",
                sql: "(status = 'Reversed') = (reversed_at IS NOT NULL AND reversal_entry_id IS NOT NULL AND reversed_by_user_id IS NOT NULL AND reverse_reason IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_advance_requests_users_reversed_by_user_id",
                table: "advance_requests",
                column: "reversed_by_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_advance_requests_users_reversed_by_user_id",
                table: "advance_requests");

            migrationBuilder.DropIndex(
                name: "ux_cash_movements_advance",
                table: "cash_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cash_movements_type",
                table: "cash_movements");

            migrationBuilder.DropIndex(
                name: "ix_advance_requests_reversed_by_user_id",
                table: "advance_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_advance_requests_approved",
                table: "advance_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_advance_requests_paid",
                table: "advance_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_advance_requests_reversed",
                table: "advance_requests");

            migrationBuilder.DropColumn(
                name: "fallback_body",
                table: "sms_outbox");

            migrationBuilder.DropColumn(
                name: "fallback_title",
                table: "sms_outbox");

            migrationBuilder.DropColumn(
                name: "opening_difference",
                table: "cash_days");

            migrationBuilder.DropColumn(
                name: "previous_closing_amount",
                table: "cash_days");

            migrationBuilder.DropColumn(
                name: "pay_client_id",
                table: "advance_requests");

            migrationBuilder.DropColumn(
                name: "reversal_entry_id",
                table: "advance_requests");

            migrationBuilder.DropColumn(
                name: "reverse_reason",
                table: "advance_requests");

            migrationBuilder.DropColumn(
                name: "reversed_at",
                table: "advance_requests");

            migrationBuilder.DropColumn(
                name: "reversed_by_user_id",
                table: "advance_requests");

            migrationBuilder.CreateIndex(
                name: "ux_cash_movements_advance",
                table: "cash_movements",
                column: "advance_request_id",
                unique: true,
                filter: "advance_request_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cash_movements_type",
                table: "cash_movements",
                sql: "(type = 'ManualIn' AND direction = 'In' AND advance_request_id IS NULL AND description IS NOT NULL) OR (type = 'ManualOut' AND direction = 'Out' AND advance_request_id IS NULL AND description IS NOT NULL) OR (type = 'AdvancePayout' AND direction = 'Out' AND advance_request_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_advance_requests_approved",
                table: "advance_requests",
                sql: "status NOT IN ('Approved', 'Paid') OR (expires_at IS NOT NULL AND decided_by_user_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_advance_requests_paid",
                table: "advance_requests",
                sql: "(status = 'Paid') = (paid_at IS NOT NULL)");
        }
    }
}
