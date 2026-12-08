using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz2_CariHesapFiyatHakedis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "period_settings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    start_day = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_period_settings", x => x.id);
                    table.CheckConstraint("ck_period_settings_start_day", "start_day BETWEEN 1 AND 28");
                    table.ForeignKey(
                        name: "fk_period_settings_users_updated_by_user_id",
                        column: x => x.updated_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "price_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    unit = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    module = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "settlement_periods",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settlement_periods", x => x.id);
                    table.CheckConstraint("ck_settlement_periods_range", "end_date >= start_date");
                    table.ForeignKey(
                        name: "fk_settlement_periods_users_closed_by_user_id",
                        column: x => x.closed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "price_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    price_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    voided_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_versions", x => x.id);
                    table.CheckConstraint("ck_price_versions_price", "price >= 0");
                    table.ForeignKey(
                        name: "fk_price_versions_price_items_price_item_id",
                        column: x => x.price_item_id,
                        principalTable: "price_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_price_versions_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_price_versions_users_voided_by_user_id",
                        column: x => x.voided_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ledger_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    unit = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    unit_price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    source_module = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    source_record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_revision = table.Column<int>(type: "integer", nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    payment_method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    on_behalf_of_household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reverses_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ledger_entries", x => x.id);
                    table.CheckConstraint("ck_ledger_entries_amount_positive", "amount > 0");
                    table.ForeignKey(
                        name: "fk_ledger_entries_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_entries_households_on_behalf_of_household_id",
                        column: x => x.on_behalf_of_household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_entries_ledger_entries_reverses_entry_id",
                        column: x => x.reverses_entry_id,
                        principalTable: "ledger_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_entries_settlement_periods_period_id",
                        column: x => x.period_id,
                        principalTable: "settlement_periods",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_entries_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "settlement_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    prepared_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    prepared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settlement_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_settlement_runs_settlement_periods_period_id",
                        column: x => x.period_id,
                        principalTable: "settlement_periods",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_settlement_runs_users_approved_by_user_id",
                        column: x => x.approved_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_settlement_runs_users_prepared_by_user_id",
                        column: x => x.prepared_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "settlement_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    carry_in = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    milk_earnings = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    deductions = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    payouts = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    closing_balance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settlement_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_settlement_lines_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_settlement_lines_settlement_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "settlement_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_actor_user_id",
                table: "ledger_entries",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_household_id_period_id_occurred_at",
                table: "ledger_entries",
                columns: new[] { "household_id", "period_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_on_behalf_of_household_id",
                table: "ledger_entries",
                column: "on_behalf_of_household_id");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_period_id",
                table: "ledger_entries",
                column: "period_id");

            migrationBuilder.CreateIndex(
                name: "ux_ledger_entries_reverses",
                table: "ledger_entries",
                column: "reverses_entry_id",
                unique: true,
                filter: "reverses_entry_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_ledger_entries_source",
                table: "ledger_entries",
                columns: new[] { "source_module", "source_record_id", "category", "source_revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_period_settings_updated_by_user_id",
                table: "period_settings",
                column: "updated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_price_items_code",
                table: "price_items",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_price_versions_created_by_user_id",
                table: "price_versions",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_price_versions_voided_by_user_id",
                table: "price_versions",
                column: "voided_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_price_versions_item_valid_from",
                table: "price_versions",
                columns: new[] { "price_item_id", "valid_from" },
                unique: true,
                filter: "voided_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_settlement_lines_household_id",
                table: "settlement_lines",
                column: "household_id");

            migrationBuilder.CreateIndex(
                name: "ix_settlement_lines_run_id_household_id",
                table: "settlement_lines",
                columns: new[] { "run_id", "household_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_settlement_periods_closed_by_user_id",
                table: "settlement_periods",
                column: "closed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_settlement_periods_start",
                table: "settlement_periods",
                column: "start_date",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_settlement_runs_approved_by_user_id",
                table: "settlement_runs",
                column: "approved_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_settlement_runs_prepared_by_user_id",
                table: "settlement_runs",
                column: "prepared_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_settlement_runs_period",
                table: "settlement_runs",
                column: "period_id",
                unique: true);

            // ---- Faz 2: veritabanı seviyesinde güvenceler (EF modeli bunları ifade edemez) ----

            // Dönemler çakışamaz (exclusion constraint; btree_gist gerekmez: yalnızca aralık &&).
            migrationBuilder.Sql(@"ALTER TABLE settlement_periods ADD CONSTRAINT ex_settlement_periods_no_overlap
EXCLUDE USING gist (daterange(start_date, end_date, '[]') WITH &&);");

            // Defter YALNIZCA EKLENİR: UPDATE/DELETE/TRUNCATE reddedilir (audit_logs ile aynı yaklaşım).
            migrationBuilder.Sql(@"
CREATE FUNCTION ledger_append_only_block() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'Cari hesap defteri yalnızca eklenir: % işlemi yapılamaz; düzeltme ters kayıtla yapılır.', TG_OP USING ERRCODE = 'MKP04';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_ledger_entries_no_update_delete BEFORE UPDATE OR DELETE ON ledger_entries
FOR EACH ROW EXECUTE FUNCTION ledger_append_only_block();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_ledger_entries_no_truncate BEFORE TRUNCATE ON ledger_entries
FOR EACH STATEMENT EXECUTE FUNCTION ledger_append_only_block();");

            // Fiyat sürümleri üzerine yazılmaz, silinmez: yeni sürüm yeni satırdır. TEK istisna: henüz yürürlüğe girmemiş (valid_from > now())
            // ve iptal edilmemiş bir sürüm iptal edilebilir; yalnızca voided_at/voided_by_user_id/void_reason alanları değişir.
            migrationBuilder.Sql(@"
CREATE FUNCTION price_versions_guard() RETURNS trigger AS $$
BEGIN
    IF TG_OP = 'UPDATE'
       AND OLD.voided_at IS NULL AND NEW.voided_at IS NOT NULL
       AND OLD.valid_from > now()
       AND (NEW.id, NEW.price_item_id, NEW.valid_from, NEW.price, NEW.note, NEW.created_at, NEW.created_by_user_id)
           IS NOT DISTINCT FROM (OLD.id, OLD.price_item_id, OLD.valid_from, OLD.price, OLD.note, OLD.created_at, OLD.created_by_user_id) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Fiyat geçmişi değiştirilemez: % işlemi yapılamaz; yalnızca henüz yürürlüğe girmemiş sürüm iptal edilebilir.', TG_OP USING ERRCODE = 'MKP06';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_price_versions_no_update_delete BEFORE UPDATE OR DELETE ON price_versions
FOR EACH ROW EXECUTE FUNCTION price_versions_guard();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_price_versions_no_truncate BEFORE TRUNCATE ON price_versions
FOR EACH STATEMENT EXECUTE FUNCTION price_versions_guard();");

            // Kapanan dönem yeniden açılamaz, tarih aralığı değiştirilemez, kapalı dönem silinemez.
            migrationBuilder.Sql(@"
CREATE FUNCTION settlement_periods_guard() RETURNS trigger AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF OLD.status = 'Closed' THEN
            RAISE EXCEPTION 'Kapanmış dönem silinemez.' USING ERRCODE = 'MKP07';
        END IF;
        RETURN OLD;
    END IF;
    IF OLD.status = 'Closed' THEN
        -- Kapalı dönemde hiçbir kolon değişmez (Closed->Closed dahil: closed_at, closed_by_user_id vb.).
        IF NEW IS DISTINCT FROM OLD THEN
            RAISE EXCEPTION 'Kapanmış dönem değiştirilemez.' USING ERRCODE = 'MKP07';
        END IF;
        RETURN NEW;
    END IF;
    IF NEW.start_date <> OLD.start_date OR NEW.end_date <> OLD.end_date THEN
        RAISE EXCEPTION 'Dönem tarih aralığı değiştirilemez.' USING ERRCODE = 'MKP07';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_settlement_periods_guard BEFORE UPDATE OR DELETE ON settlement_periods
FOR EACH ROW EXECUTE FUNCTION settlement_periods_guard();");

            // Kilitli döneme kayıt girilemez. Dönem satırı paylaşımlı kilitlenir (FOR SHARE): dönemi kapatan UPDATE, devam eden
            // eklemeler bitene kadar bekler; kapanıştan sonra gelen her ekleme 'Closed' görür ve reddedilir. Yarışta kayıt kaçmaz.
            migrationBuilder.Sql(@"
CREATE FUNCTION ledger_entries_guard_insert() RETURNS trigger AS $$
DECLARE p settlement_periods%ROWTYPE;
BEGIN
    SELECT * INTO p FROM settlement_periods WHERE id = NEW.period_id FOR SHARE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Dönem bulunamadı.' USING ERRCODE = 'MKP02';
    END IF;
    IF p.status <> 'Open' THEN
        RAISE EXCEPTION 'Dönem kilitli: kayıt eklenemez.' USING ERRCODE = 'MKP01';
    END IF;
    IF (NEW.occurred_at AT TIME ZONE 'Europe/Istanbul')::date NOT BETWEEN p.start_date AND p.end_date THEN
        RAISE EXCEPTION 'Kayıt zamanı dönem aralığı dışında.' USING ERRCODE = 'MKP03';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_ledger_entries_guard_insert BEFORE INSERT ON ledger_entries
FOR EACH ROW EXECUTE FUNCTION ledger_entries_guard_insert();");

            // Onaylanmış hakediş (çalıştırma + satırlar) değiştirilemez/silinemez.
            migrationBuilder.Sql(@"
CREATE FUNCTION settlement_runs_guard() RETURNS trigger AS $$
BEGIN
    IF OLD.status = 'Approved' THEN
        RAISE EXCEPTION 'Onaylanmış hakediş değiştirilemez.' USING ERRCODE = 'MKP05';
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_settlement_runs_guard BEFORE UPDATE OR DELETE ON settlement_runs
FOR EACH ROW EXECUTE FUNCTION settlement_runs_guard();");
            migrationBuilder.Sql(@"
CREATE FUNCTION settlement_lines_guard() RETURNS trigger AS $$
DECLARE run_status text; run_id uuid;
BEGIN
    IF TG_OP = 'DELETE' THEN run_id := OLD.run_id; ELSE run_id := NEW.run_id; END IF;
    SELECT status INTO run_status FROM settlement_runs WHERE id = run_id;
    IF run_status = 'Approved' THEN
        RAISE EXCEPTION 'Onaylanmış hakediş satırları değiştirilemez.' USING ERRCODE = 'MKP05';
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_settlement_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON settlement_lines
FOR EACH ROW EXECUTE FUNCTION settlement_lines_guard();");

            // Yeni izinleri MEVCUT rollere ekler (rol seed'i var olan rolleri güncellemez). İzin önbelleği bellekte olduğundan
            // migration sonrası uygulama yeniden başlatılmalıdır.
            migrationBuilder.Sql(@"INSERT INTO role_permissions (role_id, permission_code)
SELECT r.id, 'Ledger.Entry.Reverse' FROM roles r WHERE r.key = 'accounting'
ON CONFLICT DO NOTHING;");
            migrationBuilder.Sql(@"INSERT INTO role_permissions (role_id, permission_code)
SELECT r.id, 'Settlement.PeriodSettings.Manage' FROM roles r WHERE r.key = 'board'
ON CONFLICT DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission_code IN ('Ledger.Entry.Reverse', 'Settlement.PeriodSettings.Manage');");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_settlement_periods_guard ON settlement_periods;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_settlement_lines_guard ON settlement_lines;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_settlement_runs_guard ON settlement_runs;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_ledger_entries_guard_insert ON ledger_entries;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_ledger_entries_no_update_delete ON ledger_entries;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_ledger_entries_no_truncate ON ledger_entries;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_price_versions_no_update_delete ON price_versions;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_price_versions_no_truncate ON price_versions;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS settlement_periods_guard();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS price_versions_guard();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS settlement_lines_guard();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS settlement_runs_guard();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS ledger_entries_guard_insert();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS ledger_append_only_block();");

            migrationBuilder.DropTable(
                name: "ledger_entries");

            migrationBuilder.DropTable(
                name: "period_settings");

            migrationBuilder.DropTable(
                name: "price_versions");

            migrationBuilder.DropTable(
                name: "settlement_lines");

            migrationBuilder.DropTable(
                name: "price_items");

            migrationBuilder.DropTable(
                name: "settlement_runs");

            migrationBuilder.DropTable(
                name: "settlement_periods");
        }
    }
}
