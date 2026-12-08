using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Gemeinschaftsmerkmal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsJointAccount",
                table: "Accounts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // Accounts.Sharing trug vier Werte; der vierte hiess Shared (3) und bedeutete
            // Gemeinschaftskonto. Das ist eine fachliche Aussage ueber das Einzahlungssoll und
            // keine ueber den Zugriff — im Abfragefilter verhielt er sich seit jeher wie
            // Named (2). Entwurf 7.3, am 08.12.2026 entschieden.
            //
            // Die Reihenfolge ist nicht beliebig: Erst das Merkmal setzen, dann den Wert
            // umschreiben. Andersherum waere nach dem ersten Befehl nicht mehr zu erkennen,
            // welche Konten gemeint waren.
            migrationBuilder.Sql("UPDATE Accounts SET IsJointAccount = 1 WHERE Sharing = 3");
            migrationBuilder.Sql("UPDATE Accounts SET Sharing = 2 WHERE Sharing = 3");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Zurueck geht es nur fuer die Konten, die das Merkmal tragen — und sie landen
            // wieder auf dem vierten Wert. Ein Gemeinschaftskonto, das jemand inzwischen auf
            // "Haushalt" oder "privat" gestellt hat, verliert dabei diese Einstellung: Den
            // vierten Wert und die Zugriffsdimension zugleich gab es vorher nicht.
            migrationBuilder.Sql("UPDATE Accounts SET Sharing = 3 WHERE IsJointAccount = 1");

            migrationBuilder.DropColumn(
                name: "IsJointAccount",
                table: "Accounts");
        }
    }
}
