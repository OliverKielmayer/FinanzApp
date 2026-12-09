using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Die Akte zum Steuerjahr und die Checkliste daneben.
/// </summary>
/// <remarks>
/// <para>Der Bericht rechnet; die Akte hält fest, was mit dem Gerechneten geschah. Beides
/// auseinanderzuhalten ist hier die eigentliche Arbeit: Jede Position bleibt abgeleitet, keine
/// wird gepflegt — der Grund steht am Dienst, und er ist teuer bezahlt worden, als PKV-Bilanz
/// und Steuerbericht zwei verschiedene Zahlen für dieselbe Aussage nannten.</para>
/// <para>Gemessen wurde am 09.12.2026 an der echten Ablage: Dort stand in der Jahresauswahl
/// allein das laufende Jahr, während der Bericht für jedes zurückliegende Jahr sechs Positionen
/// auswarf, die niemand aufschlagen konnte.</para>
/// </remarks>
public sealed class SteuerakteTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int inhaberin;
    private readonly int mitglied;

    public SteuerakteTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");

        using var c = db.Context(haushalt);

        var a = Benutzer("Inhaberin", "inhaberin@example.invalid", HouseholdRole.Owner);
        var b = Benutzer("Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        c.Users.AddRange(a, b);
        c.SaveChanges();

        inhaberin = a.Id;
        mitglied = b.Id;
    }

    // ── Welche Jahre überhaupt wählbar sind ────────────────────────────────────────────────

    /// <summary>
    /// Ein Vorsorgevertrag macht alle seine Jahre wählbar.
    /// </summary>
    /// <remarks>
    /// <para><b>Der Befund vom 09.12.2026.</b> Die Auswahl fragte nur PKV-Rechnungen und
    /// Buchungen. In der echten Ablage tragen beide ausschliesslich das laufende Jahr — die
    /// Verträge aber laufen seit Jahren, und der Bericht rechnete für jedes zurückliegende Jahr
    /// Positionen aus, zu denen die Oberfläche keinen Weg anbot.</para>
    /// <para>Der Kommentar am Dienst sagt, ein Jahreswechsler dürfe keine Daten behaupten, die
    /// es nicht gibt. Das gilt in beide Richtungen; dies war die andere.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_laufender_Vertrag_macht_seine_Jahre_waehlbar()
    {
        using var c = db.Context(haushalt);

        c.Policies.Add(Vertrag("Musterrente", new DateOnly(2023, 4, 1), null));
        c.SaveChanges();

        var bericht = await Dienst(c).GetAsync(2026);

        Assert.Equal([2026, 2025, 2024, 2023], bericht.Years);
    }

    /// <summary>Ein beendeter Vertrag macht keine Jahre danach wählbar.</summary>
    /// <remarks>
    /// Die Gegenprobe. Eine Auswahl, die ab dem ersten Vertrag jedes Jahr bis heute anbietet,
    /// wäre genauso falsch wie eine, die keines anbietet — nur in die andere Richtung.
    /// </remarks>
    [Fact]
    public async Task Ein_beendeter_Vertrag_reicht_nicht_ueber_sein_Ende_hinaus()
    {
        using var c = db.Context(haushalt);

        c.Policies.Add(Vertrag("Musterrente", new DateOnly(2022, 1, 1), new DateOnly(2023, 6, 30)));
        c.SaveChanges();

        var bericht = await Dienst(c).GetAsync(2026);

        // 2024 und 2025 fehlen: Dort trug der Vertrag nichts mehr bei. Das laufende Jahr steht
        // immer dabei — es füllt sich noch.
        Assert.Equal([2026, 2023, 2022], bericht.Years);
    }

    /// <summary>Ein Vertrag ohne Beginn zählt nur für das laufende Jahr.</summary>
    /// <remarks>
    /// Das Datum zu raten — etwa auf das erste Jahr der Ablage — böte Jahre an, für die nichts
    /// spricht. Ohne diese Behandlung bräche die Berechnung, weil der Beginn fehlen darf.
    /// </remarks>
    [Fact]
    public async Task Ein_Vertrag_ohne_Beginn_oeffnet_keine_Jahre()
    {
        using var c = db.Context(haushalt);

        c.Policies.Add(Vertrag("Musterrente", null, null));
        c.SaveChanges();

        var bericht = await Dienst(c).GetAsync(2026);

        Assert.Equal([2026], bericht.Years);
    }

    /// <summary>Ein von Hand geöffnetes Jahr bleibt auffindbar.</summary>
    /// <remarks>
    /// Wer ein Jahr einträgt, an dem sonst nichts hängt — ein Bescheid zu einem Jahr ohne
    /// erfasste Belege —, soll es wiederfinden. Sonst wäre die Akte nach dem Speichern weg.
    /// </remarks>
    [Fact]
    public async Task Ein_von_Hand_geoeffnetes_Jahr_bleibt_waehlbar()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        await Dienst(c).SaveFileAsync(2021, Eintrag(TaxYearStatus.Filed, new DateOnly(2022, 5, 2)));

        var bericht = await Dienst(c).GetAsync(2026);

        Assert.Contains(2021, bericht.Years);
    }

    // ── Die Akte ───────────────────────────────────────────────────────────────────────────

    /// <summary>Ohne Eintrag ist ein Jahr offen — und die Akte sagt, dass es sie nicht gibt.</summary>
    /// <remarks>
    /// Für jedes Jahr eine leere Zeile anzulegen behauptete eine Beschäftigung, die nie
    /// stattfand. <c>Exists</c> trennt „noch nichts getan" von „als offen vermerkt".
    /// </remarks>
    [Fact]
    public async Task Ein_Jahr_ohne_Eintrag_ist_offen_und_hat_keine_Akte()
    {
        using var c = db.Context(haushalt);

        var bericht = await Dienst(c).GetAsync(2026);

        Assert.False(bericht.File.Exists);
        Assert.Equal(TaxYearStatus.Open, bericht.File.Status);
        Assert.Null(bericht.File.FiledOn);
        Assert.Empty(c.TaxYears);
    }

    /// <summary>Der Bescheid landet in der Akte und steht beim nächsten Aufschlagen da.</summary>
    [Fact]
    public async Task Ein_Bescheid_bleibt_in_der_Akte_stehen()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        await Dienst(c).SaveFileAsync(2025, new SaveTaxYearRequest
        {
            Status = TaxYearStatus.Assessed,
            FiledOn = new DateOnly(2026, 3, 2),
            AssessedOn = new DateOnly(2026, 6, 10),
            Result = 400m,
            Note = "über die Kanzlei",
        });

        var akte = (await Dienst(c).GetAsync(2025)).File;

        Assert.True(akte.Exists);
        Assert.Equal(TaxYearStatus.Assessed, akte.Status);
        Assert.Equal(new DateOnly(2026, 6, 10), akte.AssessedOn);
        Assert.Equal(400m, akte.Result);
        Assert.Equal("über die Kanzlei", akte.Note);
    }

    /// <summary>
    /// Zweimal speichern ändert dieselbe Akte.
    /// </summary>
    /// <remarks>
    /// Zwei Akten zu einem Jahr wären zwei Antworten auf „was kam heraus?", und welche gilt,
    /// entschiede die Reihenfolge der Zeilen. Der eindeutige Index lässt es nicht zu; diese
    /// Prüfung misst, dass der Dienst daran nicht scheitert, sondern ändert.
    /// </remarks>
    [Fact]
    public async Task Zweimal_speichern_macht_keine_zweite_Akte()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        await Dienst(c).SaveFileAsync(2025, Eintrag(TaxYearStatus.Filed, new DateOnly(2026, 3, 2)));
        await Dienst(c).SaveFileAsync(2025, Eintrag(TaxYearStatus.Filed, new DateOnly(2026, 4, 9)));

        var akte = Assert.Single(c.TaxYears);
        Assert.Equal(new DateOnly(2026, 4, 9), akte.FiledOn);
    }

    /// <summary>
    /// Ein Bescheiddatum an einem offenen Jahr wird abgewiesen.
    /// </summary>
    /// <remarks>
    /// Abgewiesen und nicht stillschweigend gelöscht. Ein Datum an einem offenen Jahr ist ein
    /// Vertipper des Nutzers, keine Anweisung an die Anwendung — und ein weggeworfenes Datum
    /// fällt niemandem auf.
    /// </remarks>
    [Fact]
    public async Task Ein_offenes_Jahr_traegt_kein_Datum()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        await Assert.ThrowsAsync<ArgumentException>(() => Dienst(c).SaveFileAsync(
            2025, new SaveTaxYearRequest
            {
                Status = TaxYearStatus.Open,
                FiledOn = new DateOnly(2026, 3, 2),
            }));

        Assert.Empty(c.TaxYears);
    }

    /// <summary>Ein Ergebnis gehört zum Stand „beschieden", nicht zu „abgegeben".</summary>
    [Fact]
    public async Task Ein_nur_eingereichtes_Jahr_traegt_kein_Ergebnis()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        await Assert.ThrowsAsync<ArgumentException>(() => Dienst(c).SaveFileAsync(
            2025, new SaveTaxYearRequest
            {
                Status = TaxYearStatus.Filed,
                FiledOn = new DateOnly(2026, 3, 2),
                Result = 400m,
            }));
    }

    /// <summary>Der Bescheid kann nicht vor der Abgabe liegen.</summary>
    [Fact]
    public async Task Ein_Bescheid_vor_der_Abgabe_wird_abgewiesen()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        await Assert.ThrowsAsync<ArgumentException>(() => Dienst(c).SaveFileAsync(
            2025, new SaveTaxYearRequest
            {
                Status = TaxYearStatus.Assessed,
                FiledOn = new DateOnly(2026, 6, 10),
                AssessedOn = new DateOnly(2026, 3, 2),
            }));
    }

    /// <summary>Ein Jahr weit in der Zukunft gibt es nicht.</summary>
    /// <remarks>
    /// Das Folgejahr ist erlaubt: Wer im Dezember die Unterlagen für das nächste Jahr sammelt,
    /// darf es anlegen. Alles darüber ist ein Vertipper.
    /// </remarks>
    [Fact]
    public async Task Ein_Jahr_weit_voraus_bekommt_keine_Akte()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Dienst(c).SaveFileAsync(2030, Eintrag(TaxYearStatus.Open, null)));

        // Das Folgejahr geht.
        await Dienst(c).SaveFileAsync(2027, Eintrag(TaxYearStatus.Open, null));
        Assert.Single(c.TaxYears);
    }

    // ── Die Rechte ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein zugedrehtes Steuern verbirgt die Akte.
    /// </summary>
    /// <remarks>
    /// Beim Schnitt nach Fachmodulen am 09.12.2026 stand Steuern leer da: Ein Recht darauf zu
    /// vergeben bewirkte nichts. Mit der Akte hat das Modul zum ersten Mal einen Inhalt — und
    /// in der Akte steht, was das Finanzamt erstattet oder nachgefordert hat.
    /// </remarks>
    [Fact]
    public async Task Ein_zugedrehtes_Steuern_verbirgt_die_Akte()
    {
        using (var vorbereiten = db.Context(haushalt, inhaberin, HouseholdRole.Owner))
        {
            await Dienst(vorbereiten).SaveFileAsync(
                2025, Eintrag(TaxYearStatus.Filed, new DateOnly(2026, 3, 2)));
        }

        using (var vorher = db.Context(haushalt, mitglied, HouseholdRole.Member))
        {
            Assert.Single(vorher.TaxYears);
        }

        Zudrehen(mitglied, AppModule.Steuern);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Empty(c.TaxYears);

        // Und die Inhaberin, die kein Recht bekommen hat, sieht weiter.
        using var andere = db.Context(haushalt, inhaberin, HouseholdRole.Owner);
        Assert.Single(andere.TaxYears);
    }

    /// <summary>
    /// Ein Nur-Lesen-Zugang ändert keine vorhandene Akte.
    /// </summary>
    /// <remarks>
    /// <para><b>Gemessen wurde zuerst das Anlegen, und das war die falsche Ebene.</b> Der
    /// Wächter verlangt für eine neue selbstregierende Zeile keine Stufe — „eine neue Ressource
    /// regiert sich nicht selbst, es gibt sie ja noch nicht", steht an <c>Mindeststufe</c>, und
    /// das gilt für ein neues Konto genauso wie für eine neue Akte. Wer überhaupt schreiben
    /// darf, darf eine anlegen; dass ein Nur-Lesen-Zugang gar nicht erst hierher kommt,
    /// entscheidet die Schranke am Endpunkt.</para>
    /// <para>Sobald die Akte steht, greift der Wächter. Das ist der Fall, der hier zählt: Ein
    /// fremder Bescheid lässt sich nicht überschreiben.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Nur_Lesen_Zugang_aendert_keine_vorhandene_Akte()
    {
        using (var vorbereiten = db.Context(haushalt, inhaberin, HouseholdRole.Owner))
        {
            await Dienst(vorbereiten).SaveFileAsync(
                2025, Eintrag(TaxYearStatus.Filed, new DateOnly(2026, 3, 2)));
        }

        using var c = db.Context(haushalt, mitglied, HouseholdRole.ReadOnly);

        await Assert.ThrowsAsync<RuleViolationException>(() => Dienst(c).SaveFileAsync(
            2025, Eintrag(TaxYearStatus.Filed, new DateOnly(2026, 4, 9))));

        // Und der ursprüngliche Stand ist unberührt.
        using var nachher = db.Context(haushalt, inhaberin, HouseholdRole.Owner);
        Assert.Equal(new DateOnly(2026, 3, 2), nachher.TaxYears.Single().FiledOn);
    }

    /// <summary>
    /// Die schreibenden Endpunkte der Steuerakte verlangen die Schreibschranke.
    /// </summary>
    /// <remarks>
    /// Die Prüfung darüber zeigt, warum diese nötig ist: Das Anlegen einer Akte kommt am
    /// Wächter vorbei, weil eine neue Zeile sich nicht selbst regiert. Dann trägt allein der
    /// Endpunkt die Schranke — und ein vergessenes <c>RequireAuthorization</c> fiele sonst
    /// niemandem auf.
    /// </remarks>
    [Fact]
    public void Die_schreibenden_Endpunkte_verlangen_die_Schreibschranke()
    {
        var quelle = File.ReadAllText(
            Path.Combine(Quellwurzel(), "Endpoints", "ApiEndpoints.cs"));

        foreach (var pfad in new[] { "/reports/tax-year/{jahr:int}/akte",
                                     "/reports/tax-year/beleg-anfordern" })
        {
            var ab = quelle.IndexOf(pfad, StringComparison.Ordinal);
            Assert.True(ab >= 0, $"Der Endpunkt {pfad} steht nicht mehr da.");

            // Bis zur nächsten Registrierung: Die Schranke hängt hinten an dieser dran.
            var bis = quelle.IndexOf("api.Map", ab, StringComparison.Ordinal);
            var block = bis < 0 ? quelle[ab..] : quelle[ab..bis];

            Assert.Contains("AuthPolicies.Write", block, StringComparison.Ordinal);
        }
    }

    // ── Die Checkliste ─────────────────────────────────────────────────────────────────────

    /// <summary>Aus einer fehlenden Unterlage wird ein Vorgang.</summary>
    [Fact]
    public async Task Aus_einer_fehlenden_Unterlage_wird_ein_Vorgang()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        c.Policies.Add(Vertrag("Musterrente", new DateOnly(2024, 1, 1), null));
        c.SaveChanges();

        var fehlend = Assert.Single((await Dienst(c).GetAsync(2026)).Missing);

        var vorgang = await Dienst(c).AddDocumentTaskAsync(
            new SaveTaxDocumentTaskRequest
            {
                Year = 2026,
                Section = fehlend.Section,
                Label = fehlend.Label,
            },
            Vorgaenge(c));

        Assert.NotNull(vorgang);
        Assert.Equal("Beleg anfordern: Musterrente · Beiträge", vorgang.Title);
        Assert.Contains("Steuerjahr 2026", vorgang.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// Zweimal anfordern macht keinen zweiten Vorgang.
    /// </summary>
    /// <remarks>
    /// Die Position ist abgeleitet und hat keine Zeile, an der eine Kennung hinge. Wiedererkannt
    /// wird sie am Titel — ohne das stünden nach zwei Klicks zwei gleiche Vorgänge da, und
    /// abhaken müsste man beide.
    /// </remarks>
    [Fact]
    public async Task Zweimal_anfordern_macht_keinen_zweiten_Vorgang()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        c.Policies.Add(Vertrag("Musterrente", new DateOnly(2024, 1, 1), null));
        c.SaveChanges();

        var fehlend = Assert.Single((await Dienst(c).GetAsync(2026)).Missing);
        var antrag = new SaveTaxDocumentTaskRequest
        {
            Year = 2026,
            Section = fehlend.Section,
            Label = fehlend.Label,
        };

        var erster = await Dienst(c).AddDocumentTaskAsync(antrag, Vorgaenge(c));
        var zweiter = await Dienst(c).AddDocumentTaskAsync(antrag, Vorgaenge(c));

        Assert.Equal(erster!.Id, zweiter!.Id);
        Assert.Single(c.TaskItems.Where(v => v.Title.StartsWith("Beleg anfordern")));
    }

    /// <summary>
    /// Zu einer Position, die es nicht gibt, entsteht kein Vorgang.
    /// </summary>
    /// <remarks>
    /// Geprüft wird am gerechneten Bericht und nicht am Zuruf. Sonst liesse sich ein Vorgang zu
    /// einer Position anlegen, die nie bestand, und er stimmte mit nichts überein.
    /// </remarks>
    [Fact]
    public async Task Zu_einer_erfundenen_Position_entsteht_kein_Vorgang()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        Assert.Null(await Dienst(c).AddDocumentTaskAsync(
            new SaveTaxDocumentTaskRequest
            {
                Year = 2026,
                Section = TaxSectionKind.Handwerker,
                Label = "Gibt es nicht",
            },
            Vorgaenge(c)));

        Assert.Empty(c.TaskItems.Where(v => v.Title.StartsWith("Beleg anfordern")));
    }

    /// <summary>
    /// Eine Position mit Beleg steht nicht in der Fehlliste.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur Liste selbst: Eine Fehlliste, in der jede Position steht, ist so
    /// wertlos wie eine leere. Hängt der Beleg, fällt die Zeile von selbst heraus.
    /// </remarks>
    [Fact]
    public async Task Eine_belegte_Position_steht_nicht_in_der_Fehlliste()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        var vertrag = Vertrag("Musterrente", new DateOnly(2024, 1, 1), null);
        c.Policies.Add(vertrag);
        c.SaveChanges();

        Assert.Single((await Dienst(c).GetAsync(2026)).Missing);

        var beleg = new Document
        {
            HouseholdId = haushalt,
            Title = "Beitragsnachweis",
            FileName = "nachweis.pdf",
            RelativePath = "Muster/nachweis.pdf",
            CreatedAt = new DateTime(2026, 1, 2, 9, 0, 0, DateTimeKind.Utc),
        };

        c.Documents.Add(beleg);
        c.SaveChanges();

        c.DocumentLinks.Add(new DocumentLink
        {
            HouseholdId = haushalt,
            DocumentId = beleg.Id,
            TargetType = LinkTargetType.Policy,
            TargetId = vertrag.Id,
            CreatedAt = new DateTime(2026, 1, 2, 9, 0, 0, DateTimeKind.Utc),
        });

        c.SaveChanges();

        Assert.Empty((await Dienst(c).GetAsync(2026)).Missing);
    }

    // ── Jahre aus den Belegen ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein Beleg an einem Vertrag öffnet sein Jahr, auch ohne Vertragsbeginn.
    /// </summary>
    /// <remarks>
    /// <para><b>Der Befund vom 09.12.2026, nach dem Einspielen der Migrationen.</b> Die
    /// Auswahl leitete die Jahre aus dem Vertragsbeginn ab — und den trug in der echten Ablage
    /// kein einziger von zwölf Verträgen, weil es in der ganzen Anwendung keinen Weg gab, ihn
    /// einzutragen. Ein Feld, das die Oberfläche anzeigt („seit …" oder „Beginn offen") und
    /// das niemand füllen kann.</para>
    /// <para>An denselben Verträgen hingen Beitragsbelege bis 2017 zurück. Ein solcher Beleg
    /// sagt nicht, wann der Vertrag begann — aber sehr wohl, dass es in dem Jahr etwas zu
    /// berichten gab, und das ist die Frage dieser Auswahl. Das Beginnfeld gibt es seit
    /// demselben Tag; beides nebeneinander, weil beides andere Lücken hat.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_am_Vertrag_oeffnet_sein_Jahr()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        var vertrag = Vertrag("Musterrente", von: null, bis: null);
        c.Policies.Add(vertrag);
        c.SaveChanges();

        // Ohne Beleg steht dort nur das laufende Jahr.
        Assert.Equal([2026], (await Dienst(c).GetAsync(2026)).Years);

        Beleg(vertrag.Id, new DateOnly(2019, 3, 14));

        Assert.Equal([2026, 2019], (await Dienst(c).GetAsync(2026)).Years);
    }

    /// <summary>
    /// Ein Beleg an einer Sache, die nicht absetzbar ist, öffnet kein Jahr.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe. Zählte jeder Beleg, stünden in der Auswahl die Jahre jeder Rechnung,
    /// jedes Kontoauszugs und jedes Kaufbelegs — und zu den meisten rechnete der Bericht
    /// nichts aus. Eine Auswahl, die jedes Jahr anbietet, ist so wertlos wie eine, die nur
    /// eines anbietet.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_an_einer_fremden_Sache_oeffnet_kein_Jahr()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        var vertrag = Vertrag("Musterrente", von: null, bis: null);
        c.Policies.Add(vertrag);
        c.SaveChanges();

        // Derselbe Beleg, nur an einem Fahrzeug statt am Vertrag.
        Beleg(vertrag.Id, new DateOnly(2019, 3, 14), LinkTargetType.Vehicle);

        Assert.Equal([2026], (await Dienst(c).GetAsync(2026)).Years);
    }

    /// <summary>
    /// Ein Beleg an einer nicht absetzbaren Vertragsart öffnet kein Jahr.
    /// </summary>
    /// <remarks>
    /// Der schärfere Fall: Die Sache ist ein Vertrag, nur keiner, zu dem der Bericht rechnet.
    /// Eine Hausratpolice von 2019 öffnet kein Steuerjahr 2019 — dort stünde dann ein Jahr
    /// ohne eine einzige Position.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_an_einer_nicht_absetzbaren_Art_oeffnet_kein_Jahr()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        var hausrat = Vertrag("Musterhausrat", von: null, bis: null);
        hausrat.Kind = PolicyKind.HouseholdContents;
        c.Policies.Add(hausrat);
        c.SaveChanges();

        Beleg(hausrat.Id, new DateOnly(2019, 3, 14));

        Assert.Equal([2026], (await Dienst(c).GetAsync(2026)).Years);
    }

    /// <summary>
    /// Ein Beleg ohne eigenes Datum zählt mit dem Tag, an dem er in die Ablage kam.
    /// </summary>
    /// <remarks>
    /// Nicht jeder Beleg trägt ein ausgelesenes Datum — ein Scan, aus dem nichts zu holen war,
    /// hat nur den Ablagezeitpunkt. Ihn zu überspringen hieße, einen Beleg zu haben und sein
    /// Jahr trotzdem nicht anzubieten.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_ohne_Datum_zaehlt_mit_dem_Ablagetag()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        var vertrag = Vertrag("Musterrente", von: null, bis: null);
        c.Policies.Add(vertrag);
        c.SaveChanges();

        Beleg(vertrag.Id, datum: null, abgelegt: new DateTime(2021, 7, 2, 10, 0, 0, DateTimeKind.Utc));

        Assert.Equal([2026, 2021], (await Dienst(c).GetAsync(2026)).Years);
    }

    /// <summary>
    /// Beginn und Belege ergänzen sich, statt einander zu verdrängen.
    /// </summary>
    /// <remarks>
    /// Die Prüfung, die beide Wege zusammenhält. Wer den Beginn nachträgt, soll dadurch kein
    /// Jahr verlieren, das ein Beleg geöffnet hat — und umgekehrt soll ein Jahr ohne Beleg,
    /// das in der Laufzeit liegt, nicht verschwinden.
    /// </remarks>
    [Fact]
    public async Task Beginn_und_Belege_ergaenzen_sich()
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        // Der Beginn sagt 2024 und 2025; der Beleg sagt 2019.
        var vertrag = Vertrag("Musterrente", new DateOnly(2024, 1, 1), null);
        c.Policies.Add(vertrag);
        c.SaveChanges();

        Beleg(vertrag.Id, new DateOnly(2019, 3, 14));

        Assert.Equal([2026, 2025, 2024, 2019], (await Dienst(c).GetAsync(2026)).Years);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private static TaxYearService Dienst(FinanzAppDbContext c)
    {
        var uhr = TestDatabase.ClockAt(2026, 12, 9);
        return new TaxYearService(c, new HealthBalanceService(c, uhr), uhr);
    }

    private static TaskService Vorgaenge(FinanzAppDbContext c)
        => new(c, TestDatabase.ClockAt(2026, 12, 9), new ObjectLabelService(c));

    private static SaveTaxYearRequest Eintrag(TaxYearStatus stand, DateOnly? abgegeben) => new()
    {
        Status = stand,
        FiledOn = abgegeben,
    };

    /// <summary>
    /// Ein abzugsfähiger Vertrag mit Beitrag.
    /// </summary>
    /// <remarks>
    /// Die Rente und nicht etwa Riester: Riester verlangt die Anbieterbescheinigung und gilt
    /// damit immer als unbelegt, auch wenn ein Beleg hängt. Für eine Prüfung über die Fehlliste
    /// wäre das der falsche Fall.
    /// </remarks>
    private Policy Vertrag(string name, DateOnly? von, DateOnly? bis) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Provider = "Musterversicherung",
        Kind = PolicyKind.Pension,
        Premium = 100m,
        PremiumInterval = PremiumInterval.Monthly,
        StartsOn = von,
        EndsOn = bis,
    };

    /// <summary>Ein Beleg, der an einer Sache hängt.</summary>
    private void Beleg(
        int ziel,
        DateOnly? datum,
        LinkTargetType art = LinkTargetType.Policy,
        DateTime? abgelegt = null)
    {
        using var c = db.Context(haushalt, inhaberin, HouseholdRole.Owner);

        var beleg = new Document
        {
            HouseholdId = haushalt,
            Title = "Beitragsnachweis",
            FileName = "nachweis.pdf",
            RelativePath = $"Muster/{Guid.NewGuid():N}.pdf",
            DocumentDate = datum,
            CreatedAt = abgelegt ?? new DateTime(2026, 1, 2, 9, 0, 0, DateTimeKind.Utc),
        };

        c.Documents.Add(beleg);
        c.SaveChanges();

        c.DocumentLinks.Add(new DocumentLink
        {
            HouseholdId = haushalt,
            DocumentId = beleg.Id,
            TargetType = art,
            TargetId = ziel,
            CreatedAt = beleg.CreatedAt,
        });

        c.SaveChanges();
    }

    private void Zudrehen(int benutzer, AppModule modul)
    {
        using var c = db.Context(haushalt);

        c.ModulePermissions.Add(new ModulePermission
        {
            HouseholdId = haushalt,
            UserId = benutzer,
            Module = modul,
            Level = AccessLevel.None,
        });

        c.SaveChanges();
    }

    private User Benutzer(string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Email = email,
        Role = rolle,
        PasswordHash = "x",
        CreatedAt = new DateTime(2026, 12, 9, 9, 0, 0, DateTimeKind.Utc),
    };

    /// <summary>Der Quellordner der API — vom Ort dieser Datei aus aufwärts gesucht.</summary>
    private static string Quellwurzel(
        [System.Runtime.CompilerServices.CallerFilePath] string hier = "")
    {
        var ordner = new DirectoryInfo(Path.GetDirectoryName(hier) ?? AppContext.BaseDirectory);

        while (ordner is not null)
        {
            var kandidat = Path.Combine(ordner.FullName, "src", "FinanzApp.Api");

            if (Directory.Exists(kandidat)) { return kandidat; }

            ordner = ordner.Parent;
        }

        throw new DirectoryNotFoundException($"src/FinanzApp.Api nicht gefunden — ab {hier}.");
    }

    public void Dispose() => db.Dispose();
}
