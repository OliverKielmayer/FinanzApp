using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Bestellnummer verbindet Beleg und Buchung.
/// </summary>
/// <remarks>
/// <para>Ein Versandhändler schreibt dieselbe Bestellnummer auf die Rechnung und in den
/// Verwendungszweck der Lastschrift. Das ist ein Beweis: Beträge und Daten treffen sich
/// zufällig, eine siebzehnstellige Nummer nicht.</para>
/// <para>Gefunden hat die Anwendung das bisher nicht. Im echten Bestand stehen Dutzende
/// solcher Buchungen, dazu Rechnungen — und nicht eine einzige Zuordnung, obwohl die Nummer
/// in beidem steht. <see cref="PaymentMatching"/> sucht Kennungen im Verwendungszweck, aber
/// erst, nachdem der Betrag auf den Cent stimmt; für einen abgelegten Beleg ohne Forderung
/// greift es nie.</para>
/// <para>Geprüft wird der Dienst und nicht die Regex allein: Was hier schiefgehen kann, ist
/// nicht das Finden einer Nummer, sondern dass sie niemand sucht, dass eine mehrdeutige
/// trotzdem zuschlägt, oder dass sie eine gelernte Regel verdrängt, wo sie gar nicht
/// greift.</para>
/// </remarks>
public sealed class BestellnummerTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 28);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Erfundene Bestellnummern in der Form eines Versandhändlers.</summary>
    private const string NummerA = "111-2222222-3333333";
    private const string NummerB = "444-5555555-6666666";

    private DocumentService Documents(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private ScanInboxService Eingang(FinanzAppDbContext context)
        => new(context, Documents(context), clock);

    /// <summary>Eine Buchung mit Verwendungszweck.</summary>
    private int Buchung(string zweck, string empfaenger = "Musterhaendler")
    {
        using var context = database.Context();
        var konto = context.Accounts.FirstOrDefault();
        if (konto is null)
        {
            konto = new Account { Name = "Musterbank Giro", ShortName = "Musterbank", BankName = "Musterbank" };
            context.Accounts.Add(konto);
            context.SaveChanges();
        }

        var buchung = new Transaction
        {
            Payee = empfaenger,
            Purpose = zweck,
            Amount = -123.45m,
            BookingDate = new DateOnly(2026, 12, 7),
            AccountId = konto.Id,
        };

        context.Transactions.Add(buchung);
        context.SaveChanges();
        return buchung.Id;
    }

    /// <summary>Legt einen Beleg mit Text ab und meldet ihn im Eingang an.</summary>
    private async Task<(int Eingang, int Dokument)> Einliefern(
        string? belegtext = null, string? absender = null)
    {
        int dokumentId;
        using (var context = database.Context())
        {
            var pfad = Path.Combine(root, "Sonstiges", "rechnung.pdf");
            Directory.CreateDirectory(Path.GetDirectoryName(pfad)!);
            await File.WriteAllTextAsync(pfad, "Beleg", Encoding.UTF8);

            var dokument = new Document
            {
                Title = "rechnung",
                RelativePath = "Sonstiges/rechnung.pdf",
                FileName = "rechnung.pdf",
                Extension = ".pdf",
                DocumentDate = new DateOnly(2026, 12, 28),
                ContentText = belegtext,
            };

            context.Documents.Add(dokument);
            context.SaveChanges();
            dokumentId = dokument.Id;
        }

        using var ctx = database.Context();
        var eingang = await Eingang(ctx).AddAsync(dokumentId, absender, targetName: null, pageCount: 1, recognised: false);
        return (eingang, dokumentId);
    }

    private async Task<ScanInboxItemDto> Zeile(int eingangId)
    {
        using var context = database.Context();
        var liste = await Eingang(context).GetAsync();
        return liste.Items.Single(i => i.Id == eingangId);
    }

    // ── Die Erkennung ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void Eine_Bestellnummer_wird_im_Text_gefunden()
    {
        var treffer = OrderNumberMatching.In($"Bestellnummer {NummerA} vom 7. Dezember");
        Assert.Equal([NummerA], treffer);
    }

    /// <summary>
    /// Mitten in einer längeren Ziffernfolge steht keine Bestellnummer.
    /// </summary>
    /// <remarks>
    /// Ohne Wortgrenzen fände das Muster seinen Teil auch in einer Kontonummer, und ein
    /// Verwendungszweck trüge plötzlich eine Bestellung in sich, von der niemand etwas weiß.
    /// </remarks>
    [Fact]
    public void Ein_Teil_einer_laengeren_Ziffernfolge_zaehlt_nicht()
    {
        Assert.Empty(OrderNumberMatching.In($"9{NummerA}"));
        Assert.Empty(OrderNumberMatching.In($"{NummerA}9"));
    }

    [Fact]
    public void Dieselbe_Nummer_zweimal_ist_ein_Treffer()
    {
        var treffer = OrderNumberMatching.In($"{NummerA} ... Fußzeile: {NummerA}");
        Assert.Single(treffer);
    }

    [Fact]
    public void Ohne_gemeinsame_Nummer_gibt_es_keine()
    {
        Assert.Null(OrderNumberMatching.Gemeinsame($"Beleg {NummerA}", $"Zweck {NummerB}"));
        Assert.Equal(NummerA,
            OrderNumberMatching.Gemeinsame($"Beleg {NummerA}", $"Zweck {NummerA} AMZN"));
    }

    // ── Der Vorschlag im Eingang ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Beleg_und_Buchung_mit_derselben_Nummer_werden_vorgeschlagen()
    {
        var buchung = Buchung($"{NummerA} Mktp DE XYZ");
        var (eingang, _) = await Einliefern($"Rechnung\nBestellnummer {NummerA}\nGesamt 123,45");

        var zeile = await Zeile(eingang);

        Assert.NotNull(zeile.SuggestedTarget);
        Assert.Equal(LinkTargetType.Transaction, zeile.SuggestedTarget!.TargetType);
        Assert.Equal(buchung, zeile.SuggestedTarget.TargetId);
        Assert.Equal(NummerA, zeile.SuggestedTarget.OrderNumber);
        Assert.Null(zeile.SuggestedTarget.LearnedOn);
    }

    [Fact]
    public async Task Ohne_passende_Buchung_bleibt_der_Vorschlag_aus()
    {
        Buchung($"{NummerB} Mktp DE XYZ");
        var (eingang, _) = await Einliefern($"Rechnung\nBestellnummer {NummerA}");

        Assert.Null((await Zeile(eingang)).SuggestedTarget);
    }

    /// <summary>
    /// Tragen zwei Buchungen dieselbe Nummer, entscheidet ein Mensch.
    /// </summary>
    /// <remarks>
    /// Zu einer Bestellung gehören oft eine Belastung und eine Gutschrift. Die falsche von
    /// beiden vorzuschlagen wäre schlimmer als gar nichts: Ein bestätigter Vorschlag sieht
    /// hinterher aus wie eine geprüfte Zuordnung.
    /// </remarks>
    [Fact]
    public async Task Bei_zwei_Buchungen_mit_derselben_Nummer_schweigt_der_Vorschlag()
    {
        Buchung($"{NummerA} Belastung");
        Buchung($"{NummerA} Gutschrift");
        var (eingang, _) = await Einliefern($"Bestellnummer {NummerA}");

        Assert.Null((await Zeile(eingang)).SuggestedTarget);
    }

    /// <summary>
    /// Der Beweis schlägt die Vermutung.
    /// </summary>
    /// <remarks>
    /// Stünde die gelernte Absenderregel vorn, führe der Beleg zu dem Objekt, wohin Post
    /// dieses Absenders zuletzt ging — und die Nummer, die genau <em>diese</em> Buchung
    /// benennt, bliebe ungenutzt daneben liegen.
    /// </remarks>
    [Fact]
    public async Task Die_Nummer_geht_der_gelernten_Regel_vor()
    {
        var haus = Haus();
        Regel("Musterhaendler", LinkTargetType.Property, haus);
        var buchung = Buchung($"{NummerA} Mktp DE XYZ");
        var (eingang, _) = await Einliefern($"Bestellnummer {NummerA}", absender: "Musterhaendler");

        var zeile = await Zeile(eingang);

        Assert.Equal(LinkTargetType.Transaction, zeile.SuggestedTarget!.TargetType);
        Assert.Equal(buchung, zeile.SuggestedTarget.TargetId);
    }

    /// <summary>Ohne Nummer greift die gelernte Regel weiter.</summary>
    [Fact]
    public async Task Ohne_Nummer_bleibt_die_gelernte_Regel()
    {
        var haus = Haus();
        Regel("Musterhaendler", LinkTargetType.Property, haus);
        var (eingang, _) = await Einliefern("Rechnung ohne Nummer", absender: "Musterhaendler");

        var zeile = await Zeile(eingang);

        Assert.Equal(LinkTargetType.Property, zeile.SuggestedTarget!.TargetType);
        Assert.NotNull(zeile.SuggestedTarget.LearnedOn);
        Assert.Null(zeile.SuggestedTarget.OrderNumber);
    }

    /// <summary>Wo schon etwas hängt, steht keine Vermutung — auch keine bewiesene.</summary>
    /// <remarks>
    /// Der Schirm zeigt die bestehende Verknüpfung ohnehin an. Ein Vorschlag daneben wäre
    /// eine zweite Angabe über dasselbe, und welche gilt, stünde nirgends.
    /// </remarks>
    [Fact]
    public async Task Neben_einer_bestehenden_Verknuepfung_schweigt_auch_die_Nummer()
    {
        Buchung($"{NummerA} Mktp DE XYZ");
        var haus = Haus();
        var (eingang, dokument) = await Einliefern($"Bestellnummer {NummerA}");

        using (var context = database.Context())
        {
            await Documents(context).LinkAsync(
                dokument, LinkTargetType.Property, haus, CancellationToken.None);
        }

        Assert.Null((await Zeile(eingang)).SuggestedTarget);
    }

    /// <summary>Der Schirm nennt die Nummer, auf der sein Vorschlag beruht.</summary>
    /// <remarks>
    /// Ein Vorschlag ohne Begründung zwingt zum Nachsehen, und dann hat er nichts gespart.
    /// Eine Textprüfung: Was hier schiefgehen kann, ist das Vergessen des Satzes.
    /// </remarks>
    [Fact]
    public void Der_Schirm_begruendet_den_Vorschlag_mit_der_Nummer()
    {
        var schirm = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Pages", "ScanTriage.razor"));

        Assert.Contains("OrderNumber", schirm, StringComparison.Ordinal);
        Assert.Contains("Bestellnummer", schirm, StringComparison.Ordinal);
    }

    // ── Helfer ─────────────────────────────────────────────────────────────────────────────

    private int Haus(string name = "Haus Musterweg 3")
    {
        using var context = database.Context();
        var haus = new Property { Name = name };
        context.Properties.Add(haus);
        context.SaveChanges();
        return haus.Id;
    }

    private void Regel(string absender, LinkTargetType art, int ziel)
    {
        using var context = database.Context();
        context.FilingRules.Add(new FilingRule
        {
            SenderPattern = absender,
            TargetType = art,
            TargetId = ziel,
            LearnedAt = new DateTime(2026, 11, 6, 0, 0, 0, DateTimeKind.Utc),
        });
        context.SaveChanges();
    }

    public void Dispose()
    {
        database.Dispose();
        if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
    }
}
