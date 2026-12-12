using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz6_AlisverisAvansKasa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "advance_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    requested_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    self_approved = table.Column<bool>(type: "boolean", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    paid_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ledger_entry_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_advance_requests", x => x.id);
                    table.CheckConstraint("ck_advance_requests_amount", "amount > 0");
                    table.CheckConstraint("ck_advance_requests_approved", "status NOT IN ('Approved', 'Paid') OR (expires_at IS NOT NULL AND decided_by_user_id IS NOT NULL)");
                    table.CheckConstraint("ck_advance_requests_paid", "(status = 'Paid') = (paid_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_advance_requests_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_advance_requests_users_cancelled_by_user_id",
                        column: x => x.cancelled_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_advance_requests_users_decided_by_user_id",
                        column: x => x.decided_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_advance_requests_users_paid_by_user_id",
                        column: x => x.paid_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_advance_requests_users_requested_by_user_id",
                        column: x => x.requested_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "advance_settings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    expiry_days = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_advance_settings", x => x.id);
                    table.CheckConstraint("ck_advance_settings_days", "expiry_days BETWEEN 1 AND 60");
                    table.ForeignKey(
                        name: "fk_advance_settings_users_updated_by_user_id",
                        column: x => x.updated_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cash_days",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    opening_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    opening_note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    opened_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expected_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    counted_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    closing_note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    closed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cash_days", x => x.id);
                    table.CheckConstraint("ck_cash_days_closed", "(status = 'Closed') = (closed_at IS NOT NULL AND counted_amount IS NOT NULL AND expected_amount IS NOT NULL AND difference IS NOT NULL AND closed_by_user_id IS NOT NULL)");
                    table.CheckConstraint("ck_cash_days_counted", "counted_amount IS NULL OR counted_amount >= 0");
                    table.CheckConstraint("ck_cash_days_opening", "opening_amount >= 0");
                    table.ForeignKey(
                        name: "fk_cash_days_users_closed_by_user_id",
                        column: x => x.closed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cash_days_users_opened_by_user_id",
                        column: x => x.opened_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "credit_sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    receipt_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    sale_date = table.Column<DateOnly>(type: "date", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ledger_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reversal_entry_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_credit_sales", x => x.id);
                    table.CheckConstraint("ck_credit_sales_amount", "amount > 0");
                    table.CheckConstraint("ck_credit_sales_cancel", "(cancelled_at IS NULL) = (cancelled_by_user_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_credit_sales_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_credit_sales_users_cancelled_by_user_id",
                        column: x => x.cancelled_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_credit_sales_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cash_movements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cash_day_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    direction = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    advance_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cash_movements", x => x.id);
                    table.CheckConstraint("ck_cash_movements_amount", "amount > 0");
                    table.CheckConstraint("ck_cash_movements_type", "(type = 'ManualIn' AND direction = 'In' AND advance_request_id IS NULL AND description IS NOT NULL) OR (type = 'ManualOut' AND direction = 'Out' AND advance_request_id IS NULL AND description IS NOT NULL) OR (type = 'AdvancePayout' AND direction = 'Out' AND advance_request_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_cash_movements_advance_requests_advance_request_id",
                        column: x => x.advance_request_id,
                        principalTable: "advance_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cash_movements_cash_days_cash_day_id",
                        column: x => x.cash_day_id,
                        principalTable: "cash_days",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cash_movements_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_advance_requests_cancelled_by_user_id",
                table: "advance_requests",
                column: "cancelled_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_advance_requests_decided_by_user_id",
                table: "advance_requests",
                column: "decided_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_advance_requests_household_id_requested_at",
                table: "advance_requests",
                columns: new[] { "household_id", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ix_advance_requests_paid_by_user_id",
                table: "advance_requests",
                column: "paid_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_advance_requests_requested_at",
                table: "advance_requests",
                column: "requested_at");

            migrationBuilder.CreateIndex(
                name: "ix_advance_requests_requested_by_user_id",
                table: "advance_requests",
                column: "requested_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_advance_requests_status_expires_at",
                table: "advance_requests",
                columns: new[] { "status", "expires_at" });

            migrationBuilder.CreateIndex(
                name: "ux_advance_requests_client",
                table: "advance_requests",
                column: "client_id",
                unique: true,
                filter: "client_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_advance_requests_open",
                table: "advance_requests",
                column: "household_id",
                unique: true,
                filter: "status IN ('Requested', 'Approved')");

            migrationBuilder.CreateIndex(
                name: "ix_advance_settings_updated_by_user_id",
                table: "advance_settings",
                column: "updated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_cash_days_business_date_opened_at",
                table: "cash_days",
                columns: new[] { "business_date", "opened_at" });

            migrationBuilder.CreateIndex(
                name: "ix_cash_days_closed_by_user_id",
                table: "cash_days",
                column: "closed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_cash_days_opened_by_user_id",
                table: "cash_days",
                column: "opened_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_cash_days_open",
                table: "cash_days",
                column: "status",
                unique: true,
                filter: "status = 'Open'");

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_cash_day_id_created_at",
                table: "cash_movements",
                columns: new[] { "cash_day_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_created_by_user_id",
                table: "cash_movements",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_cash_movements_advance",
                table: "cash_movements",
                column: "advance_request_id",
                unique: true,
                filter: "advance_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_cash_movements_client",
                table: "cash_movements",
                column: "client_id",
                unique: true,
                filter: "client_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_credit_sales_cancelled_by_user_id",
                table: "credit_sales",
                column: "cancelled_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_credit_sales_created_by_user_id_created_at",
                table: "credit_sales",
                columns: new[] { "created_by_user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_credit_sales_household_id_sale_date",
                table: "credit_sales",
                columns: new[] { "household_id", "sale_date" });

            migrationBuilder.CreateIndex(
                name: "ix_credit_sales_sale_date_created_at",
                table: "credit_sales",
                columns: new[] { "sale_date", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_credit_sales_client",
                table: "credit_sales",
                column: "client_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_credit_sales_receipt",
                table: "credit_sales",
                columns: new[] { "household_id", "receipt_no" },
                unique: true,
                filter: "receipt_no IS NOT NULL AND cancelled_at IS NULL");

            // ---- Kasa değiştirilemezlik kuralları (MKP15-MKP16) ----
            // Kasa hareketleri yalnızca eklenir (UPDATE/DELETE/TRUNCATE reddedilir); yanlış giriş ters yönlü yeni hareketle düzeltilir.
            migrationBuilder.Sql(@"
CREATE FUNCTION cash_movements_append_only() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'Kasa hareketleri yalnızca eklenir: % işlemi yapılamaz; yanlış giriş ters yönlü yeni hareketle düzeltilir.', TG_OP USING ERRCODE = 'MKP15';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_cash_movements_append_only BEFORE UPDATE OR DELETE ON cash_movements
FOR EACH ROW EXECUTE FUNCTION cash_movements_append_only();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_cash_movements_no_truncate BEFORE TRUNCATE ON cash_movements
FOR EACH STATEMENT EXECUTE FUNCTION cash_movements_append_only();");

            // Hareket yalnızca AÇIK kasa gününe eklenir (kapanan gün değişmez; kapanışla yarışan hareketin son savunması).
            migrationBuilder.Sql(@"
CREATE FUNCTION cash_movements_open_day_only() RETURNS trigger AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM cash_days d WHERE d.id = NEW.cash_day_id AND d.status = 'Open') THEN
        RAISE EXCEPTION 'Kasa günü kapalı ya da yok; hareket eklenemez.' USING ERRCODE = 'MKP16';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_cash_movements_open_day_only BEFORE INSERT ON cash_movements
FOR EACH ROW EXECUTE FUNCTION cash_movements_open_day_only();");

            // Kasa günü silinmez; kapanan gün hiç değişmez (açık gün yalnızca kapanışa geçer, açılış alanları değişmez).
            migrationBuilder.Sql(@"
CREATE FUNCTION cash_days_guard() RETURNS trigger AS $$
BEGIN
    IF TG_OP = 'UPDATE' AND OLD.status = 'Open'
       AND (NEW.id, NEW.business_date, NEW.opening_amount, NEW.opening_note, NEW.opened_by_user_id, NEW.opened_at)
           IS NOT DISTINCT FROM (OLD.id, OLD.business_date, OLD.opening_amount, OLD.opening_note, OLD.opened_by_user_id, OLD.opened_at) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Kasa günü silinemez; kapanan gün ve açılış bilgileri değiştirilemez.' USING ERRCODE = 'MKP16';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_cash_days_guard BEFORE UPDATE OR DELETE ON cash_days
FOR EACH ROW EXECUTE FUNCTION cash_days_guard();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_cash_days_no_truncate BEFORE TRUNCATE ON cash_days
FOR EACH STATEMENT EXECUTE FUNCTION cash_days_guard();");

            // Yeni kasa izinleri MEVCUT rollere eklenir (rol seed'i var olan rolleri güncellemez): kasiyer kasayı işletir, muhasebe ve yönetim kurulu görür.
            // İzin önbelleği bellekte olduğundan migration sonrası uygulama yeniden başlatılmalıdır.
            migrationBuilder.Sql(@"INSERT INTO role_permissions (role_id, permission_code)
SELECT r.id, p.code FROM roles r CROSS JOIN (VALUES ('Cash.Day.Manage'), ('Cash.Movement.Create'), ('Cash.Report.View')) AS p(code)
WHERE r.key = 'cashier'
ON CONFLICT DO NOTHING;");
            migrationBuilder.Sql(@"INSERT INTO role_permissions (role_id, permission_code)
SELECT r.id, 'Cash.Report.View' FROM roles r WHERE r.key IN ('accounting', 'board')
ON CONFLICT DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission_code IN ('Cash.Day.Manage', 'Cash.Movement.Create', 'Cash.Report.View');");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_cash_movements_append_only ON cash_movements; DROP TRIGGER IF EXISTS trg_cash_movements_no_truncate ON cash_movements; DROP TRIGGER IF EXISTS trg_cash_movements_open_day_only ON cash_movements;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_cash_days_guard ON cash_days; DROP TRIGGER IF EXISTS trg_cash_days_no_truncate ON cash_days;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS cash_movements_append_only(); DROP FUNCTION IF EXISTS cash_movements_open_day_only(); DROP FUNCTION IF EXISTS cash_days_guard();");

            migrationBuilder.DropTable(
                name: "advance_settings");

            migrationBuilder.DropTable(
                name: "cash_movements");

            migrationBuilder.DropTable(
                name: "credit_sales");

            migrationBuilder.DropTable(
                name: "advance_requests");

            migrationBuilder.DropTable(
                name: "cash_days");
        }
    }
}
