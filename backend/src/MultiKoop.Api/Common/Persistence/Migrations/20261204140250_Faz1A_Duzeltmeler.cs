using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz1A_Duzeltmeler : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "details",
                table: "audit_logs",
                type: "jsonb",
                nullable: true);

            // Veri düzeltmesi (belge: Alınan Kararlar 5-7). Rol seed'i var olan rolü ezmediği için, daha önce kurulmuş
            // veritabanlarında yeni matris burada uygulanır: sistem sahibinden hane ekleme/düzenleme ve Excel aktarımı çıkar,
            // yönetim kuruluna mali rol atama ve mali izin düzenleme izinleri eklenir.
            migrationBuilder.Sql(@"
DELETE FROM role_permissions
 WHERE role_id IN (SELECT id FROM roles WHERE key = 'system-owner')
   AND permission_code IN ('Households.Manage', 'Households.Import');
INSERT INTO role_permissions (role_id, permission_code)
SELECT r.id, p.code FROM roles r
CROSS JOIN (VALUES ('Users.FinancialRoles.Manage'), ('Roles.FinancialPermissions.Manage')) AS p(code)
 WHERE r.key = 'board'
ON CONFLICT DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "details",
                table: "audit_logs");

            migrationBuilder.Sql(@"
DELETE FROM role_permissions
 WHERE role_id IN (SELECT id FROM roles WHERE key = 'board')
   AND permission_code IN ('Users.FinancialRoles.Manage', 'Roles.FinancialPermissions.Manage');
INSERT INTO role_permissions (role_id, permission_code)
SELECT r.id, p.code FROM roles r
CROSS JOIN (VALUES ('Households.Manage'), ('Households.Import')) AS p(code)
 WHERE r.key = 'system-owner'
ON CONFLICT DO NOTHING;");
        }
    }
}
