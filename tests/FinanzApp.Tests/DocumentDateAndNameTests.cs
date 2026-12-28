using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Das Datum vom Blatt und der Name, den ein Scanner nicht vergibt.
/// </summary>
/// <remarks>
/// <para>Zwei Mängel mit einer Ursache. Ein eingelieferter Beleg bekam den <em>Tag der
/// Einlieferung</em> als Dokumentdatum, obwohl das Datum auf dem Papier steht und der Leser es
/// findet. Die Dokumentliste sortiert nach Dokumentdatum — zehn Schreiben aus zehn Monaten
/// standen damit alle am selben Tag, abgelegt, aber zeitlich nicht mehr zu lesen.</para>
/// <para>Und er hieß weiter „Scannen0007“. Umbenannt wurde erst beim Zuordnen; alles, was im
/// Prüfplatz lag, trug den Gerätenamen. Dabei ist die vermutete Art schon beim Einliefern
/// bekannt, und mit dem Datum zusammen ergibt sie einen brauchbaren Namen.</para>
/// </remarks>
public sealed class DocumentDateAndNameTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 6);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    private DocumentService Documents(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private ScanIntakeService Service(PdfContent inhalt, FinanzAppDbContext context)
    {
        var paths = TestDatabase.PathService(root);
        var documents = Documents(context);

        var scans = new DocumentScanService(
            context, documents, paths, new DepotStatementService(context),
            new StubReader(inhalt), clock);

        return new ScanIntakeService(
            context, scans, documents, new ScanInboxService(context, documents, clock),
            new AssetSheetParser(), new CamtStatementParser(),
            TestDatabase.NoActions(context, clock), clock);
    }

    private int eingeliefert;

    private async Task<ScanIntakeResultDto> Einliefern(PdfContent inhalt, string dateiname = "Scannen0007.pdf")
    {
        using var context = database.Context();
        var datei = $"%PDF-1.4 Beleg {++eingeliefert}";

        return await Service(inhalt, context).TakeInAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(datei)), dateiname, source: null);
    }

    private static PdfContent Inhalt(params string[] zeilen) => new()
    {
        PageCount = 1,
        Lines = [.. zeilen.Select(z => new PdfLine(1, [z]))],
        TextIsInvisible = false,
        ImageCount = 0,
    };

    /// <summary>Ein Gebührenbescheid, wie er auf dem Postweg ankommt — erfundene Angaben.</summary>
    private static PdfContent Bescheid() => Inhalt(
        "Landkreis Musterkreis Abfallwirtschaftsamt",
        "Musterstadt, den 12.03.2026",
        "Abfallgebührenbescheid 2026",
        "Festsetzung der Gebühr nach Veranlagung",
        "Gesamtbetrag 2026 63,40",
        "Gegen diesen Bescheid kann Widerspruch erhoben werden");

    private Document Geladen(int id)
    {
        using var context = database.Context();
        return context.Documents.Single(d => d.Id == id);
    }

    // ── Das Datum vom Blatt ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Der_Beleg_traegt_das_Datum_vom_Blatt_und_nicht_den_Tag_der_Einlieferung()
    {
        var ergebnis = await Einliefern(Bescheid());

        var dokument = Geladen(ergebnis.DocumentId);
        Assert.Equal(new DateOnly(2026, 3, 12), dokument.DocumentDate);
        Assert.NotEqual(clock.Today, dokument.DocumentDate);
    }

    /// <summary>
    /// Ein Datum aus der Zukunft wird nicht übernommen.
    /// </summary>
    /// <remarks>
    /// Ein Papier entsteht, bevor es ankommt. Hielte der Leser eine Zahlungsfrist für das
    /// Briefdatum, sortierte sich der Beleg nach vorn und stünde zwischen Schreiben, die es
    /// noch nicht gibt.
    /// </remarks>
    [Fact]
    public async Task Ein_Datum_aus_der_Zukunft_wird_nicht_uebernommen()
    {
        var ergebnis = await Einliefern(Inhalt(
            "Musterwerke GmbH",
            "Musterstadt, den 31.12.2030",
            "Rechnungsbetrag: 90,00"));

        Assert.Equal(clock.Today, Geladen(ergebnis.DocumentId).DocumentDate);
    }

    /// <summary>
    /// Gibt weder der Text noch der Dateiname ein Datum her, bleibt der Tag der Einlieferung.
    /// </summary>
    [Fact]
    public async Task Ohne_lesbares_Datum_bleibt_der_Tag_der_Einlieferung()
    {
        var ergebnis = await Einliefern(Inhalt("Ein Zettel ohne jede Angabe"));

        Assert.Equal(clock.Today, Geladen(ergebnis.DocumentId).DocumentDate);
    }

    /// <summary>
    /// Schweigt das Blatt, spricht der Dateiname.
    /// </summary>
    /// <remarks>
    /// <para>Bis hierher bekam ein Beleg ohne lesbares Datum den heutigen Tag. Das ist keine
    /// Lücke, sondern eine falsche Angabe: Ein Schreiben von 2012 stand als Beleg von heute in
    /// der Liste, und nichts daran verriet, dass niemand es gelesen hatte.</para>
    /// <para>Der Dateiname ist der schwächere Zeuge — hergeleitet, nicht abgelesen. Aber er ist
    /// ein Zeuge, und der heutige Tag ist keiner.</para>
    /// </remarks>
    [Fact]
    public async Task Schweigt_das_Blatt_spricht_der_Dateiname()
    {
        var ergebnis = await Einliefern(
            Inhalt("Ein Zettel ohne jede Angabe"), "Musterbericht_2019-05-17_3.pdf");

        var beleg = Geladen(ergebnis.DocumentId);

        Assert.Equal(new DateOnly(2019, 5, 17), beleg.DocumentDate);
        Assert.NotEqual(clock.Today, beleg.DocumentDate);
    }

    /// <summary>
    /// Das übergebene Datum schlägt den Dateinamen, auch wenn beide da sind.
    /// </summary>
    /// <remarks>
    /// <para>Die Gegenprobe zu <see cref="Schweigt_das_Blatt_spricht_der_Dateiname"/>. Wer den
    /// Dateinamen vorzieht, zieht eine Herleitung einer Ablesung vor — und merkt es nie, weil
    /// beide meistens dasselbe sagen.</para>
    /// <para>Geprüft wird hier an der Ablage selbst und nicht über die Einlieferung: Dort
    /// hängt davor noch die Arterkennung, und ein Beleg, dessen Art nicht erkannt wird,
    /// bekommt ohnehin kein gelesenes Datum. Diese Prüfung soll die Rangfolge zeigen, nicht
    /// die Erkennung.</para>
    /// </remarks>
    [Fact]
    public async Task Das_gelesene_Datum_schlaegt_den_Dateinamen()
    {
        using var context = database.Context();

        var ablage = await Documents(context).UploadAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 " + Guid.NewGuid())),
            "Bescheid_2019-05-17.pdf", DocumentArea.Other,
            title: null, documentTypeId: null, documentDate: new DateOnly(2026, 3, 12));

        Assert.Equal(new DateOnly(2026, 3, 12), Geladen(ablage.DocumentId).DocumentDate);
    }

    /// <summary>
    /// Ohne übergebenes Datum springt der Dateiname ein — an der Ablage selbst.
    /// </summary>
    /// <remarks>
    /// Die zweite Hälfte der Rangfolge. Zusammen mit
    /// <see cref="Das_gelesene_Datum_schlaegt_den_Dateinamen"/> steht beides fest: gelesen vor
    /// hergeleitet, hergeleitet vor heute.
    /// </remarks>
    [Fact]
    public async Task Ohne_uebergebenes_Datum_springt_der_Dateiname_ein()
    {
        using var context = database.Context();

        var ablage = await Documents(context).UploadAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 " + Guid.NewGuid())),
            "Bescheid_2019-05-17.pdf", DocumentArea.Other,
            title: null, documentTypeId: null, documentDate: null);

        var beleg = Geladen(ablage.DocumentId);

        Assert.Equal(new DateOnly(2019, 5, 17), beleg.DocumentDate);
        Assert.NotEqual(clock.Today, beleg.DocumentDate);
    }

    // ── Das Datum nachtragen ───────────────────────────────────────────────────────────────

    /// <summary>Legt einen Beleg mit vorgegebenem Datum ab und gibt seine Nummer zurück.</summary>
    private async Task<int> Abgelegt(string dateiname, DateOnly? datum)
    {
        using var context = database.Context();

        var ablage = await Documents(context).UploadAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 " + Guid.NewGuid())),
            dateiname, DocumentArea.Other,
            title: null, documentTypeId: null, documentDate: datum);

        return ablage.DocumentId;
    }

    /// <summary>
    /// Ein Beleg, der auf dem Einlesetag steht und trotzdem ein Datum im Namen trägt.
    /// </summary>
    /// <remarks>
    /// Über die Ablage allein ist das nicht mehr herzustellen: Dort greift die Regel schon
    /// beim Anlegen. Genau so sieht aber jeder Beleg aus, der vor ihr nachgezogen wurde — und
    /// für die ist dieser Weg gebaut. Der Name wird deshalb nachträglich gesetzt.
    /// </remarks>
    private async Task<int> AufDemEinlesetag(string dateiname)
    {
        var id = await Abgelegt("Zettel.pdf", datum: null);

        using var context = database.Context();
        var beleg = await context.Documents.FindAsync(id);
        beleg!.FileName = dateiname;
        await context.SaveChangesAsync();

        return id;
    }

    private async Task<BatchDocumentResultDto> Nachtragen(params int[] ids)
        => await Nachtragen(überschreiben: false, ids);

    private async Task<BatchDocumentResultDto> Nachtragen(bool überschreiben, params int[] ids)
    {
        using var context = database.Context();

        return await Documents(context).SetDateFromFileNameBatchAsync(
            new BatchDateFromFileNameRequest { DocumentIds = ids, Overwrite = überschreiben });
    }

    /// <summary>
    /// Was auf dem Einlesetag steht, bekommt den Tag aus dem Dateinamen.
    /// </summary>
    /// <remarks>
    /// Der Weg für das, was schon liegt. Beim Einliefern springt der Dateiname inzwischen
    /// selbst ein — aber erst seitdem, und eine gewachsene Ablage wurde vorher nachgezogen.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_vom_Einlesetag_bekommt_den_Tag_aus_dem_Namen()
    {
        var id = await AufDemEinlesetag("Musterbericht_2019-05-17_3.pdf");
        Assert.Equal(clock.Today, Geladen(id).DocumentDate);

        var fund = await Nachtragen(id);

        Assert.Equal(1, fund.Changed);
        Assert.Equal(new DateOnly(2019, 5, 17), Geladen(id).DocumentDate);
    }

    /// <summary>
    /// Ein gesetztes Datum bleibt stehen, auch wenn der Dateiname etwas anderes sagt.
    /// </summary>
    /// <remarks>
    /// Die Schranke. Ein gelesenes oder von Hand gesetztes Datum ist mehr wert als ein
    /// hergeleitetes. Ohne sie wäre ein Fehlgriff in der Liste nicht zurückzunehmen — der
    /// Stapel überschriebe hunderte Angaben, die jemand mühsam selbst eingetragen hat.
    /// </remarks>
    [Fact]
    public async Task Ein_gesetztes_Datum_bleibt_trotz_Dateiname_stehen()
    {
        var gesetzt = new DateOnly(2026, 4, 22);
        var id = await Abgelegt("Musterbericht_2019-05-17_3.pdf", gesetzt);

        var fund = await Nachtragen(id);

        Assert.Equal(0, fund.Changed);
        Assert.Equal(gesetzt, Geladen(id).DocumentDate);
    }

    /// <summary>Nennt der Dateiname keinen Tag, bleibt der Einlesetag stehen.</summary>
    [Fact]
    public async Task Ohne_Datum_im_Namen_bleibt_der_Einlesetag()
    {
        var id = await Abgelegt("Scannen0003.pdf", datum: null);

        var fund = await Nachtragen(id);

        Assert.Equal(0, fund.Changed);
        Assert.Equal(clock.Today, Geladen(id).DocumentDate);
        Assert.Contains("ohne Datum im Dateinamen", fund.Message);
    }

    /// <summary>
    /// Die Meldung nennt beide Zahlen, nicht nur die erste.
    /// </summary>
    /// <remarks>
    /// Wer zwanzig Zeilen wählt und hinterher nur „3 datiert“ liest, weiß nicht, was aus den
    /// anderen siebzehn wurde, und sucht sie nie wieder.
    /// </remarks>
    [Fact]
    public async Task Die_Meldung_nennt_auch_die_unberuehrten()
    {
        var mitNamen = await AufDemEinlesetag("Bescheid_2019-05-17.pdf");
        var ohneNamen = await Abgelegt("Scannen0004.pdf", datum: null);
        var gesetzt = await Abgelegt("Police_2019-05-17.pdf", new DateOnly(2026, 4, 22));

        var fund = await Nachtragen(mitNamen, ohneNamen, gesetzt);

        Assert.Equal(1, fund.Changed);
        Assert.Equal(2, fund.Skipped);
        Assert.Contains("1 Beleg datiert", fund.Message);
        Assert.Contains("1 ohne Datum im Dateinamen", fund.Message);
        Assert.Contains("1 hatten schon eins", fund.Message);
    }

    /// <summary>
    /// Mit abgenommener Schranke weicht auch ein gesetztes Datum dem Dateinamen.
    /// </summary>
    /// <remarks>
    /// Der Fall, für den es den Schalter gibt: Zwei Felder meinen dasselbe und tragen
    /// verschiedene Tage — das eine den Stichtag, das andere das Briefdatum. Wer gemessen hat,
    /// dass Dateiname und Blatt denselben Tag nennen, bringt sie damit auf eine Bedeutung.
    /// </remarks>
    [Fact]
    public async Task Mit_abgenommener_Schranke_weicht_auch_ein_gesetztes_Datum()
    {
        var gesetzt = new DateOnly(2026, 4, 22);
        var id = await Abgelegt("Musterbericht_2019-05-17_3.pdf", gesetzt);

        var fund = await Nachtragen(überschreiben: true, id);

        Assert.Equal(1, fund.Changed);
        Assert.Equal(new DateOnly(2019, 5, 17), Geladen(id).DocumentDate);
    }

    /// <summary>
    /// Auch ohne Schranke bleibt stehen, was im Dateinamen keinen Tag findet.
    /// </summary>
    /// <remarks>
    /// Der Schalter nimmt die Schranke ab, nicht die Regel. Täte er beides, setzte er hunderte
    /// Belege auf den heutigen Tag zurück — und das ist genau der Mangel, gegen den der ganze
    /// Weg gebaut wurde.
    /// </remarks>
    [Fact]
    public async Task Ohne_Schranke_bleibt_ein_Beleg_ohne_Namensdatum_unberuehrt()
    {
        var gesetzt = new DateOnly(2026, 4, 22);
        var id = await Abgelegt("Scannen0009.pdf", gesetzt);

        var fund = await Nachtragen(überschreiben: true, id);

        Assert.Equal(0, fund.Changed);
        Assert.Equal(gesetzt, Geladen(id).DocumentDate);
    }

    /// <summary>
    /// Die Voreinstellung ist die Schranke — wer nichts sagt, überschreibt nichts.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zu <see cref="Mit_abgenommener_Schranke_weicht_auch_ein_gesetztes_Datum"/>:
    /// Derselbe Beleg, derselbe Aufruf, nur ohne den Schalter. Kippt die Voreinstellung je,
    /// fällt diese Prüfung und nicht erst die Ablage.
    /// </remarks>
    [Fact]
    public async Task Ohne_den_Schalter_bleibt_das_gesetzte_Datum_stehen()
    {
        var gesetzt = new DateOnly(2026, 4, 22);
        var id = await Abgelegt("Musterbericht_2019-05-17_3.pdf", gesetzt);

        var fund = await Nachtragen(id);

        Assert.Equal(0, fund.Changed);
        Assert.Equal(gesetzt, Geladen(id).DocumentDate);
    }

    // ── Der Name ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Aus dem Gerätenamen wird Art und Datum.
    /// </summary>
    /// <remarks>
    /// Die Art ist hier eine Vermutung aus Schlagwörtern, kein gelesener Wert. „Gebührenbescheid“
    /// ist auch als Vermutung mehr wert als „Scannen0007“ — und falsch liegt sie höchstens in
    /// der Schublade, nicht in einer Zahl.
    /// </remarks>
    [Fact]
    public async Task Aus_dem_Geraetenamen_wird_Art_und_Datum()
    {
        var ergebnis = await Einliefern(Bescheid());

        var dokument = Geladen(ergebnis.DocumentId);
        Assert.DoesNotContain("Scannen", dokument.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("2026-03-12", dokument.FileName);
        Assert.True(dokument.HasGeneratedName);
    }

    /// <summary>
    /// Was ein Mensch benannt hat, bleibt.
    /// </summary>
    /// <remarks>
    /// Ein überschriebener Name ist nicht zurückzuholen, und die Anwendung weiß nicht besser,
    /// wie sein Beleg heißen soll.
    /// </remarks>
    [Fact]
    public async Task Ein_gepflegter_Name_bleibt_unangetastet()
    {
        var ergebnis = await Einliefern(Bescheid(), "Muellgebuehren Haus Musterweg.pdf");

        // Leerzeichen werden beim Ablegen zu Unterstrichen — das ist die Dateisystemform
        // desselben Namens und keine Umbenennung. Entscheidend ist, dass weder Art noch Datum
        // darin auftauchen und das Kennzeichen falsch bleibt.
        var dokument = Geladen(ergebnis.DocumentId);
        Assert.Equal("Muellgebuehren_Haus_Musterweg.pdf", dokument.FileName);
        Assert.DoesNotContain("2026-03-12", dokument.FileName);
        Assert.False(dokument.HasGeneratedName);
    }

    /// <summary>
    /// Der erzeugte Name darf später geschärft werden, der gepflegte nicht.
    /// </summary>
    /// <remarks>
    /// Der Kern des Kennzeichens: Nach dem Einliefern heißt der Beleg „Gebührenbescheid_…“ und
    /// sieht nicht mehr nach Gerät aus. Ohne das Kennzeichen bliebe er auf halber Strecke
    /// stehen, wenn beim Zuordnen das Objekt dazukommt.
    /// </remarks>
    [Fact]
    public async Task Ein_erzeugter_Name_nimmt_das_Objekt_spaeter_auf()
    {
        var ergebnis = await Einliefern(Bescheid());

        using var context = database.Context();
        var neu = await Documents(context).RenameIfScannedAsync(
            ergebnis.DocumentId, "Gebührenbescheid", "Haus Musterweg 3", new DateOnly(2026, 3, 12));

        Assert.NotNull(neu);
        Assert.Contains("Haus", neu);
    }

    [Fact]
    public async Task Ein_gepflegter_Name_nimmt_das_Objekt_nicht_auf()
    {
        var ergebnis = await Einliefern(Bescheid(), "Muellgebuehren Haus Musterweg.pdf");

        using var context = database.Context();
        var neu = await Documents(context).RenameIfScannedAsync(
            ergebnis.DocumentId, "Gebührenbescheid", "Haus Musterweg 3", new DateOnly(2026, 3, 12));

        Assert.Null(neu);
    }

    // ── Welche Verknüpfung den Namen gibt ───────────────────────────────────

    /// <summary>
    /// Das Objekt benennt den Beleg, nicht die Buchung.
    /// </summary>
    /// <remarks>
    /// <para>Am echten Bestand aufgefallen: Ein Schreiben zum Haus hieß nach dem Nachziehen
    /// „Information_&lt;Name des Verkäufers&gt;“. Dazugekommen war nur eine Kaufbuchung — und sie
    /// gewann, weil „die erste Verknüpfung“ nirgends festgelegt war und ein Index die Reihenfolge
    /// bestimmte: nach TargetType aufsteigend, und eine Buchung ist 1.</para>
    /// <para>Die Buchung ist der Beleg für eine Zahlung, nicht die Sache, um die es geht.</para>
    /// </remarks>
    [Fact]
    public async Task Das_Objekt_benennt_den_Beleg_und_nicht_die_Buchung()
    {
        var id = MitObjektUndBuchung();

        await Nachziehen();

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == id);

        Assert.Equal("Gebuehrenbescheid_Haus_Musterweg_3_2026-03-11.pdf", beleg.FileName);
        Assert.DoesNotContain("Baumarkt", beleg.FileName);
    }

    /// <summary>Ohne Objekt benennt die Buchung — besser als gar nichts.</summary>
    [Fact]
    public async Task Ohne_Objekt_benennt_die_Buchung()
    {
        var id = MitObjektUndBuchung(mitObjekt: false);

        await Nachziehen();

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == id);

        Assert.Equal("Gebuehrenbescheid_Baumarkt_Mustermann_2026-03-11.pdf", beleg.FileName);
    }

    /// <summary>
    /// Ein Beleg mit erzeugtem Namen, einem Objekt und einer Buchung — in dieser Reihenfolge
    /// verknüpft, damit die Buchung nicht schon durch ihr Alter hinten steht.
    /// </summary>
    private int MitObjektUndBuchung(bool mitObjekt = true)
    {
        using var context = database.Context();

        var konto = new Account
        {
            Name = "Girokonto",
            ShortName = "Giro",
            BankName = "Musterbank",
            Kind = AccountKind.Checking,
        };
        context.Accounts.Add(konto);

        var haus = new Property { Name = "Haus Musterweg 3" };
        context.Properties.Add(haus);
        context.SaveChanges();

        var buchung = new Transaction
        {
            AccountId = konto.Id,
            BookingDate = new DateOnly(2026, 3, 11),
            Payee = "Baumarkt Mustermann",
            Kind = TransactionKind.Expense,
            Amount = -249.00m,
            CreatedAt = clock.Now,
        };
        context.Transactions.Add(buchung);

        var typ = new DocumentType { Name = "Gebuehrenbescheid", Area = DocumentArea.Housing };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();

        var beleg = new Document
        {
            Title = "Scannen0042",
            RelativePath = "Wohnen/Scannen0042.pdf",
            FileName = "Scannen0042.pdf",
            Extension = ".pdf",
            Area = DocumentArea.Housing,
            DocumentTypeId = typ.Id,
            DocumentDate = new DateOnly(2026, 3, 11),
            HasGeneratedName = true,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };
        context.Documents.Add(beleg);
        context.SaveChanges();

        Datei(beleg.RelativePath);

        if (mitObjekt)
        {
            context.DocumentLinks.Add(new DocumentLink
            {
                DocumentId = beleg.Id,
                TargetType = LinkTargetType.Property,
                TargetId = haus.Id,
                CreatedAt = clock.Now,
            });
            context.SaveChanges();
        }

        context.DocumentLinks.Add(new DocumentLink
        {
            DocumentId = beleg.Id,
            TargetType = LinkTargetType.Transaction,
            TargetId = buchung.Id,
            CreatedAt = clock.Now,
        });
        context.SaveChanges();

        return beleg.Id;
    }

    /// <summary>
    /// Der Vorgang benennt den Beleg, nicht der Vertrag, unter dem er läuft.
    /// </summary>
    /// <remarks>
    /// <para>Am echten Bestand aufgefallen, nachdem die Buchung schon aus dem Weg war: Eine
    /// Arztrechnung hieß nach dem Nachziehen „Arztrechnung_&lt;Name des Versicherers&gt;“. Sie
    /// hing an der Police <em>und</em> am Vorgang, und die Police war zuerst verknüpft
    /// worden.</para>
    /// <para>Der Versicherer steht an jeder Arztrechnung und unterscheidet keine zwei. Der
    /// Behandler tut es.</para>
    /// </remarks>
    [Fact]
    public async Task Der_Vorgang_benennt_den_Beleg_und_nicht_der_Vertrag()
    {
        var id = MitZielen("Arztrechnung", DocumentArea.Health, context =>
        {
            var police = new Policy
            {
                Name = "Musterleben Kranken", Provider = "Musterleben", Premium = 310m,
            };
            context.Policies.Add(police);

            var vorgang = new MedicalBill
            {
                Provider = "Praxis Dr. Test",
                BillDate = new DateOnly(2026, 3, 11),
                GrossAmount = 128.40m,
            };
            context.MedicalBills.Add(vorgang);
            context.SaveChanges();

            return
            [
                (LinkTargetType.Policy, police.Id),
                (LinkTargetType.MedicalBill, vorgang.Id),
            ];
        });

        await Nachziehen();

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == id);

        Assert.Equal("Arztrechnung_Praxis_Dr._Test_2026-03-11.pdf", beleg.FileName);
    }

    /// <summary>
    /// Die Anschaffung benennt den Beleg, nicht das Haus, in dem sie steht.
    /// </summary>
    /// <remarks>
    /// Dieselbe Stufe wie beim Vorgang, nur im anderen Bereich: Unter der Immobilie liegen alle
    /// Belege des Hauses, unter der Anschaffung genau dieser eine.
    /// </remarks>
    [Fact]
    public async Task Die_Anschaffung_benennt_den_Beleg_und_nicht_das_Haus()
    {
        var id = MitZielen("Rechnung", DocumentArea.Housing, context =>
        {
            var haus = new Property { Name = "Haus Musterweg 3" };
            context.Properties.Add(haus);

            var anschaffung = new Purchase
            {
                Name = "Musterregal", PurchaseDate = new DateOnly(2026, 3, 11),
            };
            context.Purchases.Add(anschaffung);
            context.SaveChanges();

            return
            [
                (LinkTargetType.Property, haus.Id),
                (LinkTargetType.Purchase, anschaffung.Id),
            ];
        });

        await Nachziehen();

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == id);

        Assert.Equal("Rechnung_Musterregal_2026-03-11.pdf", beleg.FileName);
    }

    /// <summary>
    /// Unter gleich nahen Zielen gewinnt das zuerst verknüpfte.
    /// </summary>
    /// <remarks>
    /// Die Nähe ordnet die Arten, nicht die einzelnen Ziele. Stehen zwei auf derselben Stufe,
    /// entscheidet wie bisher die Zuordnung, mit der der Beleg abgelegt wurde — und nicht,
    /// welche Art im Enum die kleinere Zahl trägt.
    /// </remarks>
    [Fact]
    public async Task Unter_gleich_nahen_Zielen_gewinnt_das_zuerst_verknuepfte()
    {
        var id = MitZielen("Information", DocumentArea.Housing, context =>
        {
            var erstes = new Property { Name = "Haus Musterweg 3" };
            var zweites = new Property { Name = "Wohnung Musterring 7" };
            context.Properties.AddRange(erstes, zweites);
            context.SaveChanges();

            return
            [
                (LinkTargetType.Property, erstes.Id),
                (LinkTargetType.Property, zweites.Id),
            ];
        });

        await Nachziehen();

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == id);

        Assert.Equal("Information_Haus_Musterweg_3_2026-03-11.pdf", beleg.FileName);
    }

    /// <summary>
    /// Ein Beleg mit erzeugtem Namen, der an den gelieferten Zielen hängt — einzeln und in
    /// genau dieser Reihenfolge verknüpft, damit nicht schon das Alter der Verknüpfung
    /// entscheidet.
    /// </summary>
    private int MitZielen(
        string art, DocumentArea bereich,
        Func<FinanzAppDbContext, IReadOnlyList<(LinkTargetType Typ, int Id)>> ziele)
    {
        using var context = database.Context();

        var liste = ziele(context);

        var typ = new DocumentType { Name = art, Area = bereich };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();

        var beleg = new Document
        {
            Title = "Scannen0043",
            RelativePath = "Ablage/Scannen0043.pdf",
            FileName = "Scannen0043.pdf",
            Extension = ".pdf",
            Area = bereich,
            DocumentTypeId = typ.Id,
            DocumentDate = new DateOnly(2026, 3, 11),
            HasGeneratedName = true,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };
        context.Documents.Add(beleg);
        context.SaveChanges();

        Datei(beleg.RelativePath);

        foreach (var (zieltyp, zielId) in liste)
        {
            context.DocumentLinks.Add(new DocumentLink
            {
                DocumentId = beleg.Id,
                TargetType = zieltyp,
                TargetId = zielId,
                CreatedAt = clock.Now,
            });

            // Einzeln gespeichert: Die Reihenfolge der Verknüpfung ist hier der Prüfgegenstand,
            // und zwei in einem Zug vergebene Ids sagen über sie nichts.
            context.SaveChanges();
        }

        return beleg.Id;
    }

    /// <summary>Legt die Datei wirklich an — ohne sie fände die Umbenennung nichts zum Bewegen.</summary>
    private void Datei(string relativerPfad)
    {
        var ziel = Path.Combine(root, relativerPfad.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(ziel)!);
        File.WriteAllText(ziel, "%PDF-1.4 Beleg");
    }

    // ── Suchen nach Monat und Jahr ─────────────────────────────────────────────────────────

    /// <summary>
    /// Nach dem Dokumentdatum lässt sich in jeder gebräuchlichen Schreibweise suchen.
    /// </summary>
    /// <remarks>
    /// Es gibt keinen Grund anzunehmen, dass jemand die Form trifft, in der die Datenbank das
    /// Datum führt. Eine Suche, die nur eine davon kennt, ist für die anderen kaputt, ohne es
    /// zu sagen.
    /// </remarks>
    [Theory]
    [InlineData("März 2026")]
    [InlineData("03/2026")]
    [InlineData("2026-03")]
    [InlineData("12.03.2026")]
    [InlineData("2026")]
    public async Task Das_Dokumentdatum_ist_in_jeder_Schreibweise_zu_finden(string suche)
    {
        var ergebnis = await Einliefern(Bescheid());

        using var context = database.Context();
        var treffer = await Documents(context).SearchAsync(suche);

        Assert.Contains(treffer.Documents, d => d.Id == ergebnis.DocumentId);
    }

    /// <summary>Ein anderer Monat findet ihn nicht.</summary>
    [Fact]
    public async Task Ein_anderer_Monat_findet_den_Beleg_nicht()
    {
        var ergebnis = await Einliefern(Bescheid());

        using var context = database.Context();
        var treffer = await Documents(context).SearchAsync("04/2026");

        Assert.DoesNotContain(treffer.Documents, d => d.Id == ergebnis.DocumentId);
    }

    // ── Das Nachziehen am Bestand ──────────────────────────────────────────────────────────

    /// <summary>
    /// Versetzt einen Beleg in den Zustand vor dieser Fassung.
    /// </summary>
    /// <remarks>
    /// So lag der Bestand bis heute da: das Datum auf dem Tag der Ablage, der Name ohne
    /// Kennzeichen. Nachgebaut statt angenommen — die Datei wandert dabei wirklich, sonst
    /// prüfte der Test eine Umbenennung, die auf der Platte gar nicht stattfindet.
    /// </remarks>
    private void AlterBestand(int id, string dateiname)
    {
        var paths = TestDatabase.PathService(root);
        using var context = database.Context();
        var dokument = context.Documents.Single(d => d.Id == id);

        // Nur bewegen, wenn der Name sich unterscheidet: Ein Zug auf den eigenen Pfad sieht
        // für die Ablage wie ein besetzter Name aus, und sie wiche mit _1 aus.
        if (!string.Equals(dokument.FileName, dateiname, StringComparison.Ordinal))
        {
            var ordner = dokument.RelativePath[..(dokument.RelativePath.LastIndexOf('/') + 1)];
            var ziel = paths.Move(dokument.RelativePath, ordner + dateiname);
            Assert.NotNull(ziel);

            dokument.RelativePath = ziel;
            dokument.FileName = Path.GetFileName(ziel);
        }

        dokument.HasGeneratedName = false;
        dokument.DocumentDate = DateOnly.FromDateTime(dokument.CreatedAt);
        context.SaveChanges();
    }

    private async Task<BackfillDatesAndNamesResultDto> Nachziehen()
    {
        using var context = database.Context();
        return await Documents(context).BackfillDatesAndNamesAsync();
    }

    [Fact]
    public async Task Der_Bestand_bekommt_das_Datum_vom_Blatt_nachgetragen()
    {
        var ergebnis = await Einliefern(Bescheid(), "Rechnung Mustermann.pdf");
        AlterBestand(ergebnis.DocumentId, "Rechnung_Mustermann.pdf");

        var lauf = await Nachziehen();

        Assert.Equal(1, lauf.Datiert);
        Assert.Equal(0, lauf.Umbenannt);
        Assert.Equal(0, lauf.Gekennzeichnet);
        Assert.Equal(new DateOnly(2026, 3, 12), Geladen(ergebnis.DocumentId).DocumentDate);
    }

    /// <summary>
    /// Ein von Hand benannter Beleg behält seinen Namen, auch wenn sein Datum wandert.
    /// </summary>
    /// <remarks>
    /// Der Kern der Entscheidung: Das Datum nachzutragen ist eine Berichtigung, den Namen zu
    /// überschreiben ein Verlust. Nur das erste geschieht ungefragt.
    /// </remarks>
    [Fact]
    public async Task Ein_Name_von_Hand_bleibt_auch_beim_Nachziehen()
    {
        var ergebnis = await Einliefern(Bescheid(), "Rechnung Mustermann.pdf");
        AlterBestand(ergebnis.DocumentId, "Rechnung_Mustermann.pdf");

        await Nachziehen();

        var dokument = Geladen(ergebnis.DocumentId);
        Assert.Equal("Rechnung_Mustermann.pdf", dokument.FileName);
        Assert.False(dokument.HasGeneratedName);
    }

    /// <summary>
    /// Trägt ein Beleg genau den Namen, den die Anwendung vergeben würde, zieht der Name mit.
    /// </summary>
    /// <remarks>
    /// Sonst stünde in der Liste das Datum vom Blatt und im Dateinamen der Tag der Ablage —
    /// schlechter als beides, weil die Ablage sich dann selbst widerspricht.
    /// </remarks>
    [Fact]
    public async Task Ein_Name_in_der_Form_der_Anwendung_zieht_mit_dem_Datum_nach()
    {
        var ergebnis = await Einliefern(Bescheid(), "Platzhalter.pdf");
        AlterBestand(ergebnis.DocumentId, "Gebuehrenbescheid_2026-11-06.pdf");

        var lauf = await Nachziehen();

        Assert.Equal(1, lauf.Gekennzeichnet);
        Assert.Equal(1, lauf.Datiert);
        Assert.Equal(1, lauf.Umbenannt);

        var dokument = Geladen(ergebnis.DocumentId);
        Assert.Equal("Gebuehrenbescheid_2026-03-12.pdf", dokument.FileName);
        Assert.True(dokument.HasGeneratedName);
    }

    /// <summary>Ein Name, der einem besetzten ausgewichen ist, gilt genauso.</summary>
    [Fact]
    public async Task Ein_Ausweichname_gilt_auch_als_von_der_Anwendung_vergeben()
    {
        var ergebnis = await Einliefern(Bescheid(), "Platzhalter.pdf");
        AlterBestand(ergebnis.DocumentId, "Gebuehrenbescheid_2026-11-06_1.pdf");

        var lauf = await Nachziehen();

        Assert.Equal(1, lauf.Gekennzeichnet);
        Assert.True(Geladen(ergebnis.DocumentId).HasGeneratedName);
    }

    /// <summary>Ein gepflegtes Datum wird nicht überschrieben.</summary>
    /// <remarks>
    /// Weicht das Datum vom Tag der Ablage ab, hat es jemand gesetzt — oder ein genauerer Weg
    /// als ein Briefdatum, etwa der Stichtag eines Statusreports.
    /// </remarks>
    [Fact]
    public async Task Ein_gepflegtes_Datum_bleibt_beim_Nachziehen_stehen()
    {
        var ergebnis = await Einliefern(Bescheid(), "Rechnung Mustermann.pdf");
        AlterBestand(ergebnis.DocumentId, "Rechnung_Mustermann.pdf");

        using (var context = database.Context())
        {
            var dokument = context.Documents.Single(d => d.Id == ergebnis.DocumentId);
            dokument.DocumentDate = new DateOnly(2026, 1, 9);
            context.SaveChanges();
        }

        var lauf = await Nachziehen();

        Assert.Equal(0, lauf.Datiert);
        Assert.Equal(new DateOnly(2026, 1, 9), Geladen(ergebnis.DocumentId).DocumentDate);
    }

    /// <summary>
    /// Der zweite Lauf findet nichts mehr.
    /// </summary>
    /// <remarks>
    /// Ein Nachlauf, der bei jedem Druck etwas tut, ist keiner: Er verschöbe Dateien im Kreis
    /// und die Meldung sagte jedes Mal dasselbe, ohne dass es stimmt.
    /// </remarks>
    [Fact]
    public async Task Ein_zweiter_Lauf_aendert_nichts_mehr()
    {
        var ergebnis = await Einliefern(Bescheid(), "Platzhalter.pdf");
        AlterBestand(ergebnis.DocumentId, "Gebuehrenbescheid_2026-11-06.pdf");

        var erster = await Nachziehen();
        Assert.False(erster.Nichts);

        var zweiter = await Nachziehen();
        Assert.True(zweiter.Nichts);
    }

    // ── Spannen, die beim ersten Lesen niemand rechnen konnte ──────────────────────────────

    /// <summary>
    /// Das Nachziehen rechnet eine Spanne aus einer Zeile, die längst dasteht.
    /// </summary>
    /// <remarks>
    /// <para>Ohne diesen Schritt wirkte die Regel nur auf künftige Post. Die Schreiben, die
    /// schon im Bestand liegen, haben ihre Zeile gespeichert und ihre Frist nicht: Sie wurde
    /// gelesen, als die Spanne noch keinen Tag ergab. Sie stünden auf immer ohne Termin — und
    /// genau sie sind die Rechnungen, bei denen eine Frist zählt.</para>
    /// <para>Geprüft wird <see cref="PaperFacts.Apply"/> unmittelbar: Das ist das Stück, das
    /// der Knopf „Datum und Namen nachziehen“ für jeden Beleg aufruft.</para>
    /// </remarks>
    [Fact]
    public void Das_Nachziehen_rechnet_eine_Spanne_an_einer_vorhandenen_Zeile()
    {
        var beleg = MitZeile("Bitte überweisen Sie den Rechnungsbetrag innerhalb von 14 Tagen.",
            new DateOnly(2026, 4, 3));

        var ergebnis = PaperFacts.Apply(beleg, new DateOnly(2026, 11, 6), dateMarker: null);

        Assert.True(ergebnis.Demanded);
        Assert.Equal(new DateOnly(2026, 4, 17), beleg.DueDate);
    }

    /// <summary>Eine Frist, die schon dasteht, wird nicht überschrieben.</summary>
    /// <remarks>
    /// Sie stammt von einem Menschen oder aus einem früheren Lesen. Eine gerechnete weiß es
    /// nicht besser — und zweimal nachziehen dürfte nichts verschieben.
    /// </remarks>
    [Fact]
    public void Eine_vorhandene_Frist_bleibt_beim_Nachziehen_stehen()
    {
        var beleg = MitZeile("Bitte überweisen Sie den Rechnungsbetrag innerhalb von 14 Tagen.",
            new DateOnly(2026, 4, 3));
        beleg.DueDate = new DateOnly(2026, 11, 20);

        PaperFacts.Apply(beleg, new DateOnly(2026, 11, 6), dateMarker: null);

        Assert.Equal(new DateOnly(2026, 11, 20), beleg.DueDate);
    }

    /// <summary>Ohne Datum am Beleg bleibt die Spanne ohne Anfang — und ohne Termin.</summary>
    [Fact]
    public void Ohne_Belegdatum_traegt_das_Nachziehen_keine_Frist_nach()
    {
        var beleg = MitZeile("Bitte überweisen Sie den Rechnungsbetrag innerhalb von 14 Tagen.",
            datum: null);

        PaperFacts.Apply(beleg, new DateOnly(2026, 11, 6), dateMarker: null);

        Assert.Null(beleg.DueDate);
    }

    /// <summary>Eine Zeile ohne Spanne bleibt, was sie war.</summary>
    [Fact]
    public void Eine_Zeile_ohne_Spanne_bekommt_keine_Frist()
    {
        var beleg = MitZeile("Bitte stellen Sie Ihren Einzug auf das neue Konto um.",
            new DateOnly(2026, 4, 3));

        PaperFacts.Apply(beleg, new DateOnly(2026, 11, 6), dateMarker: null);

        Assert.Null(beleg.DueDate);
    }

    // ── Was in der Liste steht ──────────────────────────────────────────────

    /// <summary>
    /// Der Dateiname weiß es, die Liste zeigte es nicht.
    /// </summary>
    /// <remarks>
    /// Am Krankenversicherungsvertrag standen zwei Belege als „Scannen“ und „Scannen0002“,
    /// während ihre Dateien längst „Arztrechnung_…_2026-03-11.pdf“ hießen. Die Ableitung gab
    /// es schon — die Vorgangsliste benutzte sie, die Dokumentliste nicht.
    /// </remarks>
    [Fact]
    public async Task Ein_Geraetename_wird_in_der_Liste_durch_den_Dateinamen_ersetzt()
    {
        var id = Abgelegt("Scannen0002", "Arztrechnung_Musterkasse_2026-03-11.pdf", erzeugt: true);

        using var context = database.Context();
        var liste = await Documents(context).GetForTargetAsync(LinkTargetType.Policy, 77);

        var zeile = Assert.Single(liste);
        Assert.Equal("Arztrechnung Musterkasse · 11.03.2026", zeile.Title);
        Assert.Equal(id, zeile.Id);
    }

    /// <summary>
    /// Die Grenze: Was ein Mensch benannt hat, bleibt stehen. Ein überschriebener Name ist
    /// nicht zurückzuholen — und die Anwendung weiß nicht besser, wie sein Beleg heißen soll.
    /// </summary>
    [Fact]
    public async Task Ein_gepflegter_Titel_bleibt_stehen()
    {
        Abgelegt("Police Krankenversicherung", "Police_Musterkasse_2026-03-11.pdf", erzeugt: true);

        using var context = database.Context();
        var liste = await Documents(context).GetForTargetAsync(LinkTargetType.Policy, 77);

        Assert.Equal("Police Krankenversicherung", Assert.Single(liste).Title);
    }

    /// <summary>
    /// Und die zweite Grenze: Stammt der Dateiname nicht von der Anwendung, trägt er denselben
    /// Gerätenamen wie der Titel. Dann gibt es nichts herzuleiten.
    /// </summary>
    [Fact]
    public async Task Ohne_erzeugten_Dateinamen_bleibt_der_Geraetename()
    {
        Abgelegt("Scannen0002", "Scannen0002.pdf", erzeugt: false);

        using var context = database.Context();
        var liste = await Documents(context).GetForTargetAsync(LinkTargetType.Policy, 77);

        Assert.Equal("Scannen0002", Assert.Single(liste).Title);
    }

    /// <summary>
    /// Die dritte Grenze, und sie ist die unscheinbarste: Der Dateiname gilt als erzeugt, ist
    /// aber selbst ein Gerätename — so steht es da, wenn die Anwendung beim Einliefern noch
    /// keine Art kannte. Dann gibt es nichts herzuleiten, und „Scannen0002 · 11.03.2026“ wäre
    /// schlechter als der blosse Titel.
    /// </summary>
    [Fact]
    public async Task Ein_Dateiname_der_selbst_ein_Geraetename_ist_hilft_nicht()
    {
        Abgelegt("Scannen0002", "Scannen0002.pdf", erzeugt: true);

        using var context = database.Context();
        var liste = await Documents(context).GetForTargetAsync(LinkTargetType.Policy, 77);

        Assert.Equal("Scannen0002", Assert.Single(liste).Title);
    }

    /// <summary>Ein abgelegter Beleg samt Verweis auf einen Vertrag.</summary>
    private int Abgelegt(string titel, string dateiname, bool erzeugt)
    {
        using var context = database.Context();

        var beleg = new Document
        {
            Title = titel,
            RelativePath = "Versicherungen/" + dateiname,
            FileName = dateiname,
            Extension = ".pdf",
            Area = DocumentArea.Insurance,
            DocumentDate = new DateOnly(2026, 3, 11),
            HasGeneratedName = erzeugt,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(beleg);
        context.SaveChanges();

        context.DocumentLinks.Add(new DocumentLink
        {
            DocumentId = beleg.Id,
            TargetType = LinkTargetType.Policy,
            TargetId = 77,
            CreatedAt = clock.Now,
        });

        context.SaveChanges();
        return beleg.Id;
    }

    /// <summary>Ein Beleg mit gespeicherter Zeile, Datum und ohne Frist.</summary>
    private static Document MitZeile(string zeile, DateOnly? datum) => new()
    {
        Title = "Arztrechnung Musterklinik",
        RelativePath = "Gesundheit/arztrechnung.pdf",
        FileName = "arztrechnung.pdf",
        Extension = ".pdf",
        Area = DocumentArea.Health,
        DocumentDate = datum,
        ContentText = zeile,
        ActionLine = zeile,
        ActionFromModel = true,
    };

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
