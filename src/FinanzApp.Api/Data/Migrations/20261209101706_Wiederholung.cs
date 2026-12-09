using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Wiederholung : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TaskItems_HouseholdId_Source_SourceType_SourceId",
                table: "TaskItems");

            migrationBuilder.AddColumn<DateOnly>(
                name: "RepeatAnchor",
                table: "TaskItems",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RepeatEvery",
                table: "TaskItems",
                type: "INTEGER",
                nullable: false,

                // Eins, nicht null: Ein Abstand von null Einheiten waere ein Schritt ohne
                // Fortschritt. Die vorhandenen Vorgaenge wiederholen sich nicht, lesen die
                // Spalte also nie — aber eine Zahl, die nirgends gelten darf, steht nicht in
                // einer Tabelle, nur weil gerade niemand hinsieht.
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "RepeatUnit",
                table: "TaskItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TaskItems_HouseholdId_Source_SourceType_SourceId",
                table: "TaskItems",
                columns: new[] { "HouseholdId", "Source", "SourceType", "SourceId" },
                unique: true,
                filter: "\"SourceId\" IS NOT NULL AND \"State\" <> 2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TaskItems_HouseholdId_Source_SourceType_SourceId",
                table: "TaskItems");

            migrationBuilder.DropColumn(
                name: "RepeatAnchor",
                table: "TaskItems");

            migrationBuilder.DropColumn(
                name: "RepeatEvery",
                table: "TaskItems");

            migrationBuilder.DropColumn(
                name: "RepeatUnit",
                table: "TaskItems");

            migrationBuilder.CreateIndex(
                name: "IX_TaskItems_HouseholdId_Source_SourceType_SourceId",
                table: "TaskItems",
                columns: new[] { "HouseholdId", "Source", "SourceType", "SourceId" },
                unique: true,
                filter: "\"SourceId\" IS NOT NULL");
        }
    }
}
