using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <summary>
    /// Der Weg, auf dem ein Beleg hereinkam — als eigene Spalte statt als Satzanfang.
    /// </summary>
    /// <remarks>
    /// <para>Bis hierher stand die Herkunft nur im Klartext der Beschreibung. Daraus einen
    /// Filter zu bauen hieße, ihn an eine Formulierung zu binden: Wer den Satz der beiden
    /// Dienste umschreibt, zerbräche ihn stillschweigend.</para>
    /// <para>Die vorhandenen Belege lassen sich eindeutig nachtragen, weil die beiden Sätze
    /// aus dem Quelltext stammen und nicht von Hand getippt wurden. Das ist eine einmalige
    /// Lesung hier in der Migration und keine Regel, die bei jedem Abruf läuft.</para>
    /// </remarks>
    public partial class Eingangsweg : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "Documents",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // Die Zahlen stehen hier absichtlich als Zahlen: IntakeSource.Mailbox, .Camera
            // und .Folder, wie sie heute lauten. Benennt jemand die Aufzählung später um, soll
            // diese Migration weiter das tun, was sie an ihrem Tag getan hat.
            //
            // Die Reihenfolge trägt die ganze Last. Eine frühere Fassung setzte **allen** drei
            // Wegen denselben Vorspann voran — „Aus dem überwachten Ordner übernommen: …“ —,
            // auch dem Postfach und der Oberfläche. Wer zuerst auf den Ordner prüft, zieht
            // deshalb Mails mit herein. Also erst die beiden, die sich an ihrem eigenen Wort
            // erkennen lassen, und der Ordner zum Schluss als das, was übrig bleibt.
            migrationBuilder.Sql(
                """
                update Documents set Source = 2
                 where Source = 0
                   and (Description like 'Postfach:%'
                     or Description like 'Aus dem überwachten Ordner übernommen: Postfach:%');
                """);

            migrationBuilder.Sql(
                """
                update Documents set Source = 3
                 where Source = 0
                   and Description like 'Aus dem überwachten Ordner übernommen: Erfassen%';
                """);

            migrationBuilder.Sql(
                """
                update Documents set Source = 1
                 where Source = 0 and Description like 'Aus dem überwachten Ordner%';
                """);

            // Was keiner dieser Sätze trifft, bleibt None — auch dann, wenn eine Beschreibung
            // nach einem Ordner klingt. „Kein Weg eingetragen“ ist die ehrliche Auskunft; ein
            // geratener Weg sähe im Filter genauso aus wie ein gewusster.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Source",
                table: "Documents");
        }
    }
}
