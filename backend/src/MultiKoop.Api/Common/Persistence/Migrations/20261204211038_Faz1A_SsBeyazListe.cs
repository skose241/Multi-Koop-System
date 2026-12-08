using Microsoft.EntityFrameworkCore.Migrations;
using MultiKoop.Api.Modules.Access.Permissions;

#nullable disable

namespace MultiKoop.Api.Common.Persistence.Migrations
{
    /// <summary>
    /// Mevcut veritabanlarında sistem sahibi rolünü belgedeki SS beyaz listesine göre budar (Alınan Kararlar 7).
    /// Liste C# sabitinden (<see cref="RoleSeed.SystemOwnerAllowedPermissions"/>) üretilir. Rollerin birleşimi (Karar 9) kullanıcıya
    /// bağlı olduğundan burada otomatik düzeltilmez; ihlal varsa açılış durur (kurtarma: README).
    /// </summary>
    public partial class Faz1A_SsBeyazListe : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var allowed = string.Join(", ", RoleSeed.SystemOwnerAllowedPermissions.Select(c => "'" + c.Replace("'", "''") + "'"));
            migrationBuilder.Sql(
                "DELETE FROM role_permissions " +
                "WHERE role_id IN (SELECT id FROM roles WHERE key = 'system-owner' OR forbids_financial_permissions) " +
                $"AND permission_code NOT IN ({allowed});");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Budanan izinler geri getirilmez (beyaz liste dışındaydılar).
        }
    }
}
