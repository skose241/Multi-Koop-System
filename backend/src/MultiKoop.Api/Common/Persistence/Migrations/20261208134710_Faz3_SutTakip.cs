using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz3_SutTakip : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "milk_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    collection_date = table.Column<DateOnly>(type: "date", nullable: false),
                    session = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    read_kg = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    device_reading_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    corrected_kg = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    collector_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_off_route = table.Column<bool>(type: "boolean", nullable: false),
                    measured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_corrected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_milk_records", x => x.id);
                    table.CheckConstraint("ck_milk_records_corrected_kg", "corrected_kg IS NULL OR corrected_kg > 0");
                    table.CheckConstraint("ck_milk_records_read_kg", "read_kg > 0");
                    table.ForeignKey(
                        name: "fk_milk_records_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_milk_records_users_collector_user_id",
                        column: x => x.collector_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "milk_routes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_milk_routes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "milk_corrections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    milk_record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    old_kg = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    new_kg = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    corrected_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    corrected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_milk_corrections", x => x.id);
                    table.CheckConstraint("ck_milk_corrections_new_kg", "new_kg > 0");
                    table.CheckConstraint("ck_milk_corrections_old_kg", "old_kg > 0");
                    table.ForeignKey(
                        name: "fk_milk_corrections_milk_records_milk_record_id",
                        column: x => x.milk_record_id,
                        principalTable: "milk_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_milk_corrections_users_corrected_by_user_id",
                        column: x => x.corrected_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "milk_route_collectors",
                columns: table => new
                {
                    route_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_milk_route_collectors", x => new { x.route_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_milk_route_collectors_milk_routes_route_id",
                        column: x => x.route_id,
                        principalTable: "milk_routes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_milk_route_collectors_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "milk_route_households",
                columns: table => new
                {
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    route_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_milk_route_households", x => x.household_id);
                    table.CheckConstraint("ck_milk_route_households_order", "sort_order >= 1");
                    table.ForeignKey(
                        name: "fk_milk_route_households_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_milk_route_households_milk_routes_route_id",
                        column: x => x.route_id,
                        principalTable: "milk_routes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_milk_corrections_corrected_by_user_id",
                table: "milk_corrections",
                column: "corrected_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_milk_corrections_revision",
                table: "milk_corrections",
                columns: new[] { "milk_record_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_milk_records_collection_date_session",
                table: "milk_records",
                columns: new[] { "collection_date", "session" });

            migrationBuilder.CreateIndex(
                name: "ix_milk_records_collector_user_id_collection_date",
                table: "milk_records",
                columns: new[] { "collector_user_id", "collection_date" });

            migrationBuilder.CreateIndex(
                name: "ux_milk_records_cell",
                table: "milk_records",
                columns: new[] { "household_id", "collection_date", "session" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_milk_records_client",
                table: "milk_records",
                column: "client_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_milk_route_collectors_user_id",
                table: "milk_route_collectors",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_milk_route_households_route_id_sort_order",
                table: "milk_route_households",
                columns: new[] { "route_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ux_milk_route_households_household",
                table: "milk_route_households",
                column: "household_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_milk_routes_name",
                table: "milk_routes",
                column: "name",
                unique: true);

            // Süt kaydı: OKUNAN değer ve kimlik alanları HİÇ değişmez, kayıt silinmez; yalnızca düzeltme alanları (corrected_kg, revision, last_corrected_at) güncellenir; düzeltmede revizyon tam 1 artar, aksi halde değişmez.
            migrationBuilder.Sql(@"
CREATE FUNCTION milk_records_guard() RETURNS trigger AS $$
BEGIN
    IF TG_OP = 'UPDATE'
       AND (NEW.id, NEW.client_id, NEW.household_id, NEW.collection_date, NEW.session, NEW.read_kg, NEW.source, NEW.device_reading_id,
            NEW.collector_user_id, NEW.is_off_route, NEW.measured_at, NEW.created_at)
           IS NOT DISTINCT FROM (OLD.id, OLD.client_id, OLD.household_id, OLD.collection_date, OLD.session, OLD.read_kg, OLD.source, OLD.device_reading_id,
            OLD.collector_user_id, OLD.is_off_route, OLD.measured_at, OLD.created_at)
       AND (
            -- düzeltme alanları değişiyorsa revizyon tam 1 artmalı; değişmiyorsa revizyon da değişmemeli
            (NEW.corrected_kg IS DISTINCT FROM OLD.corrected_kg OR NEW.last_corrected_at IS DISTINCT FROM OLD.last_corrected_at)
                AND NEW.revision = OLD.revision + 1
            OR NEW.corrected_kg IS NOT DISTINCT FROM OLD.corrected_kg AND NEW.last_corrected_at IS NOT DISTINCT FROM OLD.last_corrected_at
                AND NEW.revision = OLD.revision
       ) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Süt kaydının okunan değeri ve kimlik alanları değiştirilemez, kayıt silinemez; değişiklik düzeltme ile yapılır.' USING ERRCODE = 'MKP08';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_milk_records_guard BEFORE UPDATE OR DELETE ON milk_records
FOR EACH ROW EXECUTE FUNCTION milk_records_guard();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_milk_records_no_truncate BEFORE TRUNCATE ON milk_records
FOR EACH STATEMENT EXECUTE FUNCTION milk_records_guard();");

            // Düzeltme geçmişi yalnızca eklenir.
            migrationBuilder.Sql(@"
CREATE FUNCTION milk_corrections_append_only() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'Süt düzeltme geçmişi yalnızca eklenir: % işlemi yapılamaz.', TG_OP USING ERRCODE = 'MKP09';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_milk_corrections_append_only BEFORE UPDATE OR DELETE ON milk_corrections
FOR EACH ROW EXECUTE FUNCTION milk_corrections_append_only();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_milk_corrections_no_truncate BEFORE TRUNCATE ON milk_corrections
FOR EACH STATEMENT EXECUTE FUNCTION milk_corrections_append_only();");

            // Yeni izin MEVCUT muhasebe rolüne eklenir (rol seed'i var olan rolleri güncellemez). İzin önbelleği bellekte olduğundan
            // migration sonrası uygulama yeniden başlatılmalıdır.
            migrationBuilder.Sql(@"INSERT INTO role_permissions (role_id, permission_code)
SELECT r.id, 'Milk.Routes.Manage' FROM roles r WHERE r.key = 'accounting'
ON CONFLICT DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission_code = 'Milk.Routes.Manage';");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_milk_corrections_no_truncate ON milk_corrections;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_milk_corrections_append_only ON milk_corrections;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_milk_records_no_truncate ON milk_records;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_milk_records_guard ON milk_records;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS milk_corrections_append_only();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS milk_records_guard();");
            migrationBuilder.DropTable(
                name: "milk_corrections");

            migrationBuilder.DropTable(
                name: "milk_route_collectors");

            migrationBuilder.DropTable(
                name: "milk_route_households");

            migrationBuilder.DropTable(
                name: "milk_records");

            migrationBuilder.DropTable(
                name: "milk_routes");
        }
    }
}
