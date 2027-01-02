using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Client.Components;
using FinanzApp.Client.Pages;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Bereich wird gewählt, nicht geerbt.
/// </summary>
/// <remarks>
/// <para>Bis zum 02.01.2027 galt beim Ablegen <c>dokument.Area = typ.Area</c>. Damit sagte die
/// Belegart nicht nur, <em>was</em> ein Beleg ist, sondern auch, <em>wo</em> er liegt — und das
/// ist die falsche Abhängigkeit. Sie zwang jeden Bereich zu seiner eigenen Abschrift desselben
/// Wortes: Wer dasselbe Blatt in zwei Bereichen führt, braucht zwei gleichbedeutende Arten,
/// und für den nächsten Bereich eine dritte.</para>
/// <para>Die Art schlägt den Bereich weiter vor. Ein Vorschlag, den man übergehen kann, ist
/// keine Abhängigkeit — und die Probe darauf ist genau die hier: ob ein Beleg anders liegen
/// kann, als seine Art sagt.</para>
/// </remarks>
public sealed class BereichWahlTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 1);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentService Documents(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private ScanInboxService Inbox(FinanzAppDbContext context)
        => new(context, Documents(context), clock);

    private static int Art(FinanzAppDbContext context, string name, DocumentArea bereich)
    {
        var typ = new DocumentType { Name = name, Area = bereich };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();
        return typ.Id;
    }

    private int Fach(FinanzAppDbContext context, string name, DocumentArea bereich)
    {
        var ordner = new DocumentFolder { Name = name, Area = bereich, CreatedAt = clock.Now };
        context.DocumentFolders.Add(ordner);
        context.SaveChanges();
        return ordner.Id;
    }

    /// <summary>Ein wartender Beleg, flach im Bereichsordner — so liefert die Einlieferung ab.</summary>
    private int Wartend(FinanzAppDbContext context)
    {
        var relativ = "Sonstiges/Scannen0042.pdf";
        var absolut = Path.Combine(root, relativ.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(absolut)!);
        File.WriteAllText(absolut, "Beleg");

        var dokument = new Document
        {
            Title = "Scannen0042",
            RelativePath = relativ,
            FileName = "Scannen0042.pdf",
            Extension = ".pdf",
            Area = DocumentArea.Other,
            DocumentDate = new DateOnly(2026, 10, 20),
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(dokument);
        context.SaveChanges();

        var eingang = new ScanInboxItem { DocumentId = dokument.Id, CreatedAt = clock.Now };
        context.ScanInbox.Add(eingang);
        context.SaveChanges();
        return eingang.Id;
    }

    private static Document Dokument(FinanzAppDbContext context, int eingangId)
    {
        var eingang = context.ScanInbox.Single(x => x.Id == eingangId);
        return context.Documents.Single(d => d.Id == eingang.DocumentId);
    }

    // ── Ablegen ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Derselbe Artname, ein anderer Bereich — das ist der ganze Zweck.
    /// </summary>
    /// <remarks>
    /// Eine Kündigung am Stromvertrag gehört ins Wohnen, eine an der Police zur Versicherung.
    /// Das Blatt heißt beide Male gleich; das Objekt dahinter entscheidet.
    /// </remarks>
    [Fact]
    public async Task Ein_gewaehlter_Bereich_schlaegt_den_der_Art()
    {
        using var context = database.Context();
        var art = Art(context, "Kündigung", DocumentArea.Housing);
        var eingang = Wartend(context);

        await Inbox(context).AssignAsync(eingang, new AssignScanInboxRequest
        {
            DocumentTypeId = art,
            Area = DocumentArea.Insurance,
        });

        Assert.Equal(DocumentArea.Insurance, Dokument(context, eingang).Area);
    }

    /// <summary>Ohne Wahl gilt weiter der Vorschlag der Art.</summary>
    /// <remarks>
    /// Der Einklick im Posteingang nennt keinen Bereich — er zeigt ihn in der Zeile darüber
    /// und legt genau das ab. Ein Pflichtfeld zwänge ihm eine Angabe auf, die er nicht erhebt.
    /// </remarks>
    [Fact]
    public async Task Ohne_Wahl_gilt_der_Vorschlag_der_Art()
    {
        using var context = database.Context();
        var art = Art(context, "Kündigung", DocumentArea.Housing);
        var eingang = Wartend(context);

        await Inbox(context).AssignAsync(eingang, new AssignScanInboxRequest
        {
            DocumentTypeId = art,
        });

        Assert.Equal(DocumentArea.Housing, Dokument(context, eingang).Area);
    }

    /// <summary>Und die Datei geht mit: Der Bereich ist der Ordner auf der Platte.</summary>
    [Fact]
    public async Task Die_Datei_wandert_in_den_gewaehlten_Bereich()
    {
        using var context = database.Context();
        var art = Art(context, "Kündigung", DocumentArea.Housing);
        var eingang = Wartend(context);

        await Inbox(context).AssignAsync(eingang, new AssignScanInboxRequest
        {
            DocumentTypeId = art,
            Area = DocumentArea.Insurance,
        });

        Assert.StartsWith("Versicherungen/", Dokument(context, eingang).RelativePath);
    }

    /// <summary>
    /// Das Fach wird am gewählten Bereich gemessen, nicht am Bereich der Art.
    /// </summary>
    /// <remarks>
    /// Ohne diese Zeile wäre die Bereichswahl eine halbe Sache: Wer Versicherung wählt und
    /// das Versicherungsfach dazu, bekäme eine Abweisung, weil die Art Wohnen vorschlägt.
    /// </remarks>
    [Fact]
    public async Task Das_Fach_wird_am_gewaehlten_Bereich_gemessen()
    {
        using var context = database.Context();
        var art = Art(context, "Kündigung", DocumentArea.Housing);
        var fach = Fach(context, "Verträge", DocumentArea.Insurance);
        var eingang = Wartend(context);

        await Inbox(context).AssignAsync(eingang, new AssignScanInboxRequest
        {
            DocumentTypeId = art,
            Area = DocumentArea.Insurance,
            FolderId = fach,
        });

        Assert.Equal(fach, Dokument(context, eingang).FolderId);
    }

    /// <summary>Und ein Fach aus dem Bereich der Art wird jetzt abgewiesen.</summary>
    [Fact]
    public async Task Ein_Fach_aus_dem_Bereich_der_Art_wird_abgewiesen()
    {
        using var context = database.Context();
        var art = Art(context, "Kündigung", DocumentArea.Housing);
        var fach = Fach(context, "Mietsache", DocumentArea.Housing);
        var eingang = Wartend(context);

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Inbox(context).AssignAsync(eingang, new AssignScanInboxRequest
            {
                DocumentTypeId = art,
                Area = DocumentArea.Insurance,
                FolderId = fach,
            }));
    }

    // ── Nachträglich ändern ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Wechselt der Bereich, fällt das Fach.
    /// </summary>
    /// <remarks>
    /// Der Hinweg war bewacht — ein Fach aus einem fremden Bereich wird abgewiesen. Der
    /// Rückweg war es nicht: Ein Bereichswechsel ließ das Fach stehen, und der Beleg hing
    /// danach in einem Fach, das sein eigener Bereichsfilter nie zeigt.
    /// </remarks>
    [Fact]
    public async Task Ein_Bereichswechsel_nimmt_das_Fach_mit()
    {
        using var context = database.Context();
        var art = Art(context, "Kündigung", DocumentArea.Housing);
        var fach = Fach(context, "Mietsache", DocumentArea.Housing);
        var eingang = Wartend(context);

        await Inbox(context).AssignAsync(eingang, new AssignScanInboxRequest
        {
            DocumentTypeId = art,
            FolderId = fach,
        });

        var id = Dokument(context, eingang).Id;

        await Documents(context).UpdateAsync(id, new UpdateDocumentRequest
        {
            Title = "Kündigung",
            DocumentTypeId = art,
            Area = DocumentArea.Insurance,
        });

        Assert.Null(context.Documents.Single(d => d.Id == id).FolderId);
    }

    /// <summary>Bleibt der Bereich, bleibt das Fach.</summary>
    /// <remarks>
    /// Die Gegenprobe. Ohne sie bestuende die Regel auch dann, wenn sie das Fach bei jedem
    /// Speichern wegwirft — und eine Titelkorrektur nähme eine Einordnung mit.
    /// </remarks>
    [Fact]
    public async Task Ohne_Bereichswechsel_bleibt_das_Fach_stehen()
    {
        using var context = database.Context();
        var art = Art(context, "Kündigung", DocumentArea.Housing);
        var fach = Fach(context, "Mietsache", DocumentArea.Housing);
        var eingang = Wartend(context);

        await Inbox(context).AssignAsync(eingang, new AssignScanInboxRequest
        {
            DocumentTypeId = art,
            FolderId = fach,
        });

        var id = Dokument(context, eingang).Id;

        await Documents(context).UpdateAsync(id, new UpdateDocumentRequest
        {
            Title = "Kündigung berichtigt",
            DocumentTypeId = art,
            Area = DocumentArea.Housing,
        });

        Assert.Equal(fach, context.Documents.Single(d => d.Id == id).FolderId);
    }

    // ── Am Schirm ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Das Fach-Auswahlfeld nennt den Bereich, in den der Beleg wirklich geht.
    /// </summary>
    /// <remarks>
    /// Sonst stünde dort „unmittelbar in Wohnen“ über einem Beleg, der nach Versicherung
    /// geht — eine Zeile, die das Gegenteil dessen sagt, was der Knopf daneben tut.
    /// </remarks>
    [Fact]
    public void Das_Fachfeld_nennt_den_gewaehlten_Bereich()
    {
        IReadOnlyList<DocumentTypeDto> arten =
        [
            new() { Id = 7, Name = "Kündigung", Area = DocumentArea.Housing },
        ];

        Assert.Equal("Wohnen", ScanTriage.Bereichsname(arten, 7));
        Assert.Equal("Versicherung", ScanTriage.Bereichsname(arten, 7, DocumentArea.Insurance));
        Assert.Equal("Ablage", ScanTriage.Bereichsname(arten, null, null));
    }

    /// <summary>
    /// Wer den Bereich setzt, holt die Fächer dazu — an jeder Stelle, nicht an den zweien,
    /// die ich kenne.
    /// </summary>
    /// <remarks>
    /// Dieselbe Bauform wie bei der Belegart, und aus demselben Grund: Am 19.12.2026 lud nur
    /// einer von zwei Wegen die Fächer, und der gebaute Fachblock war deshalb fast nie zu
    /// sehen. Die Prüfung sucht die Stellen selbst; kommt ein dritter Weg dazu, fällt sie.
    /// </remarks>
    [Fact]
    public void Wer_den_Bereich_setzt_raeumt_die_Faecher_ab()
    {
        var maske = File.ReadAllText(Path.Combine("Bildschirme", "Pages", "ScanTriage.razor"));

        var stellen = new List<int>();
        for (var i = maske.IndexOf("bereich =", StringComparison.Ordinal); i >= 0;
             i = maske.IndexOf("bereich =", i + 1, StringComparison.Ordinal))
        {
            if (!maske.AsSpan(i).StartsWith("bereich ==")) { stellen.Add(i); }
        }

        Assert.True(stellen.Count >= 3,
            $"Nur {stellen.Count} Zuweisungen gefunden — die Suche greift zu kurz.");

        var klagen = new List<string>();

        foreach (var stelle in stellen)
        {
            var kopf = maske.LastIndexOf("\n    private ", stelle, StringComparison.Ordinal);
            Assert.True(kopf >= 0, "Zuweisung ausserhalb einer Methode.");

            var ende = maske.IndexOf("\n    }", stelle, StringComparison.Ordinal);
            var rumpf = maske[kopf..(ende < 0 ? maske.Length : ende)];
            var name = rumpf[..rumpf.IndexOf('(')].Split(' ')[^1];

            if (!rumpf.Contains("FaecherLadenAsync", StringComparison.Ordinal)
                && !rumpf.Contains("faecher = [];", StringComparison.Ordinal))
            {
                klagen.Add($"{name} setzt den Bereich, laesst aber die Faecher stehen.");
            }
        }

        Assert.Empty(klagen);
    }

    /// <summary>Und der gewählte Bereich geht auch wirklich mit hinaus.</summary>
    /// <remarks>
    /// Eine Chipreihe, die niemand mitschickt, wäre die schlimmste Fassung: Sie sieht aus wie
    /// eine Wahl, färbt sich beim Antippen und bewirkt nichts.
    /// </remarks>
    [Fact]
    public void Der_Pruefschirm_schickt_den_gewaehlten_Bereich_mit()
    {
        var maske = File.ReadAllText(Path.Combine("Bildschirme", "Pages", "ScanTriage.razor"));

        // Jede Ablagestelle, nicht die erste. Der Schirm hat zwei -- die gewoehnliche und
        // den Weg ueber einen neuen Erstattungsvorgang -- und die zweite liess Bereich und
        // Fach wortlos fallen, waehrend beide auf dem Schirm gewaehlt dastanden.
        //
        // Gefragt ist BereichZumAblegen und nicht das getippte Feld: Seit dem 02.01.2027
        // darf der Bereich auch aus dem verknuepften Objekt kommen, und dann steht im
        // getippten Feld nichts, waehrend das Kaestchen gruen dasteht. Beide Ablagestellen
        // schickten genau dieses leere Feld, und der Dienst wies ab.
        var stellen = new List<int>();
        for (var i = maske.IndexOf("new AssignScanInboxRequest", StringComparison.Ordinal);
             i >= 0;
             i = maske.IndexOf("new AssignScanInboxRequest", i + 1, StringComparison.Ordinal))
        {
            stellen.Add(i);
        }

        Assert.True(stellen.Count >= 2, $"Nur {stellen.Count} Ablagestelle gefunden.");

        var klagen = new List<string>();

        foreach (var stelle in stellen)
        {
            var ende = maske.IndexOf("});", stelle, StringComparison.Ordinal);
            var rumpf = maske[stelle..(ende < 0 ? maske.Length : ende)];

            if (!rumpf.Contains("Area = BereichZumAblegen", StringComparison.Ordinal))
            {
                klagen.Add($"Eine Ablagestelle schickt den Bereich nicht mit: {rumpf[..60]}");
            }

            if (!rumpf.Contains("FolderId = fach", StringComparison.Ordinal))
            {
                klagen.Add($"Eine Ablagestelle schickt das Fach nicht mit: {rumpf[..60]}");
            }
        }

        Assert.Empty(klagen);
    }

    /// <summary>
    /// Der Bearbeiten-Bereich rechnet ihn nicht mehr aus der Art.
    /// </summary>
    /// <remarks>
    /// Er schickte <c>Area = SelectedType?.Area</c> und hätte damit jede auf dem Prüfschirm
    /// getroffene Wahl beim nächsten Speichern still überschrieben — auch wenn nur der Titel
    /// berichtigt wurde. Ein Fehler, den keine PrÃ¼fung am Dienst je gesehen hätte.
    /// </remarks>
    [Fact]
    public void Der_Bearbeiten_Bereich_rechnet_ihn_nicht_aus_der_Art()
    {
        var maske = File.ReadAllText(
            Path.Combine("Bildschirme", "Components", "DocumentPane.razor"));

        // Im Aufruf und nicht irgendwo: Die Begruendung daneben nennt die alte Zeile
        // woertlich, und eine Suche ueber die ganze Datei faende sie dort wieder.
        var anfang = maske.IndexOf("new UpdateDocumentRequest", StringComparison.Ordinal);
        Assert.True(anfang >= 0, "Der Schirm speichert gar nicht mehr.");

        var ende = maske.IndexOf("});", anfang, StringComparison.Ordinal);
        var rumpf = maske[anfang..(ende < 0 ? maske.Length : ende)];

        Assert.DoesNotContain("Area = SelectedType", rumpf, StringComparison.Ordinal);
        Assert.Contains("Area = draftArea", rumpf, StringComparison.Ordinal);
        Assert.Contains("<DocumentAreaPicker", maske, StringComparison.Ordinal);
    }

    /// <summary>
    /// Ein Vorschlag sieht anders aus als eine Wahl.
    /// </summary>
    /// <remarks>
    /// Wer „Ablegen“ drückt, verantwortet den Bereich. Er soll sehen, ob ihn jemand gesetzt
    /// hat oder ob er nur aus der Art fällt — sonst trüge das gefärbte Kästchen eine
    /// Entscheidung vor, die niemand getroffen hat.
    /// </remarks>
    [Fact]
    public void Ein_Vorschlag_ist_am_Kaestchen_zu_erkennen()
    {
        var baustein = File.ReadAllText(
            Path.Combine("Bildschirme", "Components", "DocumentAreaPicker.razor"));

        Assert.Contains("Value ?? Suggestion", baustein, StringComparison.Ordinal);
        Assert.Contains("gewaehlt && Value is null", baustein, StringComparison.Ordinal);
        Assert.Contains("chip-hint", baustein, StringComparison.Ordinal);

        // Und kein gestricheltes Kaestchen: Das heisst in dieser Anwendung "antippen, um es
        // anzulegen", und hier wird nichts angelegt.
        Assert.DoesNotContain("chip-new", baustein, StringComparison.Ordinal);
        Assert.DoesNotContain("chip-read", baustein, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        database.Dispose();
        if (Directory.Exists(root)) { Directory.Delete(root, true); }
    }

    // ── Der Bereich einer Art ist ein Vorschlag ────────────────────────────

    /// <summary>
    /// Die Zahl der betroffenen Belege steht <em>vor</em> dem Knopf, der sie bewegt.
    /// </summary>
    /// <remarks>
    /// <para>Mitziehen fasst Eintrag und Datei jedes Belegs dieser Art an, auch der, die
    /// niemand im Sinn hatte. Eine Zahl, die erst in der Rückmeldung auftaucht, ist eine
    /// Auskunft über etwas, das schon geschehen ist — und damit keine Entscheidungshilfe.</para>
    /// <para>Gemessen wird die Reihenfolge im Quelltext, weil sie hier die Reihenfolge am
    /// Schirm ist: beides steht in derselben Zeilengruppe untereinander.</para>
    /// </remarks>
    [Fact]
    public void Die_Zahl_steht_vor_dem_Knopf()
    {
        var maske = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "DocumentTypes.razor"));

        var zahl = maske.IndexOf("Mitzaehlung(typ)", StringComparison.Ordinal);
        var knopf = maske.IndexOf(">Mitnehmen<", StringComparison.Ordinal);

        Assert.True(zahl >= 0, "Die Zahl der mitziehenden Belege steht nirgends.");
        Assert.True(knopf >= 0, "Den Knopf zum Mitnehmen gibt es nicht.");
        Assert.True(zahl < knopf, "Die Zahl steht hinter dem Knopf, der sie bewegt.");
    }

    /// <summary>
    /// Ein angetippter Bereich verschiebt nichts von selbst — er führt zur Frage.
    /// </summary>
    /// <remarks>
    /// Bis zum 02.01.2027 rief das Kästchen unmittelbar das Verschieben. Die Art bestimmte
    /// damals, wo ein Beleg liegt; seit sie es nur vorschlägt, darf ein geänderter Vorschlag
    /// keine Datei anfassen, ohne dass jemand es gesagt hat.
    /// </remarks>
    [Fact]
    public void Ein_angetippter_Bereich_fuehrt_zur_Frage()
    {
        var maske = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "DocumentTypes.razor"));

        Assert.Contains("PickAreaAsync(id, ziel, typ)", maske, StringComparison.Ordinal);
        Assert.DoesNotContain("@onclick=\"() => MoveAsync(id, ziel)\"", maske, StringComparison.Ordinal);
    }

    /// <summary>Beide Ausgänge stehen nebeneinander, und beide sind benannt.</summary>
    /// <remarks>
    /// Mitnehmen und Liegenlassen sind zwei gültige Ergebnisse, kein Ja und kein Abbruch.
    /// Stünde nur einer da, wäre der andere ein Weg, den niemand findet.
    /// </remarks>
    [Fact]
    public void Beide_Ausgaenge_stehen_am_Schirm()
    {
        var maske = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "DocumentTypes.razor"));

        Assert.Contains("MoveAsync(id, gewaehlt, true)", maske, StringComparison.Ordinal);
        Assert.Contains("MoveAsync(id, gewaehlt, false)", maske, StringComparison.Ordinal);
        Assert.Contains(">Liegen lassen<", maske, StringComparison.Ordinal);
    }

    /// <summary>Ohne Belege wird nicht gefragt — die Frage hätte nur eine Antwort.</summary>
    /// <remarks>
    /// Beide Knöpfe bewirkten dasselbe, und ein Knopf, der sicher nichts tut, ist schlimmer
    /// als keiner: Er lässt den, der ihn drückt, glauben, er habe etwas entschieden.
    /// </remarks>
    [Fact]
    public void Ohne_Belege_wird_nicht_gefragt()
    {
        var maske = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "DocumentTypes.razor"));

        var stelle = maske.IndexOf("private Task PickAreaAsync", StringComparison.Ordinal);
        Assert.True(stelle >= 0, "Den Weg über die Frage gibt es nicht.");

        var rumpf = maske[stelle..(stelle + 400)];
        Assert.Contains("typ.DocumentCount == 0", rumpf, StringComparison.Ordinal);
        Assert.Contains("MoveAsync(id, ziel, false)", rumpf, StringComparison.Ordinal);
    }

    /// <summary>Die Zahl steht in der Mehrzahl, wenn es mehrere sind.</summary>
    [Theory]
    [InlineData(1, "ein Beleg zieht mit")]
    [InlineData(2, "2 Belege ziehen mit")]
    [InlineData(17, "17 Belege ziehen mit")]
    public void Die_Mitzaehlung_spricht_richtig(int wie_viele, string erwartet)
        => Assert.Equal(erwartet, DocumentTypes.Mitzaehlung(new DocumentTypeUsageDto
        {
            Id = 4711,
            Name = "Musterart",
            Area = DocumentArea.Other,
            DocumentCount = wie_viele,
        }));
}
