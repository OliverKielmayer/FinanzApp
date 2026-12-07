using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Rechtestufe : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Level",
                table: "AccountShares",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // Was bisher galt, gilt weiter: Wer namentlich auf einem Konto steht, sah es und
            // durfte daran arbeiten, soweit seine Rolle es zuliess. Das ist Write (2). Ohne
            // diesen Nachtrag stuenden alle vorhandenen Freigaben auf None und naehmen den
            // Benannten das Konto weg — eine Verhaltensaenderung, die niemand gewollt hat.
            migrationBuilder.Sql("UPDATE AccountShares SET Level = 2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Level",
                table: "AccountShares");
        }
    }
}
