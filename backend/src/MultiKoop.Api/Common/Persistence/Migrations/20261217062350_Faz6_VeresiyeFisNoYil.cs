using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz6_VeresiyeFisNoYil : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_credit_sales_receipt",
                table: "credit_sales");

            migrationBuilder.AddColumn<int>(
                name: "sale_year",
                table: "credit_sales",
                type: "integer",
                nullable: false,
                computedColumnSql: "(EXTRACT(YEAR FROM sale_date))::int",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "ux_credit_sales_receipt",
                table: "credit_sales",
                columns: new[] { "household_id", "receipt_no", "sale_year" },
                unique: true,
                filter: "receipt_no IS NOT NULL AND cancelled_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_credit_sales_receipt",
                table: "credit_sales");

            migrationBuilder.DropColumn(
                name: "sale_year",
                table: "credit_sales");

            migrationBuilder.CreateIndex(
                name: "ux_credit_sales_receipt",
                table: "credit_sales",
                columns: new[] { "household_id", "receipt_no" },
                unique: true,
                filter: "receipt_no IS NOT NULL AND cancelled_at IS NULL");
        }
    }
}
