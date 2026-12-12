using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Faz6_VeresiyeTarihIzni : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Yeni izin MEVCUT muhasebe rolüne eklenir (rol seed'i var olan rolleri güncellemez); izin önbelleği bellekte olduğundan migration sonrası uygulama yeniden başlatılmalıdır.
            migrationBuilder.Sql(@"INSERT INTO role_permissions (role_id, permission_code)
SELECT r.id, 'Credit.Sale.CreateAnyDate' FROM roles r WHERE r.key = 'accounting'
ON CONFLICT DO NOTHING;");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission_code = 'Credit.Sale.CreateAnyDate';");

        }
    }
}
