using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz4_Veteriner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vet_customers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    vet_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    phone = table.Column<string>(type: "character varying(13)", maxLength: 13, nullable: false),
                    village = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_customers", x => x.id);
                    table.ForeignKey(
                        name: "fk_vet_customers_users_vet_user_id",
                        column: x => x.vet_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_price_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    vet_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    unit = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_price_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_vet_price_items_users_vet_user_id",
                        column: x => x.vet_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_animals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ear_tag = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    species = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    breed = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    sex = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    birth_date = table.Column<DateOnly>(type: "date", nullable: true),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status_date = table.Column<DateOnly>(type: "date", nullable: true),
                    owner_household_id = table.Column<Guid>(type: "uuid", nullable: true),
                    owner_customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    turkvet_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    turkvet_synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    turkvet_ref = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_animals", x => x.id);
                    table.CheckConstraint("ck_vet_animals_ear_tag", "ear_tag ~ '^[A-Z0-9-]{4,20}$'");
                    table.CheckConstraint("ck_vet_animals_one_owner", "(owner_household_id IS NOT NULL)::int + (owner_customer_id IS NOT NULL)::int = 1");
                    table.ForeignKey(
                        name: "fk_vet_animals_households_owner_household_id",
                        column: x => x.owner_household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_animals_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_animals_vet_customers_owner_customer_id",
                        column: x => x.owner_customer_id,
                        principalTable: "vet_customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    vet_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_payments", x => x.id);
                    table.CheckConstraint("ck_vet_payments_amount", "amount > 0");
                    table.CheckConstraint("ck_vet_payments_one_party", "(household_id IS NOT NULL)::int + (customer_id IS NOT NULL)::int = 1");
                    table.ForeignKey(
                        name: "fk_vet_payments_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_payments_users_vet_user_id",
                        column: x => x.vet_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_payments_vet_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "vet_customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    vet_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    performed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    internal_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    next_check_date = table.Column<DateOnly>(type: "date", nullable: true),
                    next_check_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    service_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    medicine_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_records", x => x.id);
                    table.CheckConstraint("ck_vet_records_one_party", "(household_id IS NOT NULL)::int + (customer_id IS NOT NULL)::int = 1");
                    table.CheckConstraint("ck_vet_records_totals", "service_total >= 0 AND medicine_total >= 0 AND total = service_total + medicine_total");
                    table.ForeignKey(
                        name: "fk_vet_records_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_records_users_vet_user_id",
                        column: x => x.vet_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_records_vet_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "vet_customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_price_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    price_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_price_versions", x => x.id);
                    table.CheckConstraint("ck_vet_price_versions_price", "price >= 0");
                    table.ForeignKey(
                        name: "fk_vet_price_versions_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_price_versions_vet_price_items_price_item_id",
                        column: x => x.price_item_id,
                        principalTable: "vet_price_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_animal_notes",
                columns: table => new
                {
                    animal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vet_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_animal_notes", x => new { x.animal_id, x.vet_user_id });
                    table.ForeignKey(
                        name: "fk_vet_animal_notes_users_vet_user_id",
                        column: x => x.vet_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_animal_notes_vet_animals_animal_id",
                        column: x => x.animal_id,
                        principalTable: "vet_animals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_animal_ownerships",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    animal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_animal_ownerships", x => x.id);
                    table.CheckConstraint("ck_vet_animal_ownerships_one_owner", "(household_id IS NOT NULL)::int + (customer_id IS NOT NULL)::int = 1");
                    table.ForeignKey(
                        name: "fk_vet_animal_ownerships_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_animal_ownerships_users_changed_by_user_id",
                        column: x => x.changed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_animal_ownerships_vet_animals_animal_id",
                        column: x => x.animal_id,
                        principalTable: "vet_animals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_animal_ownerships_vet_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "vet_customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_payment_allocations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_payment_allocations", x => x.id);
                    table.CheckConstraint("ck_vet_payment_allocations_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_vet_payment_allocations_vet_payments_payment_id",
                        column: x => x.payment_id,
                        principalTable: "vet_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_payment_allocations_vet_records_record_id",
                        column: x => x.record_id,
                        principalTable: "vet_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_record_animals",
                columns: table => new
                {
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    animal_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_record_animals", x => new { x.record_id, x.animal_id });
                    table.ForeignKey(
                        name: "fk_vet_record_animals_vet_animals_animal_id",
                        column: x => x.animal_id,
                        principalTable: "vet_animals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_record_animals_vet_records_record_id",
                        column: x => x.record_id,
                        principalTable: "vet_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_record_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    price_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    unit = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_record_lines", x => x.id);
                    table.CheckConstraint("ck_vet_record_lines_price", "unit_price >= 0 AND amount >= 0");
                    table.CheckConstraint("ck_vet_record_lines_qty", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_vet_record_lines_vet_price_items_price_item_id",
                        column: x => x.price_item_id,
                        principalTable: "vet_price_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_record_lines_vet_records_record_id",
                        column: x => x.record_id,
                        principalTable: "vet_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_record_revisions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    old_snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    new_snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    old_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    new_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_record_revisions", x => x.id);
                    table.ForeignKey(
                        name: "fk_vet_record_revisions_users_changed_by_user_id",
                        column: x => x.changed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_record_revisions_vet_records_record_id",
                        column: x => x.record_id,
                        principalTable: "vet_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vet_reminders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    check_date = table.Column<DateOnly>(type: "date", nullable: false),
                    check_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    send_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vet_reminders", x => x.id);
                    table.ForeignKey(
                        name: "fk_vet_reminders_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vet_reminders_vet_records_record_id",
                        column: x => x.record_id,
                        principalTable: "vet_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_vet_animal_notes_vet_user_id",
                table: "vet_animal_notes",
                column: "vet_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_animal_ownerships_animal_id_valid_from",
                table: "vet_animal_ownerships",
                columns: new[] { "animal_id", "valid_from" });

            migrationBuilder.CreateIndex(
                name: "ix_vet_animal_ownerships_changed_by_user_id",
                table: "vet_animal_ownerships",
                column: "changed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_animal_ownerships_customer_id",
                table: "vet_animal_ownerships",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_animal_ownerships_household_id",
                table: "vet_animal_ownerships",
                column: "household_id");

            migrationBuilder.CreateIndex(
                name: "ux_vet_animal_ownerships_current",
                table: "vet_animal_ownerships",
                column: "animal_id",
                unique: true,
                filter: "valid_to IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_vet_animals_created_by_user_id",
                table: "vet_animals",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_animals_owner_customer_id",
                table: "vet_animals",
                column: "owner_customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_animals_owner_household_id",
                table: "vet_animals",
                column: "owner_household_id");

            migrationBuilder.CreateIndex(
                name: "ux_vet_animals_ear_tag",
                table: "vet_animals",
                column: "ear_tag",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_vet_customers_vet_phone",
                table: "vet_customers",
                columns: new[] { "vet_user_id", "phone" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vet_payment_allocations_record_id",
                table: "vet_payment_allocations",
                column: "record_id");

            migrationBuilder.CreateIndex(
                name: "ux_vet_payment_allocations_pair",
                table: "vet_payment_allocations",
                columns: new[] { "payment_id", "record_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vet_payments_customer",
                table: "vet_payments",
                column: "customer_id",
                filter: "customer_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_vet_payments_household",
                table: "vet_payments",
                column: "household_id",
                filter: "household_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_vet_payments_vet_user_id_paid_at",
                table: "vet_payments",
                columns: new[] { "vet_user_id", "paid_at" });

            migrationBuilder.CreateIndex(
                name: "ux_vet_payments_vet_request",
                table: "vet_payments",
                columns: new[] { "vet_user_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_vet_price_items_vet_kind_name",
                table: "vet_price_items",
                columns: new[] { "vet_user_id", "kind", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vet_price_versions_created_by_user_id",
                table: "vet_price_versions",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_price_versions_price_item_id_valid_from",
                table: "vet_price_versions",
                columns: new[] { "price_item_id", "valid_from" });

            migrationBuilder.CreateIndex(
                name: "ix_vet_record_animals_animal_id",
                table: "vet_record_animals",
                column: "animal_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_record_lines_price_item_id",
                table: "vet_record_lines",
                column: "price_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_record_lines_record_id",
                table: "vet_record_lines",
                column: "record_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_record_revisions_changed_by_user_id",
                table: "vet_record_revisions",
                column: "changed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_vet_record_revisions_revision",
                table: "vet_record_revisions",
                columns: new[] { "record_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vet_records_customer_id",
                table: "vet_records",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_vet_records_household_id_performed_at",
                table: "vet_records",
                columns: new[] { "household_id", "performed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_vet_records_vet_next_check",
                table: "vet_records",
                columns: new[] { "vet_user_id", "next_check_date" },
                filter: "next_check_date IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_vet_records_vet_user_id_customer_id",
                table: "vet_records",
                columns: new[] { "vet_user_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_vet_records_vet_user_id_performed_at",
                table: "vet_records",
                columns: new[] { "vet_user_id", "performed_at" });

            migrationBuilder.CreateIndex(
                name: "ux_vet_records_vet_request",
                table: "vet_records",
                columns: new[] { "vet_user_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vet_reminders_due",
                table: "vet_reminders",
                column: "send_at",
                filter: "sent_at IS NULL AND cancelled_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_vet_reminders_household_id",
                table: "vet_reminders",
                column: "household_id");

            migrationBuilder.CreateIndex(
                name: "ux_vet_reminders_record",
                table: "vet_reminders",
                column: "record_id",
                unique: true);

            // ---- Veteriner değiştirilemezlik kuralları (MKP10-MKP13) ----
            // Fiyat sürümleri yalnızca eklenir (üzerine yazılmaz).
            migrationBuilder.Sql(@"
CREATE FUNCTION vet_price_versions_append_only() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'Veteriner fiyat geçmişi değiştirilemez: % işlemi yapılamaz; yeni fiyat yeni sürüm olarak eklenir.', TG_OP USING ERRCODE = 'MKP10';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_price_versions_append_only BEFORE UPDATE OR DELETE ON vet_price_versions
FOR EACH ROW EXECUTE FUNCTION vet_price_versions_append_only();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_price_versions_no_truncate BEFORE TRUNCATE ON vet_price_versions
FOR EACH STATEMENT EXECUTE FUNCTION vet_price_versions_append_only();");

            // Ödeme dağıtımları değiştirilemez; ödeme iptalinde silinmez, ödeme iptal işaretlenir ve dağıtımlar sayılmaz.
            migrationBuilder.Sql(@"
CREATE FUNCTION vet_payment_allocations_immutable() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'Veteriner ödeme dağıtımı değiştirilemez: % işlemi yapılamaz; ödeme iptal edilerek geri alınır.', TG_OP USING ERRCODE = 'MKP11';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_payment_allocations_immutable BEFORE UPDATE OR DELETE ON vet_payment_allocations
FOR EACH ROW EXECUTE FUNCTION vet_payment_allocations_immutable();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_payment_allocations_no_truncate BEFORE TRUNCATE ON vet_payment_allocations
FOR EACH STATEMENT EXECUTE FUNCTION vet_payment_allocations_immutable();");

            // Ödeme: silinmez; yalnızca BİR KEZ iptal edilebilir (iptal alanları dışında hiçbir alan değişmez).
            migrationBuilder.Sql(@"
CREATE FUNCTION vet_payments_guard() RETURNS trigger AS $$
BEGIN
    IF TG_OP = 'UPDATE' THEN
        IF (NEW.id, NEW.vet_user_id, NEW.household_id, NEW.customer_id, NEW.paid_at, NEW.amount, NEW.method, NEW.note, NEW.request_id, NEW.created_at)
               IS NOT DISTINCT FROM
           (OLD.id, OLD.vet_user_id, OLD.household_id, OLD.customer_id, OLD.paid_at, OLD.amount, OLD.method, OLD.note, OLD.request_id, OLD.created_at)
           AND OLD.cancelled_at IS NULL AND NEW.cancelled_at IS NOT NULL AND NEW.cancelled_by_user_id IS NOT NULL AND NEW.cancel_reason IS NOT NULL THEN
            RETURN NEW;
        END IF;
    END IF;
    RAISE EXCEPTION 'Veteriner ödemesi değiştirilemez ve silinemez; yalnızca bir kez iptal edilebilir.' USING ERRCODE = 'MKP12';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_payments_guard BEFORE UPDATE OR DELETE ON vet_payments
FOR EACH ROW EXECUTE FUNCTION vet_payments_guard();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_payments_no_truncate BEFORE TRUNCATE ON vet_payments
FOR EACH STATEMENT EXECUTE FUNCTION vet_payments_guard();");

            // İşlem düzeltme geçmişi yalnızca eklenir; işlem silinmez (iptal edilir; düzeltme güncellemesi serbesttir).
            migrationBuilder.Sql(@"
CREATE FUNCTION vet_records_no_delete() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'Veteriner işlemi silinemez (iptal edilir) ve düzeltme geçmişi yalnızca eklenir: % işlemi yapılamaz.', TG_OP USING ERRCODE = 'MKP13';
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_records_no_delete BEFORE DELETE ON vet_records
FOR EACH ROW EXECUTE FUNCTION vet_records_no_delete();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_records_no_truncate BEFORE TRUNCATE ON vet_records
FOR EACH STATEMENT EXECUTE FUNCTION vet_records_no_delete();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_record_revisions_append_only BEFORE UPDATE OR DELETE ON vet_record_revisions
FOR EACH ROW EXECUTE FUNCTION vet_records_no_delete();");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_record_revisions_no_truncate BEFORE TRUNCATE ON vet_record_revisions
FOR EACH STATEMENT EXECUTE FUNCTION vet_records_no_delete();");

            // Yeni izinler MEVCUT veteriner rolüne eklenir (rol seed'i var olan rolleri güncellemez). İzin önbelleği bellekte olduğundan
            // migration sonrası uygulama yeniden başlatılmalıdır.
            migrationBuilder.Sql(@"INSERT INTO role_permissions (role_id, permission_code)
SELECT r.id, p.code FROM roles r CROSS JOIN (VALUES ('Vet.Prices.Manage'), ('Vet.Customers.Manage'), ('Vet.Reports.View')) AS p(code)
WHERE r.key = 'veterinarian'
ON CONFLICT DO NOTHING;");

            // Savunma (MKP14): dağıtım ile işlem aynı veteriner/müşteriye ait olmalı, işlem iptal edilmemiş olmalı ve (iptal edilmemiş ödemelerin) dağıtım toplamı
            // işlem tutarını aşamaz; işlem tutarı sonradan dağıtılmış ödemenin altına indirilemez ve ödemesi varken iptal edilemez. Uygulama kilidi ana korumadır.
            migrationBuilder.Sql(@"
CREATE FUNCTION vet_payment_allocations_guard() RETURNS trigger AS $$
DECLARE
    pay vet_payments%ROWTYPE;
    rec vet_records%ROWTYPE;
    allocated numeric;
BEGIN
    SELECT * INTO pay FROM vet_payments WHERE id = NEW.payment_id;
    SELECT * INTO rec FROM vet_records WHERE id = NEW.record_id;
    IF pay.vet_user_id <> rec.vet_user_id OR pay.household_id IS DISTINCT FROM rec.household_id OR pay.customer_id IS DISTINCT FROM rec.customer_id THEN
        RAISE EXCEPTION 'Ödeme dağıtımı farklı veteriner/müşteriye ait bir işleme yapılamaz.' USING ERRCODE = 'MKP14';
    END IF;
    IF rec.status <> 'Active' THEN
        RAISE EXCEPTION 'İptal edilmiş işleme ödeme dağıtılamaz.' USING ERRCODE = 'MKP14';
    END IF;
    SELECT COALESCE(SUM(a.amount), 0) INTO allocated
    FROM vet_payment_allocations a JOIN vet_payments p ON p.id = a.payment_id
    WHERE a.record_id = NEW.record_id AND p.cancelled_at IS NULL;
    IF allocated + NEW.amount > rec.total THEN
        RAISE EXCEPTION 'Dağıtılan toplam tutar işlem tutarını aşıyor.' USING ERRCODE = 'MKP14';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_payment_allocations_guard BEFORE INSERT ON vet_payment_allocations
FOR EACH ROW EXECUTE FUNCTION vet_payment_allocations_guard();");
            migrationBuilder.Sql(@"
CREATE FUNCTION vet_records_total_guard() RETURNS trigger AS $$
DECLARE
    allocated numeric;
BEGIN
    IF NEW.total < OLD.total OR (NEW.status = 'Cancelled' AND OLD.status <> 'Cancelled') THEN
        SELECT COALESCE(SUM(a.amount), 0) INTO allocated
        FROM vet_payment_allocations a JOIN vet_payments p ON p.id = a.payment_id
        WHERE a.record_id = NEW.id AND p.cancelled_at IS NULL;
        IF NEW.total < allocated OR (NEW.status = 'Cancelled' AND allocated > 0) THEN
            RAISE EXCEPTION 'İşlem tutarı dağıtılmış ödemenin altına düşürülemez; ödemesi olan işlem iptal edilemez.' USING ERRCODE = 'MKP14';
        END IF;
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;");
            migrationBuilder.Sql(@"CREATE TRIGGER trg_vet_records_total_guard BEFORE UPDATE OF total, status ON vet_records
FOR EACH ROW EXECUTE FUNCTION vet_records_total_guard();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_records_total_guard ON vet_records;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_payment_allocations_guard ON vet_payment_allocations;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS vet_records_total_guard();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS vet_payment_allocations_guard();");
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission_code IN ('Vet.Prices.Manage', 'Vet.Customers.Manage', 'Vet.Reports.View');");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_record_revisions_no_truncate ON vet_record_revisions;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_record_revisions_append_only ON vet_record_revisions;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_records_no_truncate ON vet_records;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_records_no_delete ON vet_records;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_payments_no_truncate ON vet_payments;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_payments_guard ON vet_payments;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_payment_allocations_no_truncate ON vet_payment_allocations;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_payment_allocations_immutable ON vet_payment_allocations;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_price_versions_no_truncate ON vet_price_versions;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_vet_price_versions_append_only ON vet_price_versions;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS vet_records_no_delete();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS vet_payments_guard();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS vet_payment_allocations_immutable();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS vet_price_versions_append_only();");

            migrationBuilder.DropTable(
                name: "vet_animal_notes");

            migrationBuilder.DropTable(
                name: "vet_animal_ownerships");

            migrationBuilder.DropTable(
                name: "vet_payment_allocations");

            migrationBuilder.DropTable(
                name: "vet_price_versions");

            migrationBuilder.DropTable(
                name: "vet_record_animals");

            migrationBuilder.DropTable(
                name: "vet_record_lines");

            migrationBuilder.DropTable(
                name: "vet_record_revisions");

            migrationBuilder.DropTable(
                name: "vet_reminders");

            migrationBuilder.DropTable(
                name: "vet_payments");

            migrationBuilder.DropTable(
                name: "vet_animals");

            migrationBuilder.DropTable(
                name: "vet_price_items");

            migrationBuilder.DropTable(
                name: "vet_records");

            migrationBuilder.DropTable(
                name: "vet_customers");
        }
    }
}
