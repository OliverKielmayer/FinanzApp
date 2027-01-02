using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Das Vorablesen im Posteingang — bevor jemand den Beleg aufschlägt.
/// </summary>
/// <remarks>
/// <para><b>Warum es das gibt.</b> Die Erkennung bestand aus einer Handvoll von Hand
/// geschriebener Leseregeln. Der Haushalt führt ein Vielfaches an Arten, und die deutliche
/// Mehrheit der abgelegten Belege trägt eine, die keine Regel je vorschlagen könnte — sie
/// fielen alle in die Auffangregel „Rechnung“. Eine Kündigungsbestätigung stand deshalb als
/// Rechnung da, und das war kein Einzelfall, sondern der Regelfall.</para>
/// <para><b>Was sich dadurch ändert und was nicht.</b> Der Vorschlag kommt jetzt aus der
/// Lesung. Abgelegt wird nach wie vor nichts ohne einen Menschen, und gelernt wird daraus
/// nichts: Wer aus einer Vermutung eine Regel macht, befestigt den ersten Irrtum.</para>
/// </remarks>
public sealed class PosteingangVorablesenTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2027, 1, 1);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    // ── Was das Modell sagt ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein gelesenes Wort, das eine geführte Art genau trifft, steht an der Zeile.
    /// </summary>
    [Fact]
    public async Task Eine_getroffene_Art_steht_an_der_Eingangszeile()
    {
        using var context = database.Context();
        Art(context, "Kündigung", DocumentArea.Insurance);
        var eingang = Wartend(context);

        Assert.Equal("Kündigung", await Dienst(context, "Kündigung").VorablesenAsync(eingang));

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        Assert.Equal("Kündigung", zeile.ReadType);
        Assert.NotNull(zeile.ReadAt);
    }

    /// <summary>
    /// Ein Wort, das auf keine geführte Art zeigt, wird verworfen.
    /// </summary>
    /// <remarks>
    /// Es als Vorschlag stehen zu lassen hieße, einen Namen anzubieten, den kein Kästchen
    /// trägt — eine Auskunft zum Abtippen und kein Vorschlag.
    /// </remarks>
    [Fact]
    public async Task Ein_Wort_ohne_gefuehrte_Art_wird_verworfen()
    {
        using var context = database.Context();
        Art(context, "Kündigung", DocumentArea.Insurance);
        var eingang = Wartend(context);

        Assert.Null(await Dienst(context, "Kündigungsbestätigung").VorablesenAsync(eingang));
        Assert.Null(context.ScanInbox.Single(x => x.Id == eingang).ReadType);
    }

    /// <summary>
    /// Auch ohne Befund gilt der Beleg als angesehen.
    /// </summary>
    /// <remarks>
    /// <b>Die Prüfung gegen den endlosen Leser.</b> Ohne gesetzten Zeitpunkt nähme sich der
    /// Dienst in jeder Runde dieselben Belege wieder vor, bei denen er nichts zu sagen hat —
    /// und jeder davon belegt das Modell für eine Minute, in der ein anderer Beleg an der
    /// Reihe gewesen wäre. Der Stapel käme nie durch.
    /// </remarks>
    [Fact]
    public async Task Auch_ohne_Befund_gilt_der_Beleg_als_angesehen()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        await Dienst(context, kind: null).VorablesenAsync(eingang);

        Assert.Equal(clock.Now, context.ScanInbox.Single(x => x.Id == eingang).ReadAt);
    }

    /// <summary>
    /// Ein Fehlschlag des Modells hält den Dienst nicht an.
    /// </summary>
    /// <remarks>
    /// Das Modell läuft als fremder Dienst auf einem anderen Rechner. Flöge der Fehler hier
    /// hinaus, stünde der Hintergrunddienst bei der ersten Störung still — und alles, was
    /// danach hereinkommt, bliebe ungelesen liegen, ohne dass es jemand merkt.
    /// </remarks>
    [Fact]
    public async Task Ein_Fehlschlag_des_Modells_haelt_den_Dienst_nicht_an()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        Assert.Null(await Dienst(context, new LauterLeser()).VorablesenAsync(eingang));
        Assert.NotNull(context.ScanInbox.Single(x => x.Id == eingang).ReadAt);
    }

    // ── Der Absender ───────────────────────────────────────────────────────────────────────

    /// <summary>Wo kein Absender steht, trägt die Lesung ihren ein.</summary>
    [Fact]
    public async Task Ein_leerer_Absender_wird_gefuellt()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        Assert.Equal(
            "Musterversicherung AG", context.ScanInbox.Single(x => x.Id == eingang).Sender);
    }

    /// <summary>
    /// Ein vorhandener Absender bleibt stehen.
    /// </summary>
    /// <remarks>
    /// Der stammt aus den Leseregeln und damit von einer Zeile des Blattes. Ihn durch eine
    /// Vermutung zu ersetzen hieße, eine Tatsache gegen eine Annahme zu tauschen — und aus
    /// dem Absender wird später eine Ablageregel gelernt.
    /// </remarks>
    [Fact]
    public async Task Ein_vorhandener_Absender_bleibt_stehen()
    {
        using var context = database.Context();
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.Sender = "Musterwerke";
        context.SaveChanges();

        await Dienst(context, kind: null, sender: "Musterversicherung AG")
            .VorablesenAsync(eingang);

        Assert.Equal("Musterwerke", context.ScanInbox.Single(x => x.Id == eingang).Sender);
    }

    /// <summary>Ein abgelegter Beleg wird nicht mehr angefasst.</summary>
    [Fact]
    public async Task Ein_abgelegter_Beleg_wird_nicht_gelesen()
    {
        using var context = database.Context();
        Art(context, "Kündigung", DocumentArea.Insurance);
        var eingang = Wartend(context);

        var zeile = context.ScanInbox.Single(x => x.Id == eingang);
        zeile.FiledAt = clock.Now;
        context.SaveChanges();

        Assert.Null(await Dienst(context, "Kündigung").VorablesenAsync(eingang));
        Assert.Null(context.ScanInbox.Single(x => x.Id == eingang).ReadAt);
    }

    // ── Wer den Namen sagt ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Gegen die Auffangregel gewinnt die Lesung.
    /// </summary>
    /// <remarks>
    /// <b>Der Fall, um den es geht.</b> Die Auffangregel greift per Bauart genau dann, wenn
    /// nichts Genaueres passte — sie sagt nicht „das ist eine Rechnung“, sondern „ich weiß
    /// es nicht“. Eine Kündigungsbestätigung stand deshalb als Rechnung da, obwohl das Wort
    /// Kündigung im Dateinamen stand.
    /// </remarks>
    [Fact]
    public async Task Gegen_die_Auffangregel_gewinnt_die_Lesung()
    {
        using var context = database.Context();
        Art(context, "Kündigung", DocumentArea.Insurance);
        Art(context, "Rechnung", DocumentArea.Other);

        var eingang = Wartend(context, "Rechnungsnummer 4711, zahlbar bis, MwSt, Gesamtbetrag");
        await Dienst(context, "Kündigung").VorablesenAsync(eingang);

        var zeile = Zeile(context, eingang);
        Assert.Equal("Kündigung", zeile.SuggestedType);
        Assert.Equal(DocumentArea.Insurance, Bereich(context, zeile));
        Assert.True(zeile.SuggestedByReading);
    }

    /// <summary>
    /// Wo eine eigene Regel spricht, steht keine Lesung an der Zeile.
    /// </summary>
    /// <remarks>
    /// Die Herkunft gehört zu dem Namen, der gewonnen hat. Würde sie nur sagen, dass überhaupt
    /// gelesen wurde, stünde „gelesen“ neben einem Namen, den die Regel beigesteuert hat — und
    /// die Zeile spräche die Unwahrheit über sich selbst.
    /// </remarks>
    [Fact]
    public async Task Die_Herkunft_gehoert_zum_Namen_der_gewonnen_hat()
    {
        using var context = database.Context();
        Art(context, "Gehaltsabrechnung", DocumentArea.Work);
        Art(context, "Kündigung", DocumentArea.Insurance);

        var eingang = Wartend(context, "Entgeltabrechnung: Lohnsteuer, Sozialversicherung");
        await Dienst(context, "Kündigung").VorablesenAsync(eingang);

        Assert.False(Zeile(context, eingang).SuggestedByReading);
    }

    /// <summary>Ohne Lesung keine Herkunft.</summary>
    [Fact]
    public void Ohne_Lesung_steht_keine_Herkunft_da()
    {
        using var context = database.Context();
        Art(context, "Rechnung", DocumentArea.Other);

        var eingang = Wartend(context, "Rechnungsnummer 4711, zahlbar bis, MwSt, Gesamtbetrag");

        Assert.False(Zeile(context, eingang).SuggestedByReading);
    }

    /// <summary>
    /// Gegen eine eigene Leseregel gewinnt die Lesung nicht.
    /// </summary>
    /// <remarks>
    /// Jede der eigenen Regeln ist an echten Blättern geeicht, und ihre Wörter stehen auf dem
    /// Blatt. Das Modell ist ein Ratender mit guter Trefferquote — wo eine geprüfte Regel
    /// spricht, tritt es zurück.
    /// </remarks>
    [Fact]
    public async Task Gegen_eine_eigene_Leseregel_gewinnt_die_Lesung_nicht()
    {
        using var context = database.Context();
        Art(context, "Gehaltsabrechnung", DocumentArea.Work);
        Art(context, "Kündigung", DocumentArea.Insurance);

        var eingang = Wartend(context, "Entgeltabrechnung: Lohnsteuer, Sozialversicherung");
        await Dienst(context, "Kündigung").VorablesenAsync(eingang);

        Assert.Equal("Gehaltsabrechnung", Zeile(context, eingang).SuggestedType);
    }

    /// <summary>
    /// Ohne Lesung und ohne eigene Regel bleibt die Auffangregel stehen.
    /// </summary>
    /// <remarks>
    /// Sie ist schwach, aber sie ist das Einzige, was da ist. Sie wegzunehmen hieße, beim
    /// ungelesenen Beleg ein leeres Feld zu zeigen, wo vorher wenigstens etwas stand.
    /// </remarks>
    [Fact]
    public void Ohne_Lesung_bleibt_die_Auffangregel_stehen()
    {
        using var context = database.Context();
        Art(context, "Rechnung", DocumentArea.Other);

        var eingang = Wartend(context, "Rechnungsnummer 4711, zahlbar bis, MwSt, Gesamtbetrag");

        Assert.Equal("Rechnung", Zeile(context, eingang).SuggestedType);
    }

    // ── Gerüst ─────────────────────────────────────────────────────────────────────────────

    private static int Art(FinanzAppDbContext context, string name, DocumentArea bereich)
    {
        var typ = new DocumentType { Name = name, Area = bereich };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();
        return typ.Id;
    }

    /// <summary>Die Eingangszeile, wie sie der Posteingang zeigt.</summary>
    private ScanInboxItemDto Zeile(FinanzAppDbContext context, int eingangId)
        => new ScanInboxService(
                context,
                new DocumentService(
                    context, TestDatabase.PathService(root), new ObjectLabelService(context),
                    clock, new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
                clock)
            .GetAsync().GetAwaiter().GetResult()
            .Items.Single(x => x.Id == eingangId);

    /// <summary>Der Bereich, in den die vorgeschlagene Art führt — wo sie einen nennt.</summary>
    private static DocumentArea? Bereich(FinanzAppDbContext context, ScanInboxItemDto zeile)
        => context.DocumentTypes.Single(t => t.Id == zeile.SuggestedTypeId!.Value).Area;

    private int Wartend(FinanzAppDbContext context, string? text = null)
    {
        var absolut = Path.Combine(root, "Sonstiges", "Scannen0042.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(absolut)!);
        File.WriteAllText(absolut, "Beleg");

        var dokument = new Document
        {
            Title = "Scannen0042",
            RelativePath = "Sonstiges/Scannen0042.pdf",
            FileName = "Scannen0042.pdf",
            Extension = ".pdf",
            Area = DocumentArea.Other,
            ContentText = text ?? "Hiermit bestaetigen wir die Kuendigung.",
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

    private InboxReadService Dienst(
        FinanzAppDbContext context, string? kind, string? sender = null)
        => Dienst(context, new FesterLeser(kind, sender));

    private InboxReadService Dienst(FinanzAppDbContext context, IDocumentReader leser)
        => new(
            context,
            new DocumentReadingService(
                context,
                new DocumentService(
                    context, TestDatabase.PathService(root), new ObjectLabelService(context),
                    clock, new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
                new FesteWahl(leser),
                new StummerDatumsleser(),
                clock),
            clock,
            NullLogger<InboxReadService>.Instance);

    /// <summary>Immer derselbe Leser — die Weiche prüft <see cref="LeserwahlTests"/>.</summary>
    private sealed class FesteWahl(IDocumentReader leser) : IDocumentReaderChoice
    {
        public IDocumentReader For(string? text) => leser;
    }

    /// <summary>
    /// Setzt kein Datum.
    /// </summary>
    /// <remarks>
    /// Der Datumsleser hängt am selben Dienst, hat mit dem Vorablesen aber nichts zu tun.
    /// Spräche er mit, trifft ein Test über die Art nebenbei eine Aussage über das Datum.
    /// </remarks>
    private sealed class StummerDatumsleser : ILocalDateReader
    {
        public bool CanRead(string? text) => false;

        public Task<DateOnly?> DatumAsync(string? text, CancellationToken ct = default)
            => Task.FromResult<DateOnly?>(null);
    }

    /// <summary>Antwortet immer dasselbe — was ein Modell antwortet, prüft kein Test.</summary>
    private sealed class FesterLeser(string? kind, string? sender) : IDocumentReader
    {
        public bool Available => true;

        public string ModelName => "prüfmodell";

        public bool Local => true;

        public Task<DocumentFacts?> ReadAsync(
            byte[] inhalt, string medientyp, string? text = null,
            IReadOnlyList<string>? arten = null, CancellationToken ct = default)
            => Task.FromResult<DocumentFacts?>(
                new DocumentFacts
                {
                    Text = text ?? string.Empty,
                    Kind = kind,
                    Sender = sender,
                    Model = "prüfmodell",
                });
    }

    /// <summary>Ein Leser, der hinausfliegt — der fremde Dienst auf dem anderen Rechner.</summary>
    private sealed class LauterLeser : IDocumentReader
    {
        public bool Available => true;

        public string ModelName => "prüfmodell";

        public bool Local => true;

        public Task<DocumentFacts?> ReadAsync(
            byte[] inhalt, string medientyp, string? text = null,
            IReadOnlyList<string>? arten = null, CancellationToken ct = default)
            => throw new HttpRequestException("Das Modell antwortet nicht.");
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
