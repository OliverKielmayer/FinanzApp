using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class WerteAbhakenNachtrag : Migration
    {
        /// <inheritdoc />
        /// <remarks>
        /// Holt nach, was der Knopf "Nichts zu uebernehmen" bis heute offen liess.
        ///
        /// Er schloss den Vorgang und liess die gelesenen Werte unbestaetigt stehen. Am Beleg
        /// zaehlte danach weiter "N gelesene Angaben stehen noch nicht im Objekt", im
        /// Scaneingang zaehlten sie mit -- und der einzige Weg, sie abzuhaken, war derselbe
        /// Vorgang, den man gerade geschlossen hatte. Kuenftig faellt beides in einem Zug
        /// (TaskService.WerteAbhakenAsync); dieser Satz raeumt die Altfaelle weg.
        ///
        /// Nur, wo der Vorgang wirklich geschlossen wurde. Ein offener bedeutet, dass die
        /// Entscheidung noch aussteht -- die Werte stehen dort zu Recht als unbestaetigt da.
        ///
        /// Source 6 ist DocumentValuesOpen, State 2 ist Done. Die Zahlen stehen hier roh,
        /// weil eine Migration den Zustand von damals beschreibt: Benennt man sie ueber die
        /// heutigen Enums, aendert ein spaeteres Umsortieren rueckwirkend, was dieser Satz tat.
        /// </remarks>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                update DocumentExtractions set Confirmed = 1
                 where Confirmed = 0
                   and DocumentId in (select SourceId from TaskItems
                                       where Source = 6 and State = 2
                                         and SourceId is not null);
                """);
        }

        /// <inheritdoc />
        /// <remarks>
        /// Leer, und das ist kein Versehen: Welche Zeilen vorher unbestaetigt waren, steht
        /// nirgends mehr. Alle zurueckzusetzen traefe auch die, die ein Mensch bestaetigt hat.
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
