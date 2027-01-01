using FinanzApp.Client.Pages;
using System.Text.Json;

using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Beleg, den Claude liest.
/// </summary>
/// <remarks>
/// <para>Hier verlässt als einziger Stelle der Anwendung ein Blatt das Haus. Diese Prüfungen
/// halten die Schranken fest, die das eingrenzen: kein Schlüssel in der versionierten Datei,
/// ab Werk aus, nur einzeln, nur Bild und PDF, und nicht über eine Größe hinaus.</para>
/// <para><b>Was hier nicht geprüft wird:</b> ob Claude richtig liest. Das kann kein Test
/// festhalten, und ein Test, der so täte, wäre schlimmer als keiner. Geprüft wird, dass aus
/// einer Antwort nichts entsteht, was niemand bestätigt hat.</para>
/// </remarks>
public sealed class BelegLesenTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 12);
    private readonly string ablage =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", "lesen", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(ablage))
        {
            Directory.Delete(ablage, recursive: true);
        }
    }

    // ── Die Schranken ─────────────────────────────────────────────────────────────────────

    /// <summary>Ohne eingerichteten Zugang liest niemand und niemand behauptet es.</summary>
    [Fact]
    public async Task Ohne_Zugang_liest_niemand()
    {
        var leser = new NoDocumentReader();

        Assert.False(leser.Available);
        Assert.Null(await leser.ReadAsync([1, 2, 3], "application/pdf"));
    }

    /// <summary>
    /// Eingeschaltet, aber ohne Schlüssel: bleibt aus.
    /// </summary>
    /// <remarks>
    /// Ohne diese Bedingung stünde der Knopf in der Maske, sobald jemand den Schalter umlegt
    /// — und scheiterte bei jedem Druck. Ein Knopf, der sicher scheitert, verspricht etwas,
    /// was nicht eingerichtet ist.
    /// </remarks>
    [Fact]
    public void Ohne_Schluessel_bleibt_der_Dienst_aus()
    {
        var leser = Leser(new ClaudeOptions { Enabled = true, ApiKey = string.Empty });

        Assert.False(leser.Available);
    }

    /// <summary>Abgeschaltet bleibt abgeschaltet, auch mit Schlüssel.</summary>
    [Fact]
    public void Abgeschaltet_bleibt_der_Dienst_aus()
    {
        var leser = Leser(new ClaudeOptions { Enabled = false, ApiKey = "sk-erfunden" });

        Assert.False(leser.Available);
    }

    /// <summary>
    /// Ein zu großer Beleg geht gar nicht erst hinaus.
    /// </summary>
    /// <remarks>
    /// Die Schranke steht vor dem Aufruf und nicht hinter ihm: Was hinausgegangen ist, ist
    /// hinausgegangen, und eine Fehlermeldung holt es nicht zurück.
    /// </remarks>
    [Fact]
    public void Ein_zu_grosser_Beleg_geht_nicht_hinaus()
    {
        var optionen = new ClaudeOptions { Enabled = true, ApiKey = "sk-erfunden", MaxBytes = 100 };

        Assert.True(Leser(optionen).Available);

        Assert.True(ClaudeDocumentReader.DarfHinaus(100, "application/pdf", optionen));
        Assert.False(ClaudeDocumentReader.DarfHinaus(101, "application/pdf", optionen));
    }

    /// <summary>
    /// Was kein Bild und kein PDF ist, geht nicht hinaus.
    /// </summary>
    /// <remarks>
    /// In der echten Ablage liegen auch XML- und CSV-Dateien — Kontoauszüge aus dem
    /// Bankabruf. Die haben ihren Text schon; sie hinauszuschicken kostete Geld und brächte
    /// nichts.
    /// </remarks>
    [Theory]
    [InlineData("text/plain")]
    [InlineData("text/xml")]
    [InlineData("text/csv")]
    [InlineData("application/octet-stream")]
    public void Was_kein_Bild_und_kein_PDF_ist_geht_nicht_hinaus(string typ)
        => Assert.False(ClaudeDocumentReader.DarfHinaus(3, typ, Offen));

    /// <summary>Und was eines ist, geht hinaus — sonst spräche die Prüfung darüber nur gut.</summary>
    /// <remarks>
    /// Ohne diese Gegenprobe bestünde die Prüfung darüber auch dann, wenn gar nichts mehr
    /// hinausginge. Eine Schranke, die alles anhält, ist so wertlos wie keine.
    /// </remarks>
    [Theory]
    [InlineData("application/pdf")]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("IMAGE/JPEG")]
    public void Ein_Bild_und_ein_PDF_gehen_hinaus(string typ)
        => Assert.True(ClaudeDocumentReader.DarfHinaus(3, typ, Offen));

    private static readonly ClaudeOptions Offen = new() { Enabled = true, ApiKey = "sk-erfunden" };

    // ── Der Schlüssel ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// In der versionierten Einstellung steht kein Schlüssel, und der Dienst ist aus.
    /// </summary>
    /// <remarks>
    /// Diese Datei liegt in einem öffentlichen Verzeichnis. Ein Schlüssel darin wäre nicht
    /// nur offen, sondern dauerhaft offen: Er stünde in der Geschichte, auch nachdem ihn
    /// jemand herausnimmt.
    /// </remarks>
    [Fact]
    public void Die_Einstellung_traegt_keinen_Schluessel()
    {
        var pfad = Path.Combine(AppContext.BaseDirectory, "Einstellungen", "appsettings.json");
        using var datei = JsonDocument.Parse(File.ReadAllText(pfad));

        var abschnitt = datei.RootElement.GetProperty("Claude");

        Assert.Equal(string.Empty, abschnitt.GetProperty("ApiKey").GetString());
        Assert.False(abschnitt.GetProperty("Enabled").GetBoolean());
    }

    /// <summary>
    /// Der Schlüssel kommt im Container überhaupt an.
    /// </summary>
    /// <remarks>
    /// <para>Ohne diese Zeilen in der Aufstellung liesse sich der Zugang gar nicht
    /// einrichten: Im Betrieb gibt es keine user-secrets, und die versionierte Einstellung
    /// trägt zu Recht keinen Schlüssel. Der Knopf erschiene dann nie, und niemand wüsste,
    /// woran es liegt.</para>
    /// <para>Dass das keine erfundene Sorge ist, steht am Postausgang: Der blieb stumm aus,
    /// weil das Kennwort unter einem Namen stand, den niemand las.</para>
    /// </remarks>
    [Fact]
    public void Der_Schluessel_kommt_im_Container_an()
    {
        var aufstellung = Lies("Aufstellung", "docker-compose.yml");

        Assert.Contains("Claude__ApiKey: ${CLAUDE_SCHLUESSEL", aufstellung, StringComparison.Ordinal);
        Assert.Contains("Claude__Enabled:", aufstellung, StringComparison.Ordinal);

        // Und die Vorlage nennt ihn, sonst trüge sie ihn niemand ein — leer, versteht sich.
        var vorlage = Lies("Aufstellung", "env.example");

        Assert.Contains("CLAUDE_SCHLUESSEL=\n", vorlage.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("CLAUDE_AKTIV=false", vorlage, StringComparison.Ordinal);
    }

    /// <summary>Das voreingestellte Modell ist das, worauf man sich geeinigt hat.</summary>
    [Fact]
    public void Haiku_ist_voreingestellt()
    {
        Assert.Equal("claude-haiku-5-5", new ClaudeOptions().Model);
        Assert.False(new ClaudeOptions().Enabled);
        Assert.Equal(string.Empty, new ClaudeOptions().ApiKey);
    }

    // ── Was mit dem Gelesenen geschieht ───────────────────────────────────────────────────

    /// <summary>
    /// Der abgeschriebene Text wird abgelegt — und als Modelltext gekennzeichnet.
    /// </summary>
    /// <remarks>
    /// Das ist der eigentliche Gewinn: Ein abfotografiertes Blatt hat im Container keinen
    /// Text, weil die mitgelieferte Texterkennung ein Windows-Programm ist. Ohne Text greift
    /// keine Leseregel und keine Suche.
    /// </remarks>
    [Fact]
    public async Task Der_abgeschriebene_Text_wird_abgelegt()
    {
        var id = await Beleg("foto.jpg", text: null);

        var gelesen = await Dienst(Fund("Stadtwerke Musterstadt\nRechnung 4711")).ReadAsync(id);

        Assert.NotNull(gelesen);
        Assert.True(gelesen!.TextStored);

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == id);

        Assert.Equal("Stadtwerke Musterstadt\nRechnung 4711", beleg.ContentText);
        Assert.Equal(TextSource.LanguageModel, beleg.TextSource);
    }

    /// <summary>
    /// Ein vorhandener Text bleibt stehen.
    /// </summary>
    /// <remarks>
    /// Ein vorhandener Text kommt aus der Textebene eines PDF — der steht da zeichengenau.
    /// Ihn durch eine Abschrift zu ersetzen hieße Sicheres gegen Wahrscheinliches tauschen,
    /// und niemand sähe es hinterher.
    /// </remarks>
    [Fact]
    public async Task Ein_vorhandener_Text_bleibt_stehen()
    {
        var id = await Beleg("rechnung.pdf", text: "Der echte Text aus dem PDF");

        var gelesen = await Dienst(Fund("Etwas ganz anderes")).ReadAsync(id);

        Assert.NotNull(gelesen);
        Assert.False(gelesen!.TextStored);

        using var context = database.Context();
        Assert.Equal("Der echte Text aus dem PDF", context.Documents.Single(d => d.Id == id).ContentText);
    }

    /// <summary>
    /// Die gelesenen <em>Werte</em> werden nicht abgelegt.
    /// </summary>
    /// <remarks>
    /// <para>Der Kern der ganzen Anbindung. Ein Modell erfindet Beträge und Daten
    /// überzeugend, und ein erfundener Betrag in der Ablage sieht aus wie ein gelesener.
    /// Beim Text ist das anders: Der steht als Ganzes da und lässt sich nachlesen.</para>
    /// <para>Deshalb kommen Datum, Betrag und Titel zurück — und landen nirgends, bis
    /// jemand sie bestätigt.</para>
    /// </remarks>
    [Fact]
    public async Task Die_gelesenen_Werte_landen_nirgends()
    {
        var id = await Beleg("foto.jpg", text: null);

        var fund = Fund(
            "Irgendein Text",
            datum: new DateOnly(2026, 3, 14),
            betrag: 486.20m,
            titel: "Stadtwerke Jahresabrechnung");

        var gelesen = await Dienst(fund).ReadAsync(id);

        Assert.Equal(new DateOnly(2026, 3, 14), gelesen!.DocumentDate);
        Assert.Equal(486.20m, gelesen.Amount);

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == id);

        Assert.NotEqual(new DateOnly(2026, 3, 14), beleg.DocumentDate);
        Assert.NotEqual("Stadtwerke Jahresabrechnung", beleg.Title);
    }

    /// <summary>Ohne eingerichteten Zugang gibt der Dienst nichts zurück und fasst nichts an.</summary>
    /// <remarks>
    /// Hier stand bis zum 24.12.2026 zusaetzlich <c>Assert.False(dienst.Available)</c>. Die
    /// Eigenschaft gibt es nicht mehr, und das ist die Aenderung: Ob jemand liest, haengt am
    /// Blatt und nicht an der Einrichtung. Die Frage stellt jetzt
    /// <see cref="LeserwahlTests"/> je Beleg. Was dieser Fall sichert — nichts zurueck,
    /// nichts angefasst — pruefen die beiden Behauptungen unten unveraendert.
    /// </remarks>
    [Fact]
    public async Task Ohne_Zugang_bleibt_der_Beleg_unberuehrt()
    {
        var id = await Beleg("foto.jpg", text: null);

        var dienst = Dienst(new NoDocumentReader());

        Assert.Null(await dienst.ReadAsync(id));

        using var context = database.Context();
        Assert.Null(context.Documents.Single(d => d.Id == id).ContentText);
    }

    /// <summary>
    /// Einen Beleg, den es nicht gibt, liest niemand — und auch nicht ersatzweise einen anderen.
    /// </summary>
    /// <remarks>
    /// Es liegt eigens ein Beleg daneben. Ohne ihn bestünde die Prüfung auch dann, wenn der
    /// Dienst sich irgendeinen griffe: In einer leeren Ablage gibt es nichts zu greifen.
    /// </remarks>
    [Fact]
    public async Task Einen_unbekannten_Beleg_liest_niemand()
    {
        var vorhanden = await Beleg("foto.jpg", text: null);

        Assert.Null(await Dienst(Fund("egal")).ReadAsync(vorhanden + 5_000));

        using var context = database.Context();
        Assert.Null(context.Documents.Single(d => d.Id == vorhanden).ContentText);
    }

    // ── Dass es beim einzelnen Beleg bleibt ───────────────────────────────────────────────

    /// <summary>
    /// Hinaus geht immer nur ein einzelner Beleg.
    /// </summary>
    /// <remarks>
    /// <para>Das war eine Entscheidung und keine Auslassung: „Nur auf Knopfdruck“. Ein Knopf,
    /// der hundert Belege auf einmal hinausschickt, ist etwas anderes als einer, der einen
    /// schickt — auch wenn beide gleich aussehen.</para>
    /// <para><b>Am 28.12.2026 enger gefasst.</b> Bis dahin verbot diese Prüfung jede Schleife
    /// im Dienst — <c>foreach</c>, <c>ToListAsync</c>, <c>Take(</c>. Das war ein Stellvertreter
    /// für das Gemeinte und traf einen Fall mit, den der Satz oben gar nicht beschreibt: einen
    /// Lauf, der <em>nichts hinausschickt</em>, weil er auf <see cref="ILocalDateReader"/>
    /// festgelegt ist. Geprüft wird jetzt das Gemeinte selbst.</para>
    /// <para><b>Die Wahl ist die Stelle, an der ein Beleg hinausgehen kann.</b>
    /// <see cref="IDocumentReaderChoice"/> gibt einen Beleg ohne Text nach draußen. Sie darf
    /// darum genau einmal im Dienst vorkommen und genau dort, wo es um einen Beleg geht.</para>
    /// <para>Am Verhalten ist das nicht festzuhalten: Ein Dienst ohne Sammellauf und einer
    /// mit einem, den gerade niemand aufruft, verhalten sich gleich. Also am Quelltext.</para>
    /// </remarks>
    [Fact]
    public void Hinaus_geht_immer_nur_ein_einzelner_Beleg()
    {
        var quelle = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Dienste", "DocumentReadingService.cs"));

        var stapel = Abschnitt(quelle, "DateFromModelBatchAsync", "ReadAsync(int id");

        // Genau eine Schleife im Dienst, und sie steht im Stapel. Jede weitere waere eine,
        // von der niemand geprueft hat, wem sie die Belege gibt.
        Assert.Equal(1, Vorkommen(quelle, "foreach"));
        Assert.Contains("foreach", stapel, StringComparison.Ordinal);

        // Und diese eine fragt den oertlichen Leser, nicht die Wahl. Damit kann die Wahl
        // nur dort stehen, wo es um einen Beleg geht.
        Assert.DoesNotContain("wahl", stapel, StringComparison.Ordinal);
        Assert.Contains("oertlich.", stapel, StringComparison.Ordinal);

        var endpunkte = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Endpunkte", "ExtensionEndpoints.cs"));

        Assert.Contains("\"/{id:int}/lesen\"", endpunkte, StringComparison.Ordinal);
    }

    private static int Vorkommen(string text, string teil)
    {
        var zahl = 0;

        for (var ab = text.IndexOf(teil, StringComparison.Ordinal); ab >= 0;
             ab = text.IndexOf(teil, ab + teil.Length, StringComparison.Ordinal))
        {
            zahl++;
        }

        return zahl;
    }

    /// <summary>Das Stück Quelltext zwischen zwei Marken.</summary>
    private static string Abschnitt(string quelle, string von, string bis)
    {
        var ab = quelle.IndexOf(von, StringComparison.Ordinal);
        Assert.True(ab >= 0, $"Marke {von} steht nicht im Quelltext.");

        var hin = quelle.IndexOf(bis, ab, StringComparison.Ordinal);
        Assert.True(hin > ab, $"Marke {bis} steht nicht hinter {von}.");

        return quelle[ab..hin];
    }

    // ── Die Maske ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Knopf steht nur da, wenn ein Leser eingerichtet ist.
    /// </summary>
    [Fact]
    public void Der_Knopf_haengt_am_eingerichteten_Zugang()
    {
        var maske = Bildschirm();

        Assert.Contains("@if (leser is { Available: true } wer)", maske, StringComparison.Ordinal);
    }

    /// <summary>
    /// Der auswärtige Leser sagt von sich, dass er nicht lokal ist.
    /// </summary>
    /// <remarks>
    /// Daran hängt die Warnung am Knopf. Stünde hier das Falsche, bliebe sie weg, und ein
    /// Gehaltszettel ginge hinaus, ohne dass vorher jemand gefragt worden wäre.
    /// </remarks>
    [Fact]
    public void Der_auswaertige_Leser_sagt_dass_er_nicht_lokal_ist()
        => Assert.False(Leser(new ClaudeOptions { Enabled = true, ApiKey = "egal" }).Local);

    /// <summary>Ein Leser, wie ihn der Server meldet.</summary>
    private static DocumentReaderStateDto Leser(bool hier, string modell = "qwen2.5:7b")
        => new() { Available = true, Model = modell, Local = hier };

    /// <summary>
    /// Am Knopf steht, dass das Blatt den Rechner verlässt.
    /// </summary>
    /// <remarks>
    /// Und zwar <em>vorher</em>. Eine Meldung hinterher kommt zu spät: Was hinausgegangen
    /// ist, ist hinausgegangen.
    /// </remarks>
    [Fact]
    public void Am_Knopf_steht_dass_der_Beleg_hinausgeht()
    {
        var hinweis = ScanTriage.Lesehinweis(Leser(hier: false, "claude-opus-5"));

        Assert.Contains("verlässt dabei diesen Rechner", hinweis, StringComparison.Ordinal);
        Assert.Contains("claude-opus-5", hinweis, StringComparison.Ordinal);
    }

    /// <summary>
    /// Beim lokalen Leser steht dort das Gegenteil — und das muss es auch.
    /// </summary>
    /// <remarks>
    /// Derselbe Satz wäre hier eine Unwahrheit, und zwar eine, die vom Knopf abhält: Wer
    /// liest, dass sein Gehaltszettel das Haus verlässt, drückt nicht. Deshalb kommt die
    /// Angabe vom Leser und nicht aus der Maske.
    /// </remarks>
    [Fact]
    public void Beim_lokalen_Leser_bleibt_der_Beleg_hier()
    {
        var hinweis = ScanTriage.Lesehinweis(Leser(hier: true));

        Assert.Contains("verlässt ihn nicht", hinweis, StringComparison.Ordinal);
        Assert.DoesNotContain("verlässt dabei", hinweis, StringComparison.Ordinal);
    }

    /// <summary>
    /// Der Modellname steht im Hinweis und nicht am Knopf.
    /// </summary>
    /// <remarks>
    /// „gemma4:12b“ sagt niemandem, was geschieht. Was jeder versteht, ist, ob das Blatt
    /// hierbleibt — und genau das steht am Knopf.
    /// </remarks>
    [Theory]
    [InlineData(true, "Werte vom Sprachmodell lesen")]
    [InlineData(false, "Mit Claude lesen")]
    public void Am_Knopf_steht_was_geschieht_und_kein_Modellname(bool hier, string erwartet)
    {
        var knopf = ScanTriage.Leseknopf(Leser(hier, "gemma4:12b"), laeuft: false);

        Assert.Equal(erwartet, knopf);
        Assert.DoesNotContain("gemma", knopf, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Läuft gerade einer, sagt der Knopf das — und nennt dabei kein Modell.</summary>
    [Fact]
    public void Waehrend_des_Lesens_steht_das_am_Knopf()
    {
        Assert.Equal("Liest …", ScanTriage.Leseknopf(Leser(hier: true), laeuft: true));
        Assert.Equal("Liest …", ScanTriage.Leseknopf(Leser(hier: false), laeuft: true));
    }

    // ── Der Typ, den das gelesene Wort vorschlägt ─────────────────────────────────────────

    private static readonly DocumentTypeDto[] Arten =
    [
        new() { Id = 7, Name = "Rechnung", Area = DocumentArea.Other },
        new() { Id = 8, Name = "Handwerkerrechnung", Area = DocumentArea.Housing },
        new() { Id = 9, Name = "Versicherungspolice", Area = DocumentArea.Insurance },
    ];

    /// <summary>Trifft das gelesene Wort einen Typnamen genau, ist es der Vorschlag.</summary>
    [Theory]
    [InlineData("Rechnung", 7)]
    [InlineData("rechnung", 7)]
    [InlineData("  Rechnung  ", 7)]
    [InlineData("Handwerkerrechnung", 8)]
    public void Ein_genauer_Namenstreffer_wird_vorgeschlagen(string gelesen, int erwartet)
        => Assert.Equal(erwartet, ScanTriage.TypNachWort(Arten, gelesen));

    /// <summary>
    /// Ein Teiltreffer schlägt nichts vor.
    /// </summary>
    /// <remarks>
    /// <para>„Rechnung“ steckt in „Handwerkerrechnung“ — und in der echten Ablage noch in
    /// Arztrechnung, Beitragsrechnung und Stromrechnung. Würde enthalten statt genau
    /// verglichen, zeigte die Markierung gerade dort auf ein beliebiges dieser Kästchen, wo
    /// das Modell am sichersten ist.</para>
    /// <para>Umgekehrt genauso: „Versicherungsschein“ ist kein „Versicherungspolice“. Das
    /// Modell sagt das oft, und es meint das Richtige — aber raten darf die Markierung
    /// nicht. Das gelesene Wort steht daneben im Lesefund; wählen tut ein Mensch.</para>
    /// </remarks>
    [Theory]
    [InlineData("Beitragsrechnung")]
    [InlineData("Versicherungsschein")]
    [InlineData("Entgeltbescheinigung")]
    public void Ein_Teiltreffer_schlaegt_nichts_vor(string gelesen)
        => Assert.Null(ScanTriage.TypNachWort(Arten, gelesen));

    /// <summary>Ohne gelesenes Wort gibt es keinen Vorschlag.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Ohne_gelesenes_Wort_kein_Vorschlag(string? gelesen)
        => Assert.Null(ScanTriage.TypNachWort(Arten, gelesen));

    /// <summary>Und ohne Typen im Haushalt auch nicht.</summary>
    [Fact]
    public void Ohne_Typen_kein_Vorschlag()
        => Assert.Null(ScanTriage.TypNachWort([], "Rechnung"));

    // ── Das Objekt aus dem gelesenen Absender ─────────────────────────────────────────────

    private static ObjectHitDto Treffer(string name) => new()
    {
        TargetType = LinkTargetType.Policy,
        TargetId = 4711,
        Label = name,
        TargetLabel = "Vertrag",
        Subtitle = "aus der Suche",
    };

    /// <summary>Genau ein Treffer wird vorgeschlagen — mit seiner Begründung.</summary>
    [Fact]
    public void Ein_einziger_Treffer_wird_vorgeschlagen()
    {
        var ziel = ScanTriage.ZielAusAbsender(
            "Musterversicherung AG", [Treffer("Haftpflicht")]);

        Assert.NotNull(ziel);
        Assert.Equal("Haftpflicht", ziel.Label);
        Assert.Equal(LinkTargetType.Policy, ziel.TargetType);
        Assert.Equal(4711, ziel.TargetId);
    }

    /// <summary>
    /// Die Begründung nennt den gelesenen Absender.
    /// </summary>
    /// <remarks>
    /// Ein Vorschlag ohne Begründung zwingt zum Nachsehen und hat dann nichts gespart. Zu
    /// beurteilen ist hier genau der gelesene Absender: Steht dort etwas anderes, als auf dem
    /// Blatt zu lesen ist, fällt der Vorschlag sofort auf. Die älteren Herkünfte —
    /// Bestellnummer und gelernte Regel — tun dasselbe.
    /// </remarks>
    [Fact]
    public void Die_Begruendung_nennt_den_gelesenen_Absender()
    {
        var ziel = ScanTriage.ZielAusAbsender(
            "Musterversicherung AG", [Treffer("Haftpflicht")]);

        Assert.NotNull(ziel);
        Assert.Contains("Musterversicherung AG", ziel.Subtitle, StringComparison.Ordinal);
        Assert.Contains("Absender", ziel.Subtitle, StringComparison.Ordinal);
        Assert.DoesNotContain("aus der Suche", ziel.Subtitle, StringComparison.Ordinal);
    }

    /// <summary>
    /// Zwei Treffer schlagen nichts vor.
    /// </summary>
    /// <remarks>
    /// Zwei sind keine Zuordnung, sondern eine Frage — und die stellt das Suchfeld darunter
    /// besser. Eine falsche Ablage legt einen Beleg still an ein fremdes Objekt und kostet
    /// damit mehr als eine falsche Kategorie.
    /// </remarks>
    [Fact]
    public void Zwei_Treffer_schlagen_nichts_vor()
        => Assert.Null(ScanTriage.ZielAusAbsender(
            "Musterbank", [Treffer("Girokonto"), Treffer("Tagesgeld")]));

    /// <summary>Kein Treffer, kein Vorschlag.</summary>
    [Fact]
    public void Ohne_Treffer_kein_Vorschlag()
        => Assert.Null(ScanTriage.ZielAusAbsender("Musterwerke", []));

    /// <summary>Und ohne gelesenen Absender erst recht nicht.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Ohne_Absender_kein_Vorschlag(string? absender)
        => Assert.Null(ScanTriage.ZielAusAbsender(absender, [Treffer("Haftpflicht")]));

    /// <summary>Ohne Modellnamen bleibt der Hinweis ein ganzer Satz.</summary>
    /// <remarks>
    /// Der eingebaute Leser meldet einen leeren Namen. Stünde der ungeprüft im Satz, läse
    /// dort „Legt dieses Blatt  auf diesem Rechner vor" — mit zwei Leerzeichen und ohne Sinn.
    /// </remarks>
    [Fact]
    public void Ohne_Modellnamen_bleibt_der_Hinweis_lesbar()
    {
        var hinweis = ScanTriage.Lesehinweis(Leser(hier: true, modell: string.Empty));

        Assert.Contains("ein Sprachmodell", hinweis, StringComparison.Ordinal);
        Assert.DoesNotContain("  ", hinweis, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Tafel benutzt nur Klassen, die es im Stilblatt wirklich gibt.
    /// </summary>
    /// <remarks>
    /// Ein erfundener Klassenname fällt beim Bauen nicht auf — die Seite meldet null Fehler
    /// und sieht trotzdem falsch aus. Darum hier, und nicht beim Hinsehen.
    /// </remarks>
    [Fact]
    public void Die_Tafel_benutzt_nur_vorhandene_Klassen()
    {
        var stilblatt = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

        foreach (var klasse in new[] { "reading-panel", "reading-head", "reading-grid" })
        {
            // Mit der geschweiften Klammer, nicht ohne: Der blosse Name steht auch in
            // „.reading-panel .triage-hint". Eine umbenannte Regel bliebe sonst unbemerkt —
            // gemessen am 12.12.2026, die Prüfung blieb grün.
            Assert.Contains($".{klasse} {{", stilblatt, StringComparison.Ordinal);
            Assert.Contains($"class=\"{klasse}\"", Bildschirm(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Der Knopf fragt nach demselben Blatt, das gleich darauf gelesen wird.
    /// </summary>
    /// <remarks>
    /// <para><b>Was hier schiefgehen koennte.</b> Zwei Wege fuehren zur selben Zeile: Die
    /// Anzeige fragt, wer diesen Beleg laese, und das Lesen fragt es gleich noch einmal.
    /// Fragte einer von beiden etwas anderes — den Zustand ohne Beleg etwa, oder einen
    /// gekuerzten Text —, stuende am Knopf ein Modell und antwortete ein anderes. Der
    /// Nutzer liest „bleibt auf diesem Rechner" und das Blatt ginge hinaus.</para>
    /// <para>Deshalb wird nicht geprueft, <em>was</em> herauskommt, sondern <em>wonach
    /// gefragt</em> wurde: zweimal dasselbe, und zwar der Text des Belegs.</para>
    /// </remarks>
    [Fact]
    public async Task Der_Knopf_fragt_nach_demselben_Blatt_wie_das_Lesen()
    {
        const string text = "Rechnung ueber zwoelf Euro";

        var id = await Beleg("rechnung.pdf", text);
        var wahl = new MerkendeWahl(new FesterLeser(Fund("abgeschrieben")));
        var dienst = Dienst(wahl);

        var zustand = await dienst.ZustandFuerAsync(id);
        await dienst.ReadAsync(id);

        Assert.NotNull(zustand);
        Assert.Equal(2, wahl.Fragen.Count);
        Assert.Equal(text, wahl.Fragen[0]);
        Assert.Equal(wahl.Fragen[0], wahl.Fragen[1]);
    }

    /// <summary>
    /// Zu einem Beleg, den es nicht gibt, gibt es auch keinen Knopf.
    /// </summary>
    [Fact]
    public async Task Ohne_Beleg_gibt_es_keinen_Knopfzustand()
    {
        await Beleg("daneben.pdf", "damit nicht der leere Bestand die Pruefung besteht");

        var wahl = new MerkendeWahl(new FesterLeser(Fund("abgeschrieben")));

        Assert.Null(await Dienst(wahl).ZustandFuerAsync(id: 987654));
        Assert.Empty(wahl.Fragen);
    }

    // ── Gerüst ────────────────────────────────────────────────────────────────────────────

    private static string Lies(params string[] teile)
        => File.ReadAllText(Path.Combine([AppContext.BaseDirectory, .. teile]));

    private static string Bildschirm()
        => File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "ScanTriage.razor"));

    private static ClaudeDocumentReader Leser(ClaudeOptions optionen)
        => new(
            new AiSettingsStore(new LanguageModelOptions(), optionen),
            NullLogger<ClaudeDocumentReader>.Instance);

    private static DocumentFacts Fund(
        string text, DateOnly? datum = null, decimal? betrag = null, string? titel = null)
        => new()
        {
            Text = text,
            DocumentDate = datum,
            Amount = betrag,
            Title = titel,
            Model = "claude-haiku-5-5",
        };

    private DocumentReadingService Dienst(DocumentFacts fund) => Dienst(new FesterLeser(fund));

    private DocumentReadingService Dienst(IDocumentReader leser) => Dienst(new FesteWahl(leser));

    private DocumentReadingService Dienst(
        IDocumentReaderChoice wahl, ILocalDateReader? oertlich = null)
    {
        var context = database.Context();

        return new DocumentReadingService(
            context,
            new DocumentService(
                context,
                TestDatabase.PathService(ablage),
                new ObjectLabelService(context),
                clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            wahl,
            oertlich ?? new StummerDatumsleser(),
            clock);
    }

    /// <summary>
    /// Ein örtlicher Leser, der nie etwas findet.
    /// </summary>
    /// <remarks>
    /// Die Voreinstellung für alle Prüfungen, die mit dem Stapel nichts zu tun haben: Wer
    /// den einzelnen Leseknopf prüft, soll nicht nebenbei ein Datum gesetzt bekommen.
    /// </remarks>
    private sealed class StummerDatumsleser : ILocalDateReader
    {
        public bool CanRead(string? text) => false;

        public Task<DateOnly?> DatumAsync(string? text, CancellationToken ct = default)
            => Task.FromResult<DateOnly?>(null);
    }

    /// <summary>Haelt fest, wonach gefragt wurde — und gibt immer denselben Leser.</summary>
    private sealed class MerkendeWahl(IDocumentReader leser) : IDocumentReaderChoice
    {
        public List<string?> Fragen { get; } = [];

        public IDocumentReader For(string? text)
        {
            Fragen.Add(text);

            return leser;
        }
    }

    /// <summary>Immer derselbe Leser, gleich welches Blatt.</summary>
    /// <remarks>
    /// Welcher Leser welchen Beleg bekommt, prueft <see cref="LeserwahlTests"/> an der Weiche
    /// selbst. Hier geht es um das, was der Dienst mit der Antwort macht — dafuer soll die
    /// Wahl nichts tun.
    /// </remarks>
    private sealed class FesteWahl(IDocumentReader leser) : IDocumentReaderChoice
    {
        public IDocumentReader For(string? text) => leser;
    }

    /// <summary>
    /// Legt einen Beleg samt Datei an — ohne Datei öffnet ihn niemand.
    /// </summary>
    /// <remarks>
    /// Die Art ergibt sich aus der Endung und steht nicht am Eintrag: Genau so holt der
    /// Dienst sie auch. Stünde sie hier eigens, prüfte der Test seine eigene Angabe.
    /// </remarks>
    private async Task<int> Beleg(string name, string? text)
    {
        var relativ = Path.Combine("Sonstiges", name);
        var absolut = Path.Combine(ablage, relativ);

        Directory.CreateDirectory(Path.GetDirectoryName(absolut)!);
        await File.WriteAllBytesAsync(absolut, [0x25, 0x50, 0x44, 0x46]);

        using var context = database.Context();
        var beleg = new Document
        {
            HouseholdId = database.HouseholdId,
            Title = "Scannen0001",
            FileName = name,
            RelativePath = relativ,
            Extension = Path.GetExtension(name),
            Area = DocumentArea.Other,
            DocumentDate = new DateOnly(2026, 1, 1),
            ContentText = text,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(beleg);
        await context.SaveChangesAsync();

        return beleg.Id;
    }

    /// <summary>Antwortet immer dasselbe — was ein Modell antwortet, prüft kein Test.</summary>
    private sealed class FesterLeser(DocumentFacts fund) : IDocumentReader
    {
        public bool Available => true;

        public string ModelName => fund.Model;

        public bool Local => false;

        /// <summary>Womit er gefragt wurde — damit prüfbar ist, dass der Text mitgeht.</summary>
        public string? Bekam { get; private set; }

        public Task<DocumentFacts?> ReadAsync(
            byte[] inhalt, string medientyp, string? text = null,
        IReadOnlyList<string>? arten = null, CancellationToken ct = default)
        {
            Bekam = text;

            return Task.FromResult<DocumentFacts?>(fund);
        }
    }
}
