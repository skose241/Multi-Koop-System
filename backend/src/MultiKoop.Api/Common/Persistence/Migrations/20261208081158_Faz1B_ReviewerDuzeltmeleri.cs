using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz1B_ReviewerDuzeltmeleri : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "attempts",
                table: "sms_outbox",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "failed_at",
                table: "sms_outbox",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "next_attempt_at",
                table: "sms_outbox",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "previous_token_id",
                table: "refresh_tokens",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "attempts",
                table: "otp_request_jobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "failed_at",
                table: "otp_request_jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "next_attempt_at",
                table: "otp_request_jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_pending",
                table: "login_failures",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "login_failures",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Login");

            migrationBuilder.CreateTable(
                name: "otp_quota_resets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    phone_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reset_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_otp_quota_resets", x => x.id);
                    table.ForeignKey(
                        name: "fk_otp_quota_resets_persons_person_id",
                        column: x => x.person_id,
                        principalTable: "persons",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_previous_token_id",
                table: "refresh_tokens",
                column: "previous_token_id");

            migrationBuilder.CreateIndex(
                name: "ix_otp_request_jobs_tc_hash_phone_hash_created_at",
                table: "otp_request_jobs",
                columns: new[] { "tc_hash", "phone_hash", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_otp_quota_resets_person_id_reset_at",
                table: "otp_quota_resets",
                columns: new[] { "person_id", "reset_at" });

            migrationBuilder.CreateIndex(
                name: "ix_otp_quota_resets_phone_hash_reset_at",
                table: "otp_quota_resets",
                columns: new[] { "phone_hash", "reset_at" });

            // Yeni izin (Households.OtpQuota.Reset) Muhasebe rolüne eklenir; rol seed'i var olan role izin eklemediği için migration ile.
            // (Rolün paketini kullanıcı düzenlemiş olabilir; yalnızca eksikse eklenir. İzin önbelleği uygulama yeniden başlayınca temizlenir.)
            migrationBuilder.Sql(
                "INSERT INTO role_permissions (role_id, permission_code) " +
                "SELECT r.id, 'Households.OtpQuota.Reset' FROM roles r WHERE r.key = 'accounting' " +
                "AND NOT EXISTS (SELECT 1 FROM role_permissions p WHERE p.role_id = r.id AND p.permission_code = 'Households.OtpQuota.Reset');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission_code = 'Households.OtpQuota.Reset';");

            migrationBuilder.DropTable(
                name: "otp_quota_resets");

            migrationBuilder.DropIndex(
                name: "ix_refresh_tokens_previous_token_id",
                table: "refresh_tokens");

            migrationBuilder.DropIndex(
                name: "ix_otp_request_jobs_tc_hash_phone_hash_created_at",
                table: "otp_request_jobs");

            migrationBuilder.DropColumn(
                name: "attempts",
                table: "sms_outbox");

            migrationBuilder.DropColumn(
                name: "failed_at",
                table: "sms_outbox");

            migrationBuilder.DropColumn(
                name: "next_attempt_at",
                table: "sms_outbox");

            migrationBuilder.DropColumn(
                name: "previous_token_id",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "attempts",
                table: "otp_request_jobs");

            migrationBuilder.DropColumn(
                name: "failed_at",
                table: "otp_request_jobs");

            migrationBuilder.DropColumn(
                name: "next_attempt_at",
                table: "otp_request_jobs");

            migrationBuilder.DropColumn(
                name: "is_pending",
                table: "login_failures");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "login_failures");
        }
    }
}
