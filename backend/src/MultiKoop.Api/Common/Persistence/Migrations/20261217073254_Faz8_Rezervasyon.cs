using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz8_Rezervasyon : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "reservation_settings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    water_max_hours = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    water_min_gap_hours = table.Column<int>(type: "integer", nullable: false),
                    horizon_days = table.Column<int>(type: "integer", nullable: false),
                    farmer_cancel_hours_before = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reservation_settings", x => x.id);
                    table.CheckConstraint("ck_reservation_settings_values", "water_max_hours >= 1 AND water_max_hours <= 24 AND water_min_gap_hours >= 0 AND horizon_days BETWEEN 1 AND 365 AND farmer_cancel_hours_before BETWEEN 0 AND 720");
                    table.ForeignKey(
                        name: "fk_reservation_settings_users_updated_by_user_id",
                        column: x => x.updated_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "water_pools",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    water_status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status_changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status_note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_water_pools", x => x.id);
                    table.ForeignKey(
                        name: "fk_water_pools_users_status_changed_by_user_id",
                        column: x => x.status_changed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pool_status_changes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pool_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pool_status_changes", x => x.id);
                    table.ForeignKey(
                        name: "fk_pool_status_changes_users_changed_by_user_id",
                        column: x => x.changed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pool_status_changes_water_pools_pool_id",
                        column: x => x.pool_id,
                        principalTable: "water_pools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reservation_resources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    pool_id = table.Column<Guid>(type: "uuid", nullable: true),
                    max_hours = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    min_gap_hours = table.Column<int>(type: "integer", nullable: true),
                    price_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reservation_resources", x => x.id);
                    table.CheckConstraint("ck_reservation_resources_limits", "kind = 'Machine' OR (max_hours IS NULL AND min_gap_hours IS NULL)");
                    table.CheckConstraint("ck_reservation_resources_max_hours", "max_hours IS NULL OR max_hours >= 1");
                    table.CheckConstraint("ck_reservation_resources_min_gap", "min_gap_hours IS NULL OR min_gap_hours >= 0");
                    table.CheckConstraint("ck_reservation_resources_pool", "(kind = 'Well') = (pool_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_reservation_resources_price_items_price_item_id",
                        column: x => x.price_item_id,
                        principalTable: "price_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservation_resources_water_pools_pool_id",
                        column: x => x.pool_id,
                        principalTable: "water_pools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reservations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    requested_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    self_approved = table.Column<bool>(type: "boolean", nullable: false),
                    operator_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    operator_assigned_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    exceeded_limit = table.Column<bool>(type: "boolean", nullable: false),
                    exceed_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    exceeded_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    exceeded_for_self = table.Column<bool>(type: "boolean", nullable: false),
                    expired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    actual_start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_hours = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    completed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    unit_price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    charge_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ledger_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ledger_revision = table.Column<int>(type: "integer", nullable: false),
                    correction_count = table.Column<int>(type: "integer", nullable: false),
                    not_used_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    not_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    not_used_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    reversal_entry_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reservations", x => x.id);
                    table.CheckConstraint("ck_reservations_approved", "status NOT IN ('Approved', 'Completed') OR decided_by_user_id IS NOT NULL");
                    table.CheckConstraint("ck_reservations_completed", "(status = 'Completed') = (actual_start_at IS NOT NULL AND actual_hours IS NOT NULL AND completed_by_user_id IS NOT NULL AND unit_price IS NOT NULL) OR status = 'NotUsed'");
                    table.CheckConstraint("ck_reservations_machine_operator", "status <> 'Approved' OR kind <> 'Machine' OR operator_user_id IS NOT NULL");
                    table.CheckConstraint("ck_reservations_operator_kind", "operator_user_id IS NULL OR kind = 'Machine'");
                    table.CheckConstraint("ck_reservations_range", "end_at > start_at AND requested_end_at > requested_start_at");
                    table.ForeignKey(
                        name: "fk_reservations_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_reservation_resources_requested_resource_id",
                        column: x => x.requested_resource_id,
                        principalTable: "reservation_resources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_reservation_resources_resource_id",
                        column: x => x.resource_id,
                        principalTable: "reservation_resources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_users_cancelled_by_user_id",
                        column: x => x.cancelled_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_users_completed_by_user_id",
                        column: x => x.completed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_users_decided_by_user_id",
                        column: x => x.decided_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_users_exceeded_by_user_id",
                        column: x => x.exceeded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_users_not_used_by_user_id",
                        column: x => x.not_used_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_users_operator_assigned_by_user_id",
                        column: x => x.operator_assigned_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_users_operator_user_id",
                        column: x => x.operator_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_users_requested_by_user_id",
                        column: x => x.requested_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reservation_corrections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    old_status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    new_status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    old_actual_start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    old_actual_hours = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    old_charge_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    new_actual_start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    new_actual_hours = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    new_charge_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    corrected_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    corrected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reservation_corrections", x => x.id);
                    table.ForeignKey(
                        name: "fk_reservation_corrections_reservations_reservation_id",
                        column: x => x.reservation_id,
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservation_corrections_users_corrected_by_user_id",
                        column: x => x.corrected_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pool_status_changes_changed_by_user_id",
                table: "pool_status_changes",
                column: "changed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_pool_status_changes_pool_id_changed_at",
                table: "pool_status_changes",
                columns: new[] { "pool_id", "changed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reservation_corrections_corrected_by_user_id",
                table: "reservation_corrections",
                column: "corrected_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_reservation_corrections_revision",
                table: "reservation_corrections",
                columns: new[] { "reservation_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reservation_resources_pool_id",
                table: "reservation_resources",
                column: "pool_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservation_resources_price_item_id",
                table: "reservation_resources",
                column: "price_item_id");

            migrationBuilder.CreateIndex(
                name: "ux_reservation_resources_name",
                table: "reservation_resources",
                columns: new[] { "kind", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reservation_settings_updated_by_user_id",
                table: "reservation_settings",
                column: "updated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_cancelled_by_user_id",
                table: "reservations",
                column: "cancelled_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_completed_by_user_id",
                table: "reservations",
                column: "completed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_decided_by_user_id",
                table: "reservations",
                column: "decided_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_exceeded_by_user_id",
                table: "reservations",
                column: "exceeded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_household_id_resource_id",
                table: "reservations",
                columns: new[] { "household_id", "resource_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reservations_household_id_start_at",
                table: "reservations",
                columns: new[] { "household_id", "start_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reservations_not_used_by_user_id",
                table: "reservations",
                column: "not_used_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_operator_assigned_by_user_id",
                table: "reservations",
                column: "operator_assigned_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_operator_user_id",
                table: "reservations",
                column: "operator_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_requested_by_user_id",
                table: "reservations",
                column: "requested_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_requested_resource_id",
                table: "reservations",
                column: "requested_resource_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_resource_id_start_at",
                table: "reservations",
                columns: new[] { "resource_id", "start_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reservations_status_start_at",
                table: "reservations",
                columns: new[] { "status", "start_at" });

            migrationBuilder.CreateIndex(
                name: "ux_reservations_client",
                table: "reservations",
                column: "client_id",
                unique: true,
                filter: "client_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_water_pools_status_changed_by_user_id",
                table: "water_pools",
                column: "status_changed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_water_pools_name",
                table: "water_pools",
                column: "name",
                unique: true);
        
            // Çakışma DB seviyesinde engellenir: tstzrange '[)' + exclusion constraint (btree_gist: uuid için "=" operatörü gist'te).
            // Aynı kaynakta Beklemede/Onaylı aralıklar çakışamaz; Tamamlandı/Kullanılmadı/İptal/Red/Süresi düştü saati tutmaz (gerçek kullanım ayrı alandır).
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql(@"ALTER TABLE reservations ADD CONSTRAINT ex_reservations_resource_range
    EXCLUDE USING gist (resource_id WITH =, tstzrange(start_at, end_at, '[)') WITH &&) WHERE (status IN ('Pending', 'Approved'));");
            // Aynı operatörün onaylı makine işleri çakışamaz.
            migrationBuilder.Sql(@"ALTER TABLE reservations ADD CONSTRAINT ex_reservations_operator_range
    EXCLUDE USING gist (operator_user_id WITH =, tstzrange(start_at, end_at, '[)') WITH &&) WHERE (status = 'Approved' AND operator_user_id IS NOT NULL);");
            // Kooperatif ayarının tek satırı: başlangıç değerleri (su üst sınırı 4 saat, aynı hane + kuyu arası 10 gün = 240 saat, 30 gün ileri, çiftçi iptal süresi 12 saat).
            migrationBuilder.Sql(@"INSERT INTO reservation_settings (id, water_max_hours, water_min_gap_hours, horizon_days, farmer_cancel_hours_before, updated_at)
VALUES (1, 4, 240, 30, 12, now()) ON CONFLICT (id) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE reservations DROP CONSTRAINT IF EXISTS ex_reservations_operator_range;");
            migrationBuilder.Sql("ALTER TABLE reservations DROP CONSTRAINT IF EXISTS ex_reservations_resource_range;");

            migrationBuilder.DropTable(
                name: "pool_status_changes");

            migrationBuilder.DropTable(
                name: "reservation_corrections");

            migrationBuilder.DropTable(
                name: "reservation_settings");

            migrationBuilder.DropTable(
                name: "reservations");

            migrationBuilder.DropTable(
                name: "reservation_resources");

            migrationBuilder.DropTable(
                name: "water_pools");
        }
    }
}
