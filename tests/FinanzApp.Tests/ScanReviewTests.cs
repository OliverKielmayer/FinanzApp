using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Prüfschritt für einen bereits abgelegten Beleg — der vierte Schritt, nachgeholt.
/// </summary>
/// <remarks>
/// <para>Der Ordnerdienst legt ab und ordnet zu; die Werte übernimmt erst ein Mensch. Diese Regel
/// ist richtig und hatte eine Lücke: es führte <b>kein Weg</b> zur Bestätigung. Wer einen Beleg
/// über den Ordner einlieferte, hatte danach keine Möglichkeit mehr, seine Werte in den Vertrag zu
/// bringen — außer dieselbe Datei ein zweites Mal einzulesen, was sie ein zweites Mal ablegt.</para>
/// <para>Der wichtigste Test ist der ganze Bogen: einliefern verändert nichts, nachschauen und
/// bestätigen verändert genau das, was auf dem Papier steht.</para>
/// </remarks>
public sealed class ScanReviewTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 9, 1);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Zählt die Einlieferungen, damit jede eigene Bytes bekommt.</summary>
    private int eingeliefert;

    private readonly int vertragId;

    public ScanReviewTests()
    {
        using var context = database.Context();

        var vertrag = new Policy
        {
            Name = "Muster bestpartner classic",
            Provider = "Nordmuster Leben",
            Kind = PolicyKind.CapitalLife,
            IsCapitalForming = true,
            PolicyNumber = "10020030-01",
        };

        context.Policies.Add(vertrag);
        context.SaveChanges();
        vertragId = vertrag.Id;
    }

    /// <summary>Ein Leser, der eine vorgegebene Textebene liefert.</summary>
    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    private DocumentScanService Scans(PdfContent inhalt, FinanzAppDbContext context)
    {
        var paths = TestDatabase.PathService(root);

        var documents = new DocumentService(
            context, paths, new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        return new DocumentScanService(
            context, documents, paths, new DepotStatementService(context),
            new StubReader(inhalt), clock);
    }

    private ScanIntakeService Intake(PdfContent inhalt, FinanzAppDbContext context)
    {
        var documents = new DocumentService(
            context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        return new ScanIntakeService(
            context, Scans(inhalt, context), documents,
            new ScanInboxService(context, documents, clock), new AssetSheetParser(),
            new CamtStatementParser(), TestDatabase.NoActions(context, clock), clock);
    }

    /// <summary>Liefert einen Beleg ein, so wie der Ordnerdienst es täte.</summary>
    /// <remarks>
    /// Jede Einlieferung bekommt eigene Bytes. Die Einlieferung weist byteweise gleiche Dateien
    /// ab; eine feste Zeichenkette wäre in jedem Test dieselbe Datei, und der zweite Aufruf käme
    /// als Dublette zurück, obwohl der Test von einem zweiten Beleg handelt.
    /// </remarks>
    private async Task<ScanIntakeResultDto> EinliefernAsync(PdfContent inhalt)
    {
        using var context = database.Context();

        var datei = $"%PDF-1.4 Beleg {++eingeliefert}";

        return await Intake(inhalt, context).TakeInAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(datei)), "scan_0001.pdf", "C:\\Scans\\ein.pdf");
    }

    private static PdfLine Line(int seite, params string[] zellen) => new(seite, zellen);

    private static PdfContent Content(params PdfLine[] zeilen) => new()
    {
        PageCount = zeilen.Length == 0 ? 0 : zeilen.Max(z => z.Page),
        Lines = zeilen,
        TextIsInvisible = false,
        ImageCount = 0,
    };

    /// <summary>Ein Statusreport im Aufbau des Originals, mit erfundenen Zahlen.</summary>
    /// <param name="nummer">
    /// Die Vertragsnummer. Eine, die der Bestand nicht kennt, legt den Beleg unter „Unbekannt“
    /// ab — der Fall, um den es beim Umlegen geht.
    /// </param>
    private static PdfContent Statusreport(string nummer = "10020030-01") => Content(
        Line(1, "Nordmuster Lebensversicherung AG"),
        Line(1, "Hamburg, 12.08.2025"),
        Line(1, "Versicherungsnummer:", nummer),
        Line(1, "hiermit übersenden wir Ihnen den jährlichen Statusreport"),
        Line(1, "Ihr Vertragsstand zum 31.07.2025"),
        Line(2, "Wert der Versicherung"),
        Line(2, "Rückkaufswert", "12.345,67 EUR"),
        Line(2, "erreichter Wert der Überschussbeteiligung (Ansammlungsguthaben)*", "1.234,56 EUR"),
        Line(2, "Gesamtleistung*", "13.580,23 EUR"));

    private Policy Vertrag()
    {
        using var context = database.Context();
        return context.Policies.Single(p => p.Id == vertragId);
    }

    // ── Die Ablage zieht mit ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Übernahme holt den Beleg aus „Unbekannt“ heraus.
    /// </summary>
    /// <remarks>
    /// <para>Eine Einlieferung ohne erkanntes Objekt legt die Datei unter „Unbekannt“ ab. Wird
    /// der Vertrag später im Scaneingang zugeordnet, zieht sie mit — das tat sie schon. Auf dem
    /// anderen Weg nicht: wer die Werte im Prüfschritt übernahm, hängte den Beleg an seinen
    /// Vertrag und ließ ihn liegen, wo er lag.</para>
    /// <para>Im lebenden Bestand war genau ein Beleg so: verknüpft, mit Vermögensstand, und
    /// trotzdem unter „Unbekannt“.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Uebernahme_holt_den_Beleg_aus_Unbekannt_heraus()
    {
        const string fremd = "99887766-01";

        var eingang = await EinliefernAsync(Statusreport(fremd));
        Assert.Contains("/Unbekannt/", eingang.RelativePath);

        Vertrag(fremd, "Weststern Leben");

        using (var context = database.Context())
        {
            await Scans(Statusreport(fremd), context)
                .ConfirmAsync(new ConfirmScanRequest { DocumentId = eingang.DocumentId });
        }

        using var pruefung = database.Context();
        var beleg = pruefung.Documents.Single(d => d.Id == eingang.DocumentId);

        Assert.DoesNotContain("/Unbekannt/", beleg.RelativePath);
        Assert.Contains("Weststern_Leben", beleg.RelativePath);

        // Nicht nur der Eintrag: die Datei liegt wirklich dort. Ein Pfad in der Datenbank, unter
        // dem nichts liegt, wäre schlimmer als der alte — er sähe richtig aus.
        Assert.True(File.Exists(
            Path.Combine(root, beleg.RelativePath.Replace('/', Path.DirectorySeparatorChar))));
    }

    /// <summary>
    /// Eine eingerichtete Ablage fasst die Übernahme nicht an.
    /// </summary>
    /// <remarks>
    /// Umgelegt wird nur, was der Dienst selbst unter „Unbekannt“ gelegt hat. Ein Beleg, der
    /// sein Objekt von Anfang an kannte, liegt dort, wo die Ablage ihn haben wollte — und ein
    /// Umzug danach verschöbe eine Datei unter den Augen dessen, der sie gerade abgelegt hat.
    /// </remarks>
    [Fact]
    public async Task Eine_eingerichtete_Ablage_bleibt_liegen()
    {
        var eingang = await EinliefernAsync(Statusreport());
        Assert.DoesNotContain("/Unbekannt/", eingang.RelativePath);

        using (var context = database.Context())
        {
            await Scans(Statusreport(), context)
                .ConfirmAsync(new ConfirmScanRequest { DocumentId = eingang.DocumentId });
        }

        using var pruefung = database.Context();
        var beleg = pruefung.Documents.Single(d => d.Id == eingang.DocumentId);

        Assert.Equal(eingang.RelativePath, beleg.RelativePath);
    }

    /// <summary>Legt einen weiteren Vertrag an.</summary>
    private void Vertrag(string nummer, string anbieter)
    {
        using var context = database.Context();

        context.Policies.Add(new Policy
        {
            Name = "Muster Zweitvertrag",
            Provider = anbieter,
            Kind = PolicyKind.CapitalLife,
            IsCapitalForming = true,
            PolicyNumber = nummer,
        });

        context.SaveChanges();
    }

    // ── Der ganze Bogen ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Einliefern verändert nichts, nachschauen und bestätigen verändert den Vertrag.
    /// </summary>
    /// <remarks>
    /// Der Befund, der diesen Weg nötig machte: über den Ordner eingelieferte Belege kamen nie im
    /// Vertrag an, weil keine Fläche zur Bestätigung führte.
    /// </remarks>
    [Fact]
    public async Task Aus_der_Nachschau_wird_der_Wert_uebernommen()
    {
        var eingeliefert = await EinliefernAsync(Statusreport());

        // Erst einmal steht nichts im Vertrag — das ist die Regel des Dienstes.
        Assert.Null(Vertrag().CurrentValue);

        using (var context = database.Context())
        {
            var prüfschritt = await Scans(Statusreport(), context).ReviewAsync(eingeliefert.DocumentId);

            Assert.Equal(eingeliefert.DocumentId, prüfschritt.DocumentId);
            Assert.Equal("Nordmuster Leben", prüfschritt.TargetName);
            Assert.Null(prüfschritt.Blocker);
            Assert.NotEmpty(prüfschritt.Fields);
            Assert.All(prüfschritt.Proofs, p => Assert.True(p.Passed));
        }

        using (var context = database.Context())
        {
            await Scans(Statusreport(), context).ConfirmAsync(
                new ConfirmScanRequest { DocumentId = eingeliefert.DocumentId });
        }

        var vertrag = Vertrag();

        Assert.Equal(13580.23m, vertrag.CurrentValue);
        Assert.Equal(new DateOnly(2025, 7, 31), vertrag.ValuationDate);
        Assert.Equal(12345.67m, vertrag.BaseValue);

        // Und der Stand steht in der Berichtsreihe, wie bei jeder anderen Übernahme auch.
        using var prüfung = database.Context();
        var bericht = Assert.Single(prüfung.PolicyReports);
        Assert.Equal(new DateOnly(2025, 7, 31), bericht.AsOf);
        Assert.Equal(13580.23m, bericht.Value);
    }

    /// <summary>
    /// Nach der Übernahme ist der Beleg aus dem Eingang heraus.
    /// </summary>
    /// <remarks>
    /// Sonst stünde dort weiter „wartet auf Zuordnung“ über einen Beleg, dessen Werte schon im
    /// Vertrag stehen. Übernommen ist mehr als weggeräumt.
    /// </remarks>
    [Fact]
    public async Task Nach_der_Uebernahme_ist_der_Beleg_aus_dem_Eingang_heraus()
    {
        var eingeliefert = await EinliefernAsync(Statusreport());

        using (var vorher = database.Context())
        {
            Assert.Equal(1, (await new ScanInboxService(
                vorher,
                new DocumentService(
                    vorher, TestDatabase.PathService(root), new ObjectLabelService(vorher), clock,
                    new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
                clock).GetAsync()).WaitingCount);
        }

        using (var context = database.Context())
        {
            await Scans(Statusreport(), context).ConfirmAsync(
                new ConfirmScanRequest { DocumentId = eingeliefert.DocumentId });
        }

        using var nachher = database.Context();
        Assert.NotNull(nachher.ScanInbox.Single().FiledAt);
    }

    // ── Die Nachschau selbst ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Nachschau legt kein zweites Dokument an.
    /// </summary>
    /// <remarks>
    /// Der Umweg, den es vorher gab: dieselbe Datei ein zweites Mal einlesen. Das legt sie ein
    /// zweites Mal ab, und im Bestand stehen danach zwei Belege für einen Vorgang.
    /// </remarks>
    [Fact]
    public async Task Die_Nachschau_legt_kein_zweites_Dokument_an()
    {
        var eingeliefert = await EinliefernAsync(Statusreport());

        using (var context = database.Context())
        {
            await Scans(Statusreport(), context).ReviewAsync(eingeliefert.DocumentId);
        }

        using var prüfung = database.Context();
        Assert.Single(prüfung.Documents);
    }

    /// <summary>
    /// Der gespeicherte Leseabdruck wird ersetzt, nicht verdoppelt.
    /// </summary>
    /// <remarks>
    /// Er ist die Grundlage der Übernahme. Stünde dort zweimal dasselbe Feld, entschiede die
    /// Reihenfolge über den Wert im Vertrag.
    /// </remarks>
    [Fact]
    public async Task Der_Leseabdruck_wird_ersetzt_und_nicht_verdoppelt()
    {
        var eingeliefert = await EinliefernAsync(Statusreport());

        int vorher;

        using (var context = database.Context())
        {
            vorher = context.DocumentExtractions.Count(x => x.DocumentId == eingeliefert.DocumentId);
        }

        using (var context = database.Context())
        {
            await Scans(Statusreport(), context).ReviewAsync(eingeliefert.DocumentId);
        }

        using (var context = database.Context())
        {
            await Scans(Statusreport(), context).ReviewAsync(eingeliefert.DocumentId);
        }

        using var prüfung = database.Context();

        Assert.Equal(
            vorher, prüfung.DocumentExtractions.Count(x => x.DocumentId == eingeliefert.DocumentId));
    }

    /// <summary>
    /// Was auch heute keine Art hergibt, lässt sich nicht übernehmen — und die Meldung sagt das.
    /// </summary>
    /// <remarks>
    /// Entscheidend ist die <em>Datei</em> und nicht der gespeicherte Abdruck: die Nachschau
    /// erkennt die Art neu. Bleibt sie auch dann unerkannt, sagt die Meldung genau das — und
    /// nicht „kein Typ erkannt worden“, was nach einem alten Zustand klingt, den man nicht
    /// ändern kann.
    /// </remarks>
    [Fact]
    public async Task Ohne_erkannte_Art_gibt_es_keine_Nachschau()
    {
        var eingeliefert = await EinliefernAsync(
            Content(Line(1, "Stromrechnung"), Line(1, "Verbrauch", "2.400 kWh")));

        using var prüfung = database.Context();

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(
            () => Scans(Content(Line(1, "Stromrechnung")), prüfung)
                .ReviewAsync(eingeliefert.DocumentId));

        Assert.Contains("keine Art zu erkennen", fehler.Message);
    }

    /// <summary>
    /// Ein Beleg ohne Leseabdruck wird bei der Nachschau neu erkannt.
    /// </summary>
    /// <remarks>
    /// <para>Der Fall, der das nötig machte: zwölf Statusreporte einer fondsgebundenen
    /// Versicherung lagen im Eingang, weil die Anwendung diese Art damals nicht kannte. Sie kam
    /// später dazu — die Belege blieben trotzdem stumm, denn der gespeicherte Abdruck trug keine
    /// Art, und ohne Art führte keine Fläche zum Prüfschritt.</para>
    /// <para>Jetzt entscheidet die Datei. Der Abdruck ist eine Momentaufnahme der Regeln von
    /// damals; er darf nicht bestimmen, was heute lesbar ist.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_ohne_Leseabdruck_wird_neu_erkannt()
    {
        var eingeliefert = await EinliefernAsync(Statusreport());

        // Die Art aus dem Abdruck nehmen — so lag der Beleg da, als die Regel noch fehlte.
        using (var context = database.Context())
        {
            context.Documents.Single(d => d.Id == eingeliefert.DocumentId).ScanKind = null;
            context.SaveChanges();
        }

        using (var context = database.Context())
        {
            var prüfschritt = await Scans(Statusreport(), context)
                .ReviewAsync(eingeliefert.DocumentId);

            Assert.Equal("Statusreport Lebensversicherung", prüfschritt.KindLabel);
            Assert.Null(prüfschritt.Blocker);
        }

        using (var context = database.Context())
        {
            var ergebnis = await Scans(Statusreport(), context).ConfirmAsync(
                new ConfirmScanRequest { DocumentId = eingeliefert.DocumentId });

            Assert.True(ergebnis.Saved);
        }

        Assert.Equal(13580.23m, Vertrag().CurrentValue);
    }

    /// <summary>
    /// Der Eingang führt auch zu einem Beleg ohne Abdruck.
    /// </summary>
    /// <remarks>
    /// Sonst gäbe es die Nachschau, aber keinen Weg dorthin. Der Schalter heißt dann „Neu lesen“
    /// statt „Werte übernehmen“ — was dahinter passiert, ist dasselbe.
    /// </remarks>
    [Fact]
    public async Task Der_Eingang_fuehrt_auch_ohne_Abdruck_zur_Nachschau()
    {
        var eingeliefert = await EinliefernAsync(Statusreport());

        using (var context = database.Context())
        {
            context.Documents.Single(d => d.Id == eingeliefert.DocumentId).ScanKind = null;
            context.SaveChanges();
        }

        using var prüfung = database.Context();

        var eingang = await new ScanInboxService(
            prüfung,
            new DocumentService(
                prüfung, TestDatabase.PathService(root), new ObjectLabelService(prüfung), clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            clock).GetAsync();

        var eintrag = Assert.Single(eingang.Items);

        Assert.False(eintrag.CanTakeValues);
        Assert.Equal($"/scannen/{eingeliefert.DocumentId}", eintrag.ValuesHref);
    }

    /// <summary>
    /// Fehlt die abgelegte Datei, sagt die Meldung, welche.
    /// </summary>
    /// <remarks>
    /// Gelesen wird die Datei und nicht der gespeicherte Abdruck — ohne sie lässt sich der
    /// Prüfschritt nicht aufbauen. Mit dem Pfad in der Meldung weiß der Nutzer, wo er suchen muss.
    /// </remarks>
    [Fact]
    public async Task Ohne_Datei_gibt_es_keine_Nachschau()
    {
        var eingeliefert = await EinliefernAsync(Statusreport());

        string pfad;

        using (var context = database.Context())
        {
            pfad = context.Documents.Single(d => d.Id == eingeliefert.DocumentId).RelativePath;
        }

        File.Delete(Path.Combine(root, pfad.Replace('/', Path.DirectorySeparatorChar)));

        using var prüfung = database.Context();

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(
            () => Scans(Statusreport(), prüfung).ReviewAsync(eingeliefert.DocumentId));

        Assert.Contains(pfad, fehler.Message);
    }

    // ── Der Eingang zeigt den Weg nur, wo er hinführt ──────────────────────────────────────

    /// <summary>
    /// Der Eingang kennzeichnet, aus welchem Beleg sich Werte übernehmen lassen.
    /// </summary>
    /// <remarks>
    /// Ohne erkannte Art gibt es keine gelesenen Werte — ein Schalter dorthin führte in eine
    /// Meldung statt in einen Prüfschritt.
    /// </remarks>
    [Fact]
    public async Task Der_Eingang_kennzeichnet_uebernehmbare_Belege()
    {
        await EinliefernAsync(Statusreport());
        await EinliefernAsync(Content(Line(1, "Stromrechnung"), Line(1, "Verbrauch", "2.400 kWh")));

        using var context = database.Context();

        var eingang = await new ScanInboxService(
            context,
            new DocumentService(
                context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            clock).GetAsync();

        Assert.Equal(2, eingang.Items.Count);
        Assert.Single(eingang.Items, i => i.CanTakeValues);
        Assert.Single(eingang.Items, i => !i.CanTakeValues);
    }

    // ── Der Weg zurueck ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein übernommener Beleg lässt sich noch einmal lesen.
    /// </summary>
    /// <remarks>
    /// <para><b>Wozu.</b> Eine Leseregel wird besser — und der Beleg, der sie bräuchte, ist
    /// längst übernommen. Was einmal gelesen wurde, steht gespeichert da und wird davon nicht
    /// neu; ohne diesen Weg bliebe er für immer so gelesen, wie er an dem Tag gelesen wurde,
    /// an dem er hereinkam.</para>
    /// <para>Genau so lag es am 15.12.2026: Das Lesemuster für das Monatsbrutto wurde
    /// nachsichtiger, und die Gehaltsabrechnungen, die davon gelebt hätten, waren alle
    /// übernommen. Ein Weg zum Prüfschritt führte nur von einem Beleg aus, an dem noch etwas
    /// offen war — und das war an keinem von ihnen der Fall.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_uebernommener_Beleg_laesst_sich_noch_einmal_lesen()
    {
        var eingeliefert = await EinliefernAsync(Statusreport());

        using (var context = database.Context())
        {
            await Scans(Statusreport(), context).ConfirmAsync(
                new ConfirmScanRequest { DocumentId = eingeliefert.DocumentId });
        }

        using var prüfung = database.Context();

        var beleg = await new DocumentService(
            prüfung, TestDatabase.PathService(root), new ObjectLabelService(prüfung), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance)
            .GetAsync(eingeliefert.DocumentId);

        Assert.NotNull(beleg);
        Assert.Equal(0, beleg.UnconfirmedValues);

        // Nichts mehr zu übernehmen — und trotzdem ein Weg zur selben Fläche.
        //
        // Mit <c>neu</c>, seit der Prüfschritt den gelesenen Text aufhebt: Ohne diesen Zusatz
        // führte „Noch einmal einlesen“ auf denselben Weg wie jeder andere und nähme den
        // aufgehobenen Text — die Beschriftung verspräche etwas, was nicht passiert, und zwar
        // genau dann, wenn jemand einer gelesenen Zahl nicht traut.
        Assert.Null(beleg.ValuesHref);
        Assert.Equal($"/scannen/{eingeliefert.DocumentId}?neu=true", beleg.RereadHref);
    }

    /// <summary>
    /// Solange etwas offen ist, steht nur ein Weg da.
    /// </summary>
    /// <remarks>
    /// Beide führen zur selben Fläche. Zwei Schalter nebeneinander, die dasselbe tun, sind
    /// einer zu viel — und der, der „Werte übernehmen“ heißt, sagt in diesem Zustand mehr.
    /// </remarks>
    [Fact]
    public async Task Solange_Werte_offen_sind_steht_nur_ein_Weg_da()
    {
        var eingeliefert = await EinliefernAsync(Statusreport());

        using var prüfung = database.Context();

        var beleg = await new DocumentService(
            prüfung, TestDatabase.PathService(root), new ObjectLabelService(prüfung), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance)
            .GetAsync(eingeliefert.DocumentId);

        Assert.NotNull(beleg);
        Assert.True(beleg.UnconfirmedValues > 0);

        Assert.Equal($"/scannen/{eingeliefert.DocumentId}", beleg.ValuesHref);
        Assert.Null(beleg.RereadHref);
    }

    /// <summary>Ein abgelegter Beleg ohne Belegart — wie der grösste Teil des Bestands.</summary>
    private async Task<int> OhneBelegartAsync(string? text)
    {
        await using var context = database.Context();

        var ablage = await Belege(context).UploadAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 " + Guid.NewGuid())),
            "zettel.pdf", DocumentArea.Other,
            title: null, documentTypeId: null, documentDate: null,
            contentText: text,
            textSource: text is null ? null : TextSource.Recognition);

        return ablage.DocumentId;
    }

    private DocumentService Belege(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    /// <summary>Was auf einer Gehaltsabrechnung steht, soweit es die Erkennung angeht.</summary>
    private const string Abrechnungstext =
        "Abrechnung der Brutto/Netto-Bezüge für Juni 2026\nLohnsteuer 412,75\nAuszahlungsbetrag";

    /// <summary>
    /// Ein Beleg ohne Belegart findet in den Prüfschritt zurück.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Sackgasse hatte zwei Wände.</b> „Werte übernehmen“ erscheint nur, wo etwas
    /// offen ist — ohne Belegart ist nie etwas offen, denn dann wurde nie etwas gelesen. Und
    /// „Noch einmal einlesen“ fragte nach der Art, die es nicht gibt. Dabei kann die Nachschau
    /// genau das: Sie bestimmt die Art aus der Datei und erst danach aus dem Abdruck.</para>
    /// <para><b>Am echten Bestand gemessen</b>, am 16.12.2026: Von den aktiven Belegen trug
    /// die Mehrheit keine Belegart, und fast alle davon hatten gelesenen Text — jeder einzelne
    /// ohne Weg zurück. Darunter Gehaltsabrechnungen, deren Leseregel es inzwischen gibt.</para>
    /// <para><b>Ohne <c>neu</c>, und das ist kein Versehen.</b> Zu erneuern ist hier nichts:
    /// Der Text ist, was er ist; neu sind die <em>Regeln</em>, und die laufen über den
    /// aufgehobenen Text genauso. Ein erzwungenes Lesen kostete bei einem vielseitigen Scan
    /// Minuten und ergäbe Zeichen für Zeichen dasselbe.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_ohne_Belegart_findet_in_den_Pruefschritt_zurueck()
    {
        var belegId = await OhneBelegartAsync(Abrechnungstext);

        await using var prüfung = database.Context();
        var beleg = await Belege(prüfung).GetAsync(belegId);

        Assert.NotNull(beleg);
        Assert.Equal(0, beleg.UnconfirmedValues);
        Assert.Null(beleg.ValuesHref);

        Assert.Equal($"/scannen/{belegId}", beleg.RereadHref);
    }

    /// <summary>
    /// Wo keine Leseregel greift, steht auch kein Weg.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe, und sie trägt die ganze Entscheidung: Ein Schalter an <em>jedem</em>
    /// Zettel führte meist in die Meldung, dass sich keine Art erkennen lässt — und das ist
    /// kein Weg, sondern eine Enttäuschung mit einem Klick davor. Am echten Bestand gemessen
    /// trifft die Frage eine Handvoll Belege und nicht Hunderte.
    /// </remarks>
    [Fact]
    public async Task Ohne_erkennbare_Art_bleibt_der_Beleg_ohne_Weg()
    {
        var belegId = await OhneBelegartAsync("Einladung zur Mitgliederversammlung am 3. Mai");

        await using var prüfung = database.Context();
        var beleg = await Belege(prüfung).GetAsync(belegId);

        Assert.NotNull(beleg);
        Assert.Null(beleg.ValuesHref);
        Assert.Null(beleg.RereadHref);
    }

    /// <summary>
    /// Ohne gelesenen Text erst recht nicht.
    /// </summary>
    /// <remarks>
    /// Ein Foto, das nie durch eine Erkennung lief, trägt keine Kennzeichen — und die Frage
    /// danach wäre an einer leeren Spalte beantwortet, nicht am Papier. Die Datei dafür zu
    /// öffnen käme nicht in Frage: Diese Auskunft entsteht bei jedem Blick auf einen Beleg.
    /// </remarks>
    [Fact]
    public async Task Ohne_gelesenen_Text_bleibt_der_Beleg_ohne_Weg()
    {
        var belegId = await OhneBelegartAsync(null);

        await using var prüfung = database.Context();
        var beleg = await Belege(prüfung).GetAsync(belegId);

        Assert.NotNull(beleg);
        Assert.Null(beleg.RereadHref);
    }

    /// <summary>
    /// Der Weg über den Text gilt nur, wo gar keine Art steht.
    /// </summary>
    /// <remarks>
    /// <para>Kontoauszug und Vermögensübersicht <em>haben</em> eine Art, und ihre Art sagt
    /// nein — aus ihnen werden Buchungen und Bestände, nicht Werte, und beide haben ihren
    /// eigenen Weg. Fiele die Bedingung „gar keine Art“ weg, entschiede am Ende der Text über
    /// einen Beleg, dessen Art längst entschieden hat.</para>
    /// <para>Was dann dastünde, ist genau das, wovor der Kommentar an
    /// <see cref="ScanReview.CanReread"/> warnt: „Noch einmal einlesen“ über einem
    /// abgerechneten Kontoauszug — zu lesen wie eine Einladung, denselben Monat zweimal zu
    /// buchen.</para>
    /// </remarks>
    [Theory]
    [InlineData(StatementKind.Key)]
    [InlineData(AssetSheetKind.Key)]
    public async Task Eine_abweisende_Art_schlaegt_den_Text(string art)
    {
        var belegId = await OhneBelegartAsync(Abrechnungstext);

        await using (var setzen = database.Context())
        {
            var beleg = setzen.Documents.Single(b => b.Id == belegId);
            beleg.ScanKind = art;
            await setzen.SaveChangesAsync();
        }

        await using var prüfung = database.Context();
        var geprueft = await Belege(prüfung).GetAsync(belegId);

        Assert.NotNull(geprueft);
        Assert.Null(geprueft.RereadHref);
    }

    /// <summary>
    /// Welche Arten sich noch einmal lesen lassen, entscheidet eine Stelle.
    /// </summary>
    /// <remarks>
    /// <para>Ohne erkannte Art nicht — <b>an dieser Stelle</b>: Die Nachschau könnte sie zwar
    /// aus der Datei neu erkennen, könnte aber auch scheitern, und ein Schalter, der in eine
    /// Meldung führt, ist kein Weg. Im gewachsenen Bestand sind das die mit Abstand meisten
    /// Belege.</para>
    /// <para><b>Ein Weg für sie gibt es trotzdem</b>, nur entscheidet ihn nicht diese Frage:
    /// Trägt der abgelegte Text schon die Kennzeichen einer Leseregel, dann <em>kann</em> die
    /// Nachschau nicht scheitern, und der Beleg bekommt seinen Weg (siehe
    /// <see cref="Ein_Beleg_ohne_Belegart_findet_in_den_Pruefschritt_zurueck"/>). Die
    /// Unterscheidung liegt dort, wo der Text steht, und nicht hier — diese Frage kennt nur
    /// die Art.</para>
    /// <para>Kontoauszug und Vermögensübersicht auch nicht: Aus ihnen werden Buchungen und
    /// Bestände, nicht Werte, und beide haben ihren eigenen Weg. „Noch einmal einlesen“ über
    /// einem abgerechneten Kontoauszug läse sich wie eine Einladung, denselben Monat zweimal
    /// zu buchen.</para>
    /// </remarks>
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(StatementKind.Key, false)]
    [InlineData(AssetSheetKind.Key, false)]
    [InlineData("gehaltsabrechnung", true)]
    [InlineData("statusreport-lv", true)]
    public void Nicht_jede_Art_laesst_sich_noch_einmal_lesen(string? art, bool erwartet)
        => Assert.Equal(erwartet, ScanReview.CanReread(art));

    /// <summary>
    /// Das Feld für den Weg zurück hat überhaupt einen Leser.
    /// </summary>
    /// <remarks>
    /// <para>Ein Feld, das der Server setzt und das kein Bildschirm liest, ist tot — und von
    /// außen sieht es genauso aus wie eines, das wirkt. Davor schützt diese Prüfung.</para>
    /// <para><b>Was sie ausdrücklich nicht zeigt.</b> Ob der Schalter am Ende auch
    /// <em>erscheint</em>. Sie liest Text, und Text bleibt Text: Eine Bedingung, die nie
    /// zutrifft, ein Rollenfilter, der nie greift, ein Block in einem Zweig, den niemand
    /// betritt — all das besteht sie. Geeicht ist das: Die Mutation „Schalter fällt vom
    /// Bildschirm“ (ein vorangestelltes <c>false &amp;&amp;</c>) lässt sie grün. Dieses Projekt
    /// hat kein Werkzeug, das Blazor-Markup wirklich zeichnet; dass der Schalter dasteht, ist
    /// am 15.12.2026 <em>angesehen</em> worden und nicht gemessen.</para>
    /// <para>Lieber eine Prüfung, die weniger behauptet, als eine, die mehr verspricht, als
    /// sie hält.</para>
    /// </remarks>
    [Fact]
    public void Das_Feld_fuer_den_Weg_zurueck_hat_einen_Leser()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");

        var leser = Directory
            .EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories)
            .Where(d => File.ReadAllText(d).Contains("RereadHref", StringComparison.Ordinal))
            .Select(d => Path.GetFileName(d) ?? string.Empty)
            .ToList();

        Assert.NotEmpty(leser);

        // Und er trägt eine Beschriftung, die sagt, was er tut.
        var inhalt = string.Join("\n", leser.Select(
            n => File.ReadAllText(Directory.EnumerateFiles(wurzel, n, SearchOption.AllDirectories).First())));

        Assert.Contains("Noch einmal einlesen", inhalt, StringComparison.Ordinal);
    }

    // ── Der Weg hinaus ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der mitgegebene Rückweg gilt — samt seines Abfrageteils.
    /// </summary>
    /// <remarks>
    /// Die Suche steckt darin. Fiele sie unterwegs heraus, führte der Knopf zwar zum Beleg, aber
    /// neben eine Liste ohne Filter — und genau das Nachtippen sollte er ersparen.
    /// </remarks>
    [Fact]
    public void Der_mitgegebene_Rueckweg_gilt()
        => Assert.Equal("/dokumente/7?suche=Quartal", ScanReview.ExitHref("/dokumente/7?suche=Quartal", 7));

    /// <summary>
    /// Ein Weg aus der Anwendung heraus zählt nicht — der Beleg bleibt der Ausgang.
    /// </summary>
    /// <remarks>
    /// Der Wert steht in der Adresszeile und kommt damit von außen. Die zwei Schrägstriche sind
    /// die stille Falle: <c>//fremder.example/</c> sieht wie ein Weg aus und ist für den Browser
    /// ein fremder Rechner. Der umgekehrte Schrägstrich ebenso.
    /// </remarks>
    [Theory]
    [InlineData("https://fremder.example/")]
    [InlineData("//fremder.example/")]
    [InlineData("/\\fremder.example/")]
    [InlineData("dokumente/7")]
    [InlineData("/")]
    [InlineData("")]
    [InlineData(null)]
    public void Ein_Weg_aus_der_Anwendung_heraus_zaehlt_nicht(string? weg)
        => Assert.Equal("/dokumente/7", ScanReview.ExitHref(weg, 7));

    /// <summary>Ein Ziel ohne Abfrageteil bekommt ein Fragezeichen.</summary>
    [Fact]
    public void Ein_Ziel_ohne_Abfrageteil_bekommt_ein_Fragezeichen()
        => Assert.Equal("/scannen/7?zurueck=%2Fdokumente%2F7",
            ScanReview.WithExit("/scannen/7", "/dokumente/7"));

    /// <summary>
    /// Ein Ziel, das schon einen Abfrageteil trägt, bekommt ein Undzeichen.
    /// </summary>
    /// <remarks>
    /// „Noch einmal einlesen“ führt auf <c>?neu=true</c>. Ein zweites Fragezeichen machte den
    /// Rückweg zum Anhängsel dieses Wertes — und der Knopf am anderen Ende fehlte.
    /// </remarks>
    [Fact]
    public void Ein_Ziel_mit_Abfrageteil_bekommt_ein_Undzeichen()
        => Assert.Equal("/scannen/7?neu=true&zurueck=%2Fdokumente%2F7",
            ScanReview.WithExit(ScanReview.Href("quartalsaufstellung", 7, neu: true), "/dokumente/7"));

    /// <summary>
    /// Der Rückweg wird verpackt und nicht eingefügt.
    /// </summary>
    /// <remarks>
    /// Er trägt selbst einen Abfrageteil — die Suche. Dessen Fragezeichen beendete den Rückweg
    /// sonst nach dem ersten Wort, und zurück ginge es neben eine ungefilterte Liste.
    /// </remarks>
    [Fact]
    public void Der_Rueckweg_wird_verpackt()
    {
        var weg = ScanReview.WithExit("/scannen/7", "/dokumente/7?suche=Quartal");

        Assert.Equal("/scannen/7?zurueck=%2Fdokumente%2F7%3Fsuche%3DQuartal", weg);
        Assert.Equal(1, weg.Count(z => z == '?'));
    }

    /// <summary>Beide Hälften zusammen: Was verpackt wurde, kommt unverändert zurück.</summary>
    /// <remarks>
    /// Die Form aus <c>zwei-wege-eine-regel</c>: Schreiben und Lesen in einer Prüfung. Zwei
    /// Prüfungen, die je eine Hälfte treffen, laufen auseinander, sobald die Verpackung wechselt.
    /// </remarks>
    [Fact]
    public void Was_verpackt_wurde_kommt_unveraendert_zurueck()
    {
        const string hin = "/dokumente/7?suche=Quartal&objekt=3";
        var adresse = ScanReview.WithExit("/scannen/7", hin);
        var zurueck = Uri.UnescapeDataString(adresse.Split("zurueck=", StringSplitOptions.None)[1]);

        Assert.Equal(hin, ScanReview.ExitHref(zurueck, 7));
    }

    /// <summary>Ohne Beleg und ohne Rückweg gibt es keinen Ausgang — und keinen Knopf.</summary>
    [Fact]
    public void Ohne_Beleg_und_ohne_Rueckweg_gibt_es_keinen_Ausgang()
        => Assert.Null(ScanReview.ExitHref(null, null));

    /// <summary>
    /// Ohne Beleg gilt ein gültiger Rückweg trotzdem.
    /// </summary>
    /// <remarks>
    /// Der Weg aus dem Eingang: Dort steht eine Liste und kein einzelner Beleg. Fiele er hier
    /// heraus, bliebe gerade der Schirm ohne Ausgang, auf dem die meisten Belege durchgehen.
    /// </remarks>
    [Fact]
    public void Ohne_Beleg_gilt_ein_gueltiger_Rueckweg_trotzdem()
        => Assert.Equal("/scaneingang", ScanReview.ExitHref("/scaneingang", null));

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
