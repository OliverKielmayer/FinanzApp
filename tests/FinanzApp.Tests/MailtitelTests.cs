using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Mail;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Wie ein Anhang heißt, der aus einer Mail kommt.
/// </summary>
/// <remarks>
/// Am 19.12.2026 kam die erste übernommene Mail an. Der Anhang war eine Rechnung; im
/// Beleg-Eingang stand sie als nackte Ziffernfolge aus dem System des Absenders. Der Betreff
/// derselben Mail sagte, worum es geht — er lag an, wurde aber nicht weitergereicht.
/// </remarks>
public sealed class MailtitelTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 19);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Der_Betreff_wird_zum_Titel()
        => Assert.Equal("Rechnung Dezember", MailTitle.Fuer("Rechnung Dezember"));

    [Fact]
    public void Umlaufende_Leerzeichen_fallen_weg()
        => Assert.Equal("Rechnung Dezember", MailTitle.Fuer("  Rechnung Dezember  "));

    /// <summary>
    /// Ein Betreff kann über mehrere Zeilen kodiert ankommen.
    /// </summary>
    /// <remarks>
    /// Lange Betreffzeilen werden beim Versand gefaltet. Käme der Umbruch durch, zerrisse er
    /// in der Belegliste die Zeile.
    /// </remarks>
    [Fact]
    public void Umbrueche_und_doppelte_Leerzeichen_werden_zu_einem()
        => Assert.Equal(
            "Rechnung zu Ihrem Vertrag",
            MailTitle.Fuer("Rechnung  zu\r\n Ihrem\tVertrag"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Ohne_Betreff_bleibt_es_beim_Dateinamen(string? betreff)
        => Assert.Null(MailTitle.Fuer(betreff));

    /// <summary>
    /// Der Platzhalter ist kein Titel.
    /// </summary>
    /// <remarks>
    /// Der Mailabruf setzt ihn ein, wenn eine Mail keinen Betreff trägt. Ihn als Titel zu
    /// nehmen hieße, einen Beleg „(ohne Betreff)" zu nennen — die Ziffernfolge des Absenders
    /// sagt mehr als das.
    /// </remarks>
    [Fact]
    public void Der_Platzhalter_gilt_nicht_als_Betreff()
        => Assert.Null(MailTitle.Fuer(MailText.OhneBetreff));

    [Fact]
    public void Ein_Betreff_an_der_Grenze_bleibt_unveraendert()
    {
        var genau = new string('a', 200);

        Assert.Equal(genau, MailTitle.Fuer(genau));
    }

    /// <summary>
    /// Ein zu langer Betreff wird gekürzt, und zwar nicht mitten im Wort.
    /// </summary>
    /// <remarks>
    /// Ohne das Kürzen wirft die Ablage ihn zurück, und die ganze Übernahme scheiterte an
    /// einer Zeichenkette — während Mail und Anhang völlig in Ordnung sind.
    /// </remarks>
    [Fact]
    public void Ein_zu_langer_Betreff_wird_am_Wort_gekuerzt()
        => Pruefen(string.Join(' ', Enumerable.Repeat("Vertragsangelegenheit", 20)), amWort: true);

    /// <summary>Ein langer Betreff ohne jedes Leerzeichen wird hart geschnitten.</summary>
    /// <remarks>
    /// Sonst fiele er auf nichts zusammen: Es gäbe keine Lücke, an der sich schneiden ließe.
    /// </remarks>
    [Fact]
    public void Ein_langer_Betreff_ohne_Luecke_wird_hart_geschnitten()
        => Pruefen(new string('x', 400), amWort: false);

    private static void Pruefen(string betreff, bool amWort)
    {
        var titel = MailTitle.Fuer(betreff);

        Assert.NotNull(titel);
        Assert.True(titel!.Length <= 200, $"Der Titel ist {titel.Length} Zeichen lang.");
        Assert.EndsWith("…", titel, StringComparison.Ordinal);
        Assert.True(titel.Length > 100, "Vom Betreff ist fast nichts übrig geblieben.");

        if (amWort)
        {
            // Nicht "enthaelt kein angeschnittenes Wort": Ein harter Schnitt an derselben
            // Stelle laesst zufaellig ein ganzes Wort und ein angefangenes stehen, und eine
            // solche Zusage bliebe gruen. Geprueft wird das Ende selbst.
            Assert.EndsWith("Vertragsangelegenheit…", titel, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Der Titel kommt am abgelegten Beleg wirklich an.
    /// </summary>
    /// <remarks>
    /// Die Regel allein nützt nichts: Vor ihr liegen drei Stationen, und an jeder könnte der
    /// Titel liegen bleiben. Genau dieser Fehler ist am 19.12.2026 aufgefallen — der Betreff
    /// lag an und wurde nicht weitergereicht.
    /// </remarks>
    [Fact]
    public async Task Der_Titel_kommt_am_Beleg_an()
    {
        var analyse = await Dienst().AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4")),
            "480000111222.pdf",
            IntakeSource.Mailbox,
            titel: "Rechnung zu Ihrem Kaufvertrag");

        Assert.Equal("Rechnung zu Ihrem Kaufvertrag", Beleg(analyse.DocumentId).Title);
    }

    /// <summary>Ohne Titelvorschlag bleibt es beim Dateinamen — wie bisher.</summary>
    [Fact]
    public async Task Ohne_Vorschlag_heisst_der_Beleg_wie_seine_Datei()
    {
        var analyse = await Dienst().AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4")),
            "480000111222.pdf",
            IntakeSource.Mailbox);

        Assert.Equal("480000111222", Beleg(analyse.DocumentId).Title);
    }

    /// <summary>
    /// Der Mailabruf reicht den Betreff auch wirklich weiter.
    /// </summary>
    /// <remarks>
    /// Die letzte Station, und die einzige, die sich ohne laufenden Server nur über die Form
    /// prüfen lässt. Ohne diese Zusage bliebe eine Regel übrig, die geprüft ist und die
    /// niemand ruft.
    /// </remarks>
    [Fact]
    public void Der_Mailabruf_reicht_den_Betreff_weiter()
    {
        var text = File.ReadAllText(Quelltext.Datei(
            "src", "FinanzApp.Api", "Application", "MailIntakeService.cs"));

        Assert.Contains("titel: MailTitle.Fuer(betreff)", text, StringComparison.Ordinal);
    }

    private DocumentScanService Dienst()
    {
        var context = database.Context();
        var documents = new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            new PdfPigTextReader(),
            NullLogger<DocumentService>.Instance);

        return new DocumentScanService(
            context,
            documents,
            TestDatabase.PathService(root),
            new DepotStatementService(context),

            // Ein Zettel ohne Merkmale: Keine Leseregel greift, also geht er den Weg des
            // unerkannten Belegs — und genau der setzt den Titel.
            new StubReader(new PdfContent
            {
                PageCount = 1,
                Lines = [new PdfLine(1, ["Ein Zettel ohne Merkmale"])],
                TextIsInvisible = false,
                ImageCount = 0,
            }),
            clock);
    }

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    private FinanzApp.Api.Data.Entities.Document Beleg(int id)
        => database.Context().Documents.First(d => d.Id == id);

    public void Dispose()
    {
        database.Dispose();
        if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
    }
}
