using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <summary>
    /// Trennt den Absender vom vermuteten Zielobjekt im Posteingang.
    /// </summary>
    /// <remarks>
    /// Die Spalte <c>Sender</c> trug bisher beides. Angezeigt wurde daraus das Zielobjekt —
    /// richtig so, denn das will sehen, wer vor der Liste steht. Die Ablageregeln dahinter
    /// lernten aber aus derselben Spalte, wohin Post eines <em>Absenders</em> gehört, und
    /// bekamen damit einen Objektnamen zu sehen. Gelernt wurde folglich nur dort, wo das
    /// Objekt ohnehin schon feststand.
    /// </remarks>
    public partial class AbsenderUndZielobjekt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TargetName",
                table: "ScanInbox",
                type: "TEXT",
                nullable: true);

            // Was dasteht, ist ein Zielobjekt und kein Absender — es zieht um. Danach ist
            // Sender leer, und das ist richtiger als ein falscher Wert: Eine Ablageregel ist
            // aus diesen Zeilen nie entstanden, also geht auch keine verloren.
            migrationBuilder.Sql(
                "UPDATE ScanInbox SET TargetName = Sender, Sender = NULL "
                + "WHERE Sender IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // So gut es geht: Der alte Zustand hatte nur eine Spalte. Ein echter Absender,
            // der nach der Wanderung hereinkam, bleibt stehen; alles übrige rückt zurück.
            migrationBuilder.Sql(
                "UPDATE ScanInbox SET Sender = TargetName "
                + "WHERE Sender IS NULL AND TargetName IS NOT NULL;");

            migrationBuilder.DropColumn(
                name: "TargetName",
                table: "ScanInbox");
        }
    }
}
