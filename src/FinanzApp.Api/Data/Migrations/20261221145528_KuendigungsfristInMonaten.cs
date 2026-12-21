using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class KuendigungsfristInMonaten : Migration
    {
        /// <inheritdoc />
        /// <remarks>
        /// Nur umbenannt, nicht umgerechnet. Am 21.12.2026 stand die Frist bei jedem
        /// Vertrag im Bestand auf null, in Betrieb und Labor gleichermassen - es gab
        /// nichts umzurechnen, und aus "0 Wochen" wird richtig "0 Monate".
        ///
        /// Stuende irgendwo eine Zahl ungleich null, waere diese Migration falsch: Aus
        /// "4 Wochen" wuerden "4 Monate", also das Siebenfache an Vorlauf. Wer sie auf
        /// einem fremden Bestand laufen laesst, prueft das vorher.
        /// </remarks>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "NoticePeriodWeeks",
                table: "Contracts",
                newName: "NoticePeriodMonths");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "NoticePeriodMonths",
                table: "Contracts",
                newName: "NoticePeriodWeeks");
        }
    }
}
