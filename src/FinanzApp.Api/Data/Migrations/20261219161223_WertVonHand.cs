using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class WertVonHand : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ByHand",
                table: "DocumentExtractions",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExtractions_DocumentId_FieldKey",
                table: "DocumentExtractions",
                columns: new[] { "DocumentId", "FieldKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DocumentExtractions_DocumentId_FieldKey",
                table: "DocumentExtractions");

            migrationBuilder.DropColumn(
                name: "ByHand",
                table: "DocumentExtractions");
        }
    }
}
