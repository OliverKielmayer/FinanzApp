using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class GelesenesZielobjekt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ReadTargetAt",
                table: "ScanInbox",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReadTargetId",
                table: "ScanInbox",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReadTargetType",
                table: "ScanInbox",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReadTargetAt",
                table: "ScanInbox");

            migrationBuilder.DropColumn(
                name: "ReadTargetId",
                table: "ScanInbox");

            migrationBuilder.DropColumn(
                name: "ReadTargetType",
                table: "ScanInbox");
        }
    }
}
