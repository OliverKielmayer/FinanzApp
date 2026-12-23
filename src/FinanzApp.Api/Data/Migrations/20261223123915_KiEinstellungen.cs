using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class KiEinstellungen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AiSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    LocalEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    LocalUrl = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    LocalModel = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    LocalReadsDocuments = table.Column<bool>(type: "INTEGER", nullable: false),
                    LocalReaderModel = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ClaudeEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    ClaudeSecretCipher = table.Column<string>(type: "TEXT", nullable: false),
                    ClaudeModel = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ChangedByUserId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiSettings", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiSettings");
        }
    }
}
