using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Personen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "People",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    HouseholdId = table.Column<int>(type: "INTEGER", nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    GivenName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    FamilyName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    BirthDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    UserId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_People", x => x.Id);
                    table.ForeignKey(
                        name: "FK_People_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_People_HouseholdId",
                table: "People",
                column: "HouseholdId");

            migrationBuilder.CreateIndex(
                name: "IX_People_UserId",
                table: "People",
                column: "UserId",
                unique: true,
                filter: "\"UserId\" IS NOT NULL");

            // Zu jedem vorhandenen Zugang die zugehoerige Person. Ohne diesen Nachtrag stuende
            // die Tabelle leer da, und jede spaetere Zuordnung muesste von Hand beginnen.
            //
            // CreatedAt kommt aus dem Benutzer und nicht aus der Uhr: Die Person gab es, seit es
            // den Zugang gibt. Ein Zeitstempel von heute wuerde behaupten, alle Haushalts-
            // mitglieder seien am Tag der Migration entstanden.
            //
            // Bewusst ohne Datumsfunktion geschrieben, damit derselbe Satz auf SQLite und auf
            // SQL Server laeuft — der Anbieterwechsel soll an keiner Migration haengen.
            migrationBuilder.Sql(
                """
                INSERT INTO People (HouseholdId, DisplayName, UserId, CreatedAt)
                SELECT HouseholdId, Name, Id, CreatedAt FROM Users
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "People");
        }
    }
}
