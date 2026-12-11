using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Objektseite und <c>/konten?objekt=…</c> finden dieselben Buchungen.
/// </summary>
/// <remarks>
/// <para>Das ist die Zusicherung, auf der der Weg „alle ansehen“ steht. Die Objektseite zeigt
/// eine Probe und nennt die Gesamtzahl; wer darauf klickt, landet in der Buchungsliste. Wären
/// das zwei Herleitungen, liefen sie auseinander — und auffallen würde es an der selteneren:
/// „Alle zwölf ansehen“ führte auf neun, und niemand wüsste, welche drei fehlen.</para>
/// <para>Geprüft wird deshalb nicht, <em>ob</em> der Filter etwas findet, sondern dass er
/// <em>genau dasselbe</em> findet — Stück für Stück, über alle vier Quellen der Regel
/// hinweg.</para>
/// </remarks>
public sealed class PropertyBookingFilterTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 11);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly int objekt;
    private readonly int konto;

    public PropertyBookingFilterTests()
    {
        using var context = database.Context();

        var account = new Account
        {
            Name = "Musterbank Giro",
            ShortName = "Musterbank",
            BankName = "Musterbank",
            Kind = AccountKind.Checking,
            BalanceAsOf = new DateOnly(2026, 11, 11),
        };
        context.Accounts.Add(account);

        var property = new Property { Name = "Haus Musterweg 3", MarketValue = 420_000m };
        context.Properties.Add(property);
        context.SaveChanges();

        konto = account.Id;
        objekt = property.Id;
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ── Das Gerüst ─────────────────────────────────────────────────────────────────────

    private PropertyService Objekte()
    {
        var context = database.Context();

        return new PropertyService(
            context,
            new DocumentService(
                context,
                TestDatabase.PathService(root),
                new ObjectLabelService(context),
                clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            clock,
            new ParticipationService(context, TestDatabase.SignedIn(null)));
    }

    private TransactionService Buchungsliste() => new(database.Context(), clock);

    private void Vertrag(string name, string anbieter, string? nummer)
    {
        using var context = database.Context();

        context.Contracts.Add(new Contract
        {
            Name = name,
            Provider = anbieter,
            ContractNumber = nummer,
            PropertyId = objekt,
            Amount = 48m,
            PaymentInterval = PremiumInterval.Monthly,
        });

        context.SaveChanges();
    }

    private void Darlehen(string geldgeber, decimal rate)
    {
        using var context = database.Context();

        var darlehen = new Loan
        {
            Name = "Baudarlehen",
            Lender = geldgeber,
            RemainingDebt = 191_750m,
            InterestRatePercent = 1.9m,
            Installment = rate,
            NextPaymentDate = new DateOnly(2026, 12, 1),
        };

        context.Loans.Add(darlehen);
        context.SaveChanges();

        var haus = context.Properties.First(p => p.Id == objekt);
        haus.LoanId = darlehen.Id;
        context.SaveChanges();
    }

    private int Buchung(
        string empfaenger, decimal betrag, string? zweck = null, int tag = 27,
        int? fuerObjekt = null, int monat = 9)
    {
        using var context = database.Context();

        var buchung = new Transaction
        {
            BookingDate = new DateOnly(2026, monat, tag),
            Payee = empfaenger,
            Kind = TransactionKind.Expense,
            Amount = -betrag,
            AccountId = konto,
            Purpose = zweck,
            PropertyId = fuerObjekt,
            CreatedAt = new DateTime(2026, monat, tag, 7, 0, 0, DateTimeKind.Local),
        };

        context.Transactions.Add(buchung);
        context.SaveChanges();
        return buchung.Id;
    }

    /// <summary>Alle vier Quellen der Regel auf einmal, dazu Buchungen, die zu nichts gehören.</summary>
    private void EinHausMitAllem()
    {
        Vertrag("Abfall", "Landkreis Musterkreis", "4471902");
        Vertrag("Strom", "Musterstrom", null);
        Vertrag("Internet", "Musterfunk", null);
        Vertrag("Fernsehen", "Musterfunk", null);
        Darlehen("Musterbank", 1_480.50m);

        Buchung("LANDRATSAMT", 61.80m, "Abfallgebuehren 4471902 Jahr 2026", tag: 1);
        Buchung("Musterstrom Vertrieb GmbH", 87.40m, "Abschlag Oktober", tag: 2);
        Buchung("Musterbank eG Filiale Musterstadt", 1_480.50m, "Rate", tag: 3);
        Buchung("Irgendwer", 23.47m, "Abo", tag: 4);
        Buchung("Einlage", 5_000m, "Eigenkapital", tag: 5, fuerObjekt: objekt);

        // Zwei Verträge desselben Anbieters binden nichts — die Buchung muss auf beiden
        // Wegen gleichermassen fehlen, sonst zeigte einer von ihnen eine falsche Zeile.
        Buchung("Musterfunk GmbH", 43.25m, "Rechnung Oktober", tag: 6);
    }

    private async Task<int[]> AmObjektAsync()
        => [.. (await Objekte().GetAsync(objekt))!.Bookings.Select(b => b.TransactionId)];

    private async Task<int[]> InDerListeAsync()
        => [.. (await Buchungsliste().GetPageAsync(search: null, propertyId: objekt)).Items.Select(t => t.Id)];

    // ── Die Zusicherung ────────────────────────────────────────────────────────────────

    /// <summary>Beide Wege finden dieselben Buchungen, in derselben Reihenfolge.</summary>
    [Fact]
    public async Task Beide_Wege_finden_dieselben_Buchungen()
    {
        EinHausMitAllem();

        var amObjekt = await AmObjektAsync();
        var inDerListe = await InDerListeAsync();

        Assert.NotEmpty(amObjekt);
        Assert.Equal(amObjekt, inDerListe);
    }

    /// <summary>
    /// Was zu nichts gehört, fehlt auf beiden Wegen.
    /// </summary>
    /// <remarks>
    /// Ein Filter, der zu viel durchlässt, fiele nicht auf: Die Liste wäre länger als die
    /// Zahl im Link verspricht, und eine Buchung mehr sieht nach einer Buchung mehr aus,
    /// nicht nach einem Fehler.
    /// </remarks>
    [Fact]
    public async Task Fremde_Buchungen_fehlen_auf_beiden_Wegen()
    {
        EinHausMitAllem();

        var inDerListe = await InDerListeAsync();
        var fremd = (await Buchungsliste().GetPageAsync(search: "Irgendwer")).Items.Single().Id;
        var mehrdeutig = (await Buchungsliste().GetPageAsync(search: "Musterfunk")).Items.Single().Id;

        Assert.DoesNotContain(fremd, inDerListe);
        Assert.DoesNotContain(mehrdeutig, inDerListe);
        Assert.DoesNotContain(fremd, await AmObjektAsync());
        Assert.DoesNotContain(mehrdeutig, await AmObjektAsync());
    }

    /// <summary>Ohne Objektfilter bleibt die Liste, was sie war.</summary>
    [Fact]
    public async Task Ohne_Objekt_filtert_nichts()
    {
        EinHausMitAllem();

        var alle = await Buchungsliste().GetPageAsync(search: null);

        Assert.Equal(6, alle.Items.Count);
        Assert.Null(alle.PropertyName);
    }

    /// <summary>Der Filter trägt den Namen des Objekts bei sich.</summary>
    /// <remarks>
    /// Ohne ihn stünde in der Maske „Objekt 7“, und das ist für einen Leser kein Filter. Er
    /// kommt mit derselben Antwort wie die Liste — zwei Abrufe könnten auseinanderlaufen, und
    /// der Chip zeigte dann den Namen eines Objekts, nach dem gar nicht gefiltert wurde.
    /// </remarks>
    [Fact]
    public async Task Der_Filter_nennt_das_Objekt_beim_Namen()
    {
        EinHausMitAllem();

        var seite = await Buchungsliste().GetPageAsync(search: null, propertyId: objekt);

        Assert.Equal("Haus Musterweg 3", seite.PropertyName);
    }

    /// <summary>Ein Objekt, das es nicht gibt, zeigt nichts — und wirft nicht.</summary>
    /// <remarks>
    /// Der Wert kommt aus einer Adresszeile: aus einem Lesezeichen, einem Tippfehler, einem
    /// Objekt, das gelöscht wurde. Eine leere Liste ist die richtige Antwort; eine Ausnahme
    /// beim Rendern setzte die ganze Seite auf „Es ist ein Fehler aufgetreten“.
    /// </remarks>
    [Fact]
    public async Task Ein_Objekt_das_es_nicht_gibt_zeigt_nichts()
    {
        EinHausMitAllem();

        var seite = await Buchungsliste().GetPageAsync(search: null, propertyId: objekt + 9999);

        Assert.Empty(seite.Items);
        Assert.Null(seite.PropertyName);
    }

    /// <summary>Der Objektfilter steht neben den anderen, nicht über ihnen.</summary>
    /// <remarks>
    /// Wer im gefilterten Ausschnitt noch sucht, erwartet den Schnitt aus beidem. Ein Filter,
    /// der die anderen aushebelt, zeigte mehr an, als man verlangt hat.
    /// </remarks>
    [Fact]
    public async Task Der_Objektfilter_vertraegt_sich_mit_der_Suche()
    {
        EinHausMitAllem();

        var seite = await Buchungsliste()
            .GetPageAsync(search: "LANDRATSAMT", propertyId: objekt);

        var zeile = Assert.Single(seite.Items);
        Assert.Equal("LANDRATSAMT", zeile.Payee);
    }

    // ── Die Probe und das Ganze ────────────────────────────────────────────────────────

    /// <summary>
    /// Die Objektseite zählt alle, trägt aber nur die neuesten — und die Liste zeigt alle.
    /// </summary>
    /// <remarks>
    /// <para>Die Zahl im Link muss die volle sein und nicht die Länge der mitgelieferten
    /// Liste. Stünde dort deren Länge, hiesse der Link „alle vierzig ansehen“ und führte auf
    /// fünfundvierzig — und niemand erführe je, dass es mehr gibt.</para>
    /// <para>Fünfundvierzig und nicht zwölf: Unterhalb der Obergrenze des Servers sind beide
    /// Zahlen ohnehin gleich, und der Test ginge auch dann durch, wenn jemand die
    /// Gesamtzahl aus der Länge der Liste erzeugte. Erst oberhalb trennen sie sich.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Gesamtzahl_zaehlt_ueber_die_Obergrenze_hinaus()
    {
        Vertrag("Strom", "Musterstrom", null);

        for (var i = 0; i < 45; i++)
        {
            Buchung("Musterstrom Vertrieb GmbH", 87.40m, "Abschlag",
                tag: (i % 28) + 1, monat: (i / 28) + 8);
        }

        var seite = (await Objekte().GetAsync(objekt))!;

        Assert.Equal(45, seite.BookingTotal);
        Assert.Equal(40, seite.Bookings.Count);
        Assert.Equal(45, (await InDerListeAsync()).Length);
    }

    /// <summary>Die Probe ist die neueste, nicht irgendeine.</summary>
    /// <remarks>
    /// Vier von fünfundvierzig Zeilen sind nur dann eine Aussage, wenn es die jüngsten sind.
    /// Eine beliebige Auswahl sähe genauso aus und wäre wertlos.
    /// </remarks>
    [Fact]
    public async Task Die_Probe_ist_die_neueste()
    {
        Vertrag("Strom", "Musterstrom", null);

        var alt = Buchung("Musterstrom Vertrieb GmbH", 87.40m, "alt", tag: 2, monat: 3);
        var neu = Buchung("Musterstrom Vertrieb GmbH", 87.40m, "neu", tag: 2, monat: 10);

        var zeilen = (await Objekte().GetAsync(objekt))!.Bookings;

        Assert.Equal(neu, zeilen[0].TransactionId);
        Assert.Equal(alt, zeilen[^1].TransactionId);
    }
}
