using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die fehlende Art nachtragen — und wo das aufhört.
/// </summary>
/// <remarks>
/// <para>Der Bestand ist entstanden, bevor es einen Vorschlag gab: Was damals ohne Text
/// einlief, bekam keine Art, und nichts holt das später nach. Der Sammellauf ist die Stelle,
/// an der das aufgeholt wird.</para>
/// <para><b>Die Grenze ist der eigentliche Gegenstand dieser Prüfungen.</b> Am echten Bestand
/// gemessen hätte ein Lauf, der stur dem Vorschlag folgt, Dutzende richtig abgelegter
/// Versicherungsbelege nach „Sonstiges“ geräumt — weil der Rückfall auf die allgemeine
/// Rechnung greift, sobald nichts Genaueres die Schwelle erreicht, und weil er dorthin zeigt.
/// Das wäre kein Aufräumen gewesen, sondern Schaden, und zwar an genau den Belegen, die
/// vorher stimmten.</para>
/// <para>Geprüft wird deshalb beides: dass eingetragen wird, wo nichts weggenommen wird, und
/// dass nichts geschieht, wo eine getroffene Einordnung durch eine geratene ersetzt würde.</para>
/// </remarks>
public sealed class TypvorschlagTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 25);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Hier liest niemand eine Datei — der Text steht längst am Beleg.</summary>
    private sealed class UngenutzterLeser : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => new()
        {
            PageCount = 0,
            Lines = [],
            TextIsInvisible = false,
            ImageCount = 0,
            Source = TextSource.PdfTextLayer,
        };
    }

    private DocumentService Dienst()
    {
        var context = database.Context();

        return new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            new UngenutzterLeser(),
            NullLogger<DocumentService>.Instance);
    }

    private int Art(string name, DocumentArea bereich, bool ausgemustert = false)
    {
        using var context = database.Context();
        var typ = new DocumentType { Name = name, Area = bereich, IsRetired = ausgemustert };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();
        return typ.Id;
    }

    /// <summary>Ein abgelegter Beleg mit Text und ohne Art, samt Datei an seinem Platz.</summary>
    private int Beleg(string titel, string text, DocumentArea bereich, string? ordner = null)
    {
        var relativ = ordner is null ? titel + ".pdf" : ordner + "/" + titel + ".pdf";
        var ziel = Path.Combine(root, relativ.Replace('/', Path.DirectorySeparatorChar));

        Directory.CreateDirectory(Path.GetDirectoryName(ziel)!);
        File.WriteAllText(ziel, "%PDF-1.7 ein Blatt");

        using var context = database.Context();

        var beleg = new Document
        {
            Title = titel,
            FileName = titel + ".pdf",
            RelativePath = relativ,
            Area = bereich,
            DocumentDate = new DateOnly(2026, 6, 1),
            ContentHash = Guid.NewGuid().ToString("N"),
            ContentText = text,
        };

        context.Documents.Add(beleg);
        context.SaveChanges();

        return beleg.Id;
    }

    private Document Nachsehen(int id)
    {
        using var context = database.Context();
        return context.Documents.Find(id)!;
    }

    private const string Arztbrief = "Arztrechnung der Praxis Musterwerke, Diagnose und Befund";
    private const string Police = "Versicherungsschein der Musterversicherung AG, Tarif und Beitrag";
    private const string Haendler = "Rechnungsnummer siehe oben, zahlbar sofort, Warenwert netto";
    private const string Auszug = "Kontoauszug mit altem und neuem Kontostand, Buchungstag";

    [Fact]
    public async Task Die_fehlende_Art_kommt_dazu_und_der_Bereich_bleibt()
    {
        Art("Arztrechnung", DocumentArea.Health);
        var id = Beleg("Praxisbrief", Arztbrief, DocumentArea.Health);

        Assert.Equal(1, await Dienst().ApplyTypeSuggestionsAsync());

        var danach = Nachsehen(id);
        Assert.NotNull(danach.DocumentTypeId);
        Assert.Equal(DocumentArea.Health, danach.Area);
    }

    /// <summary>
    /// Aus dem Haufen heraus wechselt auch der Ordner.
    /// </summary>
    /// <remarks>
    /// Bliebe die Datei liegen, sagte der Eintrag „Versicherung“ und der Ordner weiter
    /// „Sonstiges“ — und wer im Dateimanager sucht, suchte am falschen Platz. Genau dieser
    /// doppelte Bereich ist in dieser Ablage schon einmal entstanden.
    /// </remarks>
    [Fact]
    public async Task Aus_Sonstiges_heraus_zieht_die_Datei_mit()
    {
        Art("Versicherungspolice", DocumentArea.Insurance);
        var id = Beleg("Schein", Police, DocumentArea.Other, ordner: "Sonstiges");

        Assert.Equal(1, await Dienst().ApplyTypeSuggestionsAsync());

        var danach = Nachsehen(id);
        Assert.Equal(DocumentArea.Insurance, danach.Area);
        Assert.StartsWith("Versicherungen/", danach.RelativePath, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(root, "Versicherungen", "Schein.pdf")));
        Assert.False(File.Exists(Path.Combine(root, "Sonstiges", "Schein.pdf")));
    }

    /// <summary>
    /// Ein anderer Bereich wird nicht überschrieben, sondern vorgelegt.
    /// </summary>
    [Fact]
    public async Task Ein_anderer_Bereich_ist_ein_Streitfall()
    {
        Art("Versicherungspolice", DocumentArea.Insurance);
        var id = Beleg("Schein", Police, DocumentArea.Housing, ordner: "Wohnen");

        var stand = await Dienst().TypeSuggestionsAsync();

        Assert.Equal(0, stand.Ready);
        Assert.Equal(0, await Dienst().ApplyTypeSuggestionsAsync());

        var streit = Assert.Single(stand.Conflicts);
        Assert.Equal(DocumentArea.Housing, streit.CurrentArea);
        Assert.Equal(DocumentArea.Insurance, streit.SuggestedArea);
        Assert.Equal("Versicherungspolice", streit.TypeName);
        Assert.Contains("versicherungsschein", streit.Hits);

        var danach = Nachsehen(id);
        Assert.Null(danach.DocumentTypeId);
        Assert.Equal(DocumentArea.Housing, danach.Area);
    }

    /// <summary>
    /// Der Rückfall trägt nichts ein — und das ist die Prüfung, an der alles hängt.
    /// </summary>
    /// <remarks>
    /// „Rechnungsnummer“ steht auf fast jedem Händlerbeleg, und die allgemeine Rechnung zeigt
    /// nach „Sonstiges“. Ohne diese Grenze räumte der Lauf richtig abgelegte Belege in den
    /// Haufen — am echten Bestand waren es Dutzende, und alle lagen vorher richtig.
    /// </remarks>
    [Fact]
    public async Task Der_Rueckfall_auf_die_allgemeine_Rechnung_traegt_nichts_ein()
    {
        Art("Rechnung", DocumentArea.Other);
        Art("Arztrechnung", DocumentArea.Health);
        var id = Beleg("Haendlerbeleg", Haendler, DocumentArea.Insurance, ordner: "Versicherungen");

        var stand = await Dienst().TypeSuggestionsAsync();

        Assert.Equal(0, stand.Ready);
        Assert.Empty(stand.Conflicts);
        Assert.Equal(0, await Dienst().ApplyTypeSuggestionsAsync());
        Assert.Equal(DocumentArea.Insurance, Nachsehen(id).Area);
    }

    /// <summary>Kontoauszüge werden hier nicht verwaltet, also auch nicht vorgeschlagen.</summary>
    [Fact]
    public async Task Ein_Kontoauszug_bleibt_aussen_vor()
    {
        Art("Kontoauszug", DocumentArea.Finance);
        Beleg("Kontoauszug Januar", Auszug, DocumentArea.Finance);

        Assert.Equal(0, (await Dienst().TypeSuggestionsAsync()).Ready);
        Assert.Equal(0, await Dienst().ApplyTypeSuggestionsAsync());
    }

    /// <summary>
    /// Die Zahl über dem Knopf ist die Zahl, die er schreibt.
    /// </summary>
    /// <remarks>
    /// Sie steht vor dem Klick da. Zählte der Schirm anders als der Knopf schreibt, stünde
    /// eine Zahl über einer Handlung, die etwas anderes tut — und niemand merkte es, weil
    /// beide für sich plausibel aussähen.
    /// </remarks>
    [Fact]
    public async Task Die_Zahl_ueber_dem_Knopf_ist_die_Zahl_die_geschrieben_wird()
    {
        Art("Arztrechnung", DocumentArea.Health);
        Art("Versicherungspolice", DocumentArea.Insurance);
        Art("Rechnung", DocumentArea.Other);

        Beleg("Praxisbrief", Arztbrief, DocumentArea.Health);
        Beleg("Schein ohne Fach", Police, DocumentArea.Other, ordner: "Sonstiges");
        Beleg("Schein im Wohnen", Police, DocumentArea.Housing, ordner: "Wohnen");
        Beleg("Haendlerbeleg", Haendler, DocumentArea.Finance, ordner: "Finanzen");

        var stand = await Dienst().TypeSuggestionsAsync();

        Assert.Equal(2, stand.Ready);
        Assert.Equal(1, stand.Moves);
        Assert.Single(stand.Conflicts);
        Assert.Equal(2, stand.Tally.Sum(t => t.Count));
        Assert.Equal(2, await Dienst().ApplyTypeSuggestionsAsync());
    }

    /// <summary>Ein Streitfall geht einzeln — dort hat ein Mensch gelesen und gedrückt.</summary>
    [Fact]
    public async Task Ein_Streitfall_laesst_sich_einzeln_uebernehmen()
    {
        Art("Versicherungspolice", DocumentArea.Insurance);
        var id = Beleg("Schein", Police, DocumentArea.Housing, ordner: "Wohnen");

        Assert.True(await Dienst().ApplyTypeSuggestionAsync(id));

        var danach = Nachsehen(id);
        Assert.NotNull(danach.DocumentTypeId);
        Assert.Equal(DocumentArea.Insurance, danach.Area);
    }

    /// <summary>
    /// Eine ausgemusterte Art wird nicht eingetragen.
    /// </summary>
    /// <remarks>
    /// Sie steht in keiner Auswahl mehr, und ein Lauf, der sie trotzdem einträgt, legt Belege
    /// unter einem Schild ab, das niemand mehr wählen kann.
    /// </remarks>
    [Fact]
    public async Task Eine_ausgemusterte_Art_wird_nicht_eingetragen()
    {
        Art("Arztrechnung", DocumentArea.Health, ausgemustert: true);
        var id = Beleg("Praxisbrief", Arztbrief, DocumentArea.Health);

        Assert.Equal(0, (await Dienst().TypeSuggestionsAsync()).Ready);
        Assert.Equal(0, await Dienst().ApplyTypeSuggestionsAsync());
        Assert.Null(Nachsehen(id).DocumentTypeId);
    }

    /// <summary>
    /// Steht derselbe Name zweimal da, gewinnt die lebende Art.
    /// </summary>
    /// <remarks>
    /// Der eindeutige Index über Haushalt und Name ist gefiltert: Er gilt nur für die
    /// lebenden. Derselbe Name darf also zweimal dastehen, solange einer ausgemustert ist —
    /// und in der Artenliste des Nutzers war das so. Die ausgemusterte steht hier absichtlich
    /// zuerst; täte sie das nicht, bestünde die Prüfung auch mit einer Suche, die den Filter
    /// vergisst und den ersten Namenstreffer nimmt.
    /// </remarks>
    [Fact]
    public async Task Bei_gleichem_Namen_gewinnt_die_lebende_Art()
    {
        var alt = Art("Arztrechnung", DocumentArea.Health, ausgemustert: true);
        var lebend = Art("Arztrechnung", DocumentArea.Health);
        var id = Beleg("Praxisbrief", Arztbrief, DocumentArea.Health);

        Assert.Equal(1, await Dienst().ApplyTypeSuggestionsAsync());

        var danach = Nachsehen(id);
        Assert.Equal(lebend, danach.DocumentTypeId);
        Assert.NotEqual(alt, danach.DocumentTypeId);
    }

    /// <summary>
    /// Gibt es die Art nur im falschen Bereich, geschieht nichts.
    /// </summary>
    /// <remarks>
    /// Eine gleichnamige aus einem anderen Bereich einzusetzen hieße, den Beleg dorthin zu
    /// ziehen — und das ist eine Entscheidung und kein Fund.
    /// </remarks>
    [Fact]
    public async Task Gibt_es_die_Art_nur_im_falschen_Bereich_geschieht_nichts()
    {
        Art("Versicherungspolice", DocumentArea.Other);
        var id = Beleg("Schein", Police, DocumentArea.Insurance, ordner: "Versicherungen");

        Assert.Equal(0, (await Dienst().TypeSuggestionsAsync()).Ready);
        Assert.Equal(0, await Dienst().ApplyTypeSuggestionsAsync());

        var danach = Nachsehen(id);
        Assert.Null(danach.DocumentTypeId);
        Assert.Equal(DocumentArea.Insurance, danach.Area);
    }

    /// <summary>Was schon eine Art trägt, wird nicht angefasst.</summary>
    [Fact]
    public async Task Ein_Beleg_mit_Art_bleibt_unberuehrt()
    {
        Art("Arztrechnung", DocumentArea.Health);
        var id = Beleg("Praxisbrief", Arztbrief, DocumentArea.Health);

        Assert.Equal(1, await Dienst().ApplyTypeSuggestionsAsync());
        Assert.Equal(0, (await Dienst().TypeSuggestionsAsync()).Ready);
        Assert.Equal(0, await Dienst().ApplyTypeSuggestionsAsync());
        Assert.NotNull(Nachsehen(id).DocumentTypeId);
    }

    /// <summary>
    /// Gibt es die vorgeschlagene Art nicht, geschieht nichts.
    /// </summary>
    /// <remarks>
    /// Sie anzulegen wäre eine zweite Entscheidung, und eine, die niemand bestellt hat: Wer
    /// seine Arten gepflegt hat, soll keine neue vorfinden, nur weil ein Text ein Wort trug.
    /// </remarks>
    [Fact]
    public async Task Ohne_passende_Art_geschieht_nichts()
    {
        var id = Beleg("Praxisbrief", Arztbrief, DocumentArea.Health);

        Assert.Equal(0, (await Dienst().TypeSuggestionsAsync()).Ready);
        Assert.Equal(0, await Dienst().ApplyTypeSuggestionsAsync());
        Assert.Null(Nachsehen(id).DocumentTypeId);
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
