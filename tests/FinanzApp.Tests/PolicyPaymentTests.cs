using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Beitragszahlungen am Vertrag — v5-Handoff, Abschnitt 19.2.
/// </summary>
/// <remarks>
/// <para>Zugeordnet wird <b>ausschließlich über die Vertragsnummer</b>. Vorher lief die Suche
/// über den Namen des Anbieters, und bei vier Verträgen desselben Hauses hing damit jede
/// Beitragsbuchung an jedem Vertrag: eine Buchung über 212 € stand unter einem Vertrag, der
/// 42 € im Monat kostet.</para>
/// <para>Der erste Test hier ist der, der das verhindert.</para>
/// </remarks>
public sealed class PolicyPaymentTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 8, 30);

    private readonly int konto;

    public PolicyPaymentTests()
    {
        using var context = database.Context();

        var giro = new Account
        {
            Name = "Raiffeisen Giro", ShortName = "Raiffeisen", BankName = "Musterbank",
            Kind = AccountKind.Checking, BalanceAsOf = new DateOnly(2026, 1, 1),
        };

        context.Accounts.Add(giro);
        context.SaveChanges();

        konto = giro.Id;
    }

    private PolicyService Service()
    {
        var context = database.Context();

        return new PolicyService(
            context,
            new DocumentService(
                context,
                TestDatabase.PathService(Path.Combine(Path.GetTempPath(), "finanzapp-tests", "policy")),
                new ObjectLabelService(context),
                clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            clock);
    }

    private int Policy(string name, string anbieter, string? nummer, decimal beitrag)
    {
        using var context = database.Context();
        var vertrag = new Policy
        {
            Name = name,
            Provider = anbieter,
            Kind = PolicyKind.CapitalLife,
            IsCapitalForming = true,
            PolicyNumber = nummer,
            Premium = beitrag,
            PremiumInterval = PremiumInterval.Monthly,
        };

        context.Policies.Add(vertrag);
        context.SaveChanges();
        return vertrag.Id;
    }

    private void Booking(
        string empfaenger, decimal betrag, string? zweck = null, string? text = null,
        DateOnly? am = null)
    {
        using var context = database.Context();
        var tag = am ?? new DateOnly(2026, 8, 18);
        context.Transactions.Add(new Transaction
        {
            BookingDate = tag,
            Payee = empfaenger,
            Kind = TransactionKind.Expense,
            Amount = -betrag,
            AccountId = konto,
            Purpose = zweck,
            BookingText = text,
            CreatedAt = tag.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local),
        });

        context.SaveChanges();
    }

    // ── Die Regel ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Anbietername ordnet nichts zu.
    /// </summary>
    /// <remarks>
    /// Zwei Verträge desselben Hauses, zwei Buchungen mit je ihrer Nummer: jede gehört zu genau
    /// einem Vertrag. Über den Namen gehörten beide zu beiden.
    /// </remarks>
    [Fact]
    public async Task Zugeordnet_wird_ueber_die_Nummer_nicht_ueber_den_Namen()
    {
        var eins = Policy("Kapital-LV", "Musterleben", "10020030-01", 212m);
        var zwei = Policy("Risikoleben", "Musterleben", "10020030-02", 42m);

        Booking("Musterleben Beitrag", 212m, "BEITRAG 08/2026 VERTRAG 10020030-01");
        Booking("Musterleben Beitrag", 42m, "BEITRAG 08/2026 VERTRAG 10020030-02");

        var ersterVertrag = await Service().GetAsync(eins);
        var zweiterVertrag = await Service().GetAsync(zwei);

        var a = Assert.Single(ersterVertrag!.Payments);
        var b = Assert.Single(zweiterVertrag!.Payments);

        Assert.Equal(212m, a.Amount);
        Assert.Equal(42m, b.Amount);
    }

    /// <summary>
    /// Die Schreibweise der Nummer ist gleichgültig.
    /// </summary>
    /// <remarks>
    /// „10020030-01“, „10020030 01“ und „10020030/01“ sind dieselbe Nummer. Ohne Normalisierung
    /// fände die Zuordnung nur die eine Schreibweise, die die Bank gerade verwendet.
    /// </remarks>
    [Theory]
    [InlineData("BEITRAG VERTRAG 10020030-01")]
    [InlineData("BEITRAG VERTRAG 10020030 01")]
    [InlineData("BEITRAG VERTRAG 10020030/01")]
    [InlineData("beitrag vertrag 1002003001")]
    public async Task Die_Schreibweise_der_Nummer_ist_gleichgueltig(string zweck)
    {
        var id = Policy("Kapital-LV", "Musterleben", "10020030-01", 212m);
        Booking("Irgendein Empfänger", 212m, zweck);

        Assert.Single((await Service().GetAsync(id))!.Payments);
    }

    /// <summary>Die Nummer darf auch im Buchungstext oder beim Empfänger stehen.</summary>
    [Fact]
    public async Task Die_Nummer_zaehlt_auch_ausserhalb_des_Verwendungszwecks()
    {
        var id = Policy("Kapital-LV", "Musterleben", "10020030-01", 212m);
        Booking("Musterleben", 212m, zweck: null, text: "DAUERAUFTRAG 10020030-01");

        var zahlung = Assert.Single((await Service().GetAsync(id))!.Payments);
        Assert.Equal("Vertragsnummer 10020030-01 im Buchungstext", zahlung.MatchReason);
    }

    /// <summary>Ohne Nummer am Vertrag gibt es keine Zuordnung — und keine geratene.</summary>
    [Fact]
    public async Task Ohne_Vertragsnummer_wird_nichts_zugeordnet()
    {
        var id = Policy("Kapital-LV", "Musterleben", nummer: null, 212m);
        Booking("Musterleben Beitrag", 212m, "BEITRAG 08/2026");

        Assert.Empty((await Service().GetAsync(id))!.Payments);
    }

    /// <summary>Eine fremde Buchung bleibt fremd, auch wenn der Betrag passt.</summary>
    [Fact]
    public async Task Ein_passender_Betrag_allein_ordnet_nichts_zu()
    {
        var id = Policy("Kapital-LV", "Musterleben", "10020030-01", 212m);
        Booking("Musterleben Beitrag", 212m, "BEITRAG 08/2026 VERTRAG 99999999-99");

        Assert.Empty((await Service().GetAsync(id))!.Payments);
    }

    // ── Die Begründung ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Jede Zeile trägt ihre Begründung und den Verwendungszweck im Original.
    /// </summary>
    /// <remarks>
    /// Eine Zuordnung ohne Begründung ist eine Behauptung. Wer den Verwendungszweck sieht, kann
    /// sie nachlesen statt sie zu glauben.
    /// </remarks>
    [Fact]
    public async Task Jede_Zeile_nennt_ihren_Grund_und_den_Zweck()
    {
        var id = Policy("Kapital-LV", "Musterleben", "10020030-01", 212m);
        Booking("Musterleben Beitrag", 212m, "BEITRAG 08/2026 VERTRAG 10020030-01 KAPITAL-LV");

        var zahlung = Assert.Single((await Service().GetAsync(id))!.Payments);

        Assert.Equal("Vertragsnummer 10020030-01 im Verwendungszweck", zahlung.MatchReason);
        Assert.Equal("BEITRAG 08/2026 VERTRAG 10020030-01 KAPITAL-LV", zahlung.Reference);
    }

    /// <summary>
    /// Ein abweichender Betrag ändert nichts an der Zuordnung.
    /// </summary>
    /// <remarks>
    /// Die Nummer stimmt, also gehört die Buchung zum Vertrag. Abweichend ist der Betrag — und
    /// das ist eine Aussage über einen veralteten Wert, kein Grund, die Zeile wegzulassen.
    /// </remarks>
    [Fact]
    public async Task Ein_abweichender_Betrag_bleibt_zugeordnet()
    {
        var id = Policy("Kapital-LV", "Musterleben", "10020030-01", 42m);
        Booking("Musterleben Beitrag", 212m, "BEITRAG 08/2026 VERTRAG 10020030-01");

        var zahlung = Assert.Single((await Service().GetAsync(id))!.Payments);

        Assert.Equal(212m, zahlung.Amount);
        Assert.NotNull(zahlung.MatchReason);
    }

    public void Dispose() => database.Dispose();

    // ── Kein Zeitfenster ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein alter Beitrag bleibt sichtbar, auch wenn seither sehr viel gebucht wurde.
    /// </summary>
    /// <remarks>
    /// <para>Die Suche holte frueher die neuesten vierhundert Ausgaben und suchte nur darin.
    /// Am echten Bestand gemessen reichte dieses Fenster keine sieben Monate zurueck: Zehn
    /// Policen zeigten je sieben Beitraege, vier weitere lagen davor und fehlten — und die
    /// Zahl neben der Liste zaehlte die uebriggebliebenen und sah endgueltig aus.</para>
    /// <para>Deshalb steht hier eine Menge, die jedes solche Fenster sprengt. Eine Grenze,
    /// die an „jetzt" haengt statt am Vertrag, reisst lautlos: Der Bildschirm meldet nicht
    /// „Auswahl zu klein", sondern zeigt einfach weniger.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_alter_Beitrag_geht_nicht_verloren()
    {
        var vertrag = Policy("Kapital-LV", "Musterleben", "10020030-01", 137.63m);

        Booking("Musterleben Beitrag", 137.63m, "BEITRAG 01/2026 VERTRAG 10020030-01",
            am: new DateOnly(2026, 1, 2));

        // Mehr, als jedes bisherige Fenster trug.
        for (var i = 0; i < 450; i++)
        {
            Booking("Irgendwer", 23.47m, "Abo",
                am: new DateOnly(2026, 2, 1).AddDays(i % 180));
        }

        Booking("Musterleben Beitrag", 137.63m, "BEITRAG 08/2026 VERTRAG 10020030-01",
            am: new DateOnly(2026, 8, 18));

        var gefunden = (await Service().GetAsync(vertrag))!.Payments;

        Assert.Equal(2, gefunden.Count);
        Assert.Contains(gefunden, z => z.BookingDate == new DateOnly(2026, 1, 2));
    }

    /// <summary>
    /// Die Liste traegt alle Treffer, nicht die ersten paar.
    /// </summary>
    /// <remarks>
    /// Ein Anzeigedeckel von zwoelf faellt bei einem monatlich gezahlten Vertrag nach einem
    /// Jahr -- und die Zahl daneben zaehlte dann wieder die Gezeigten statt der Gefundenen.
    /// Die Liste steht hinter einem Aufklapper; lang werden darf sie.
    /// </remarks>
    [Fact]
    public async Task Alle_Treffer_stehen_in_der_Liste()
    {
        var vertrag = Policy("Kapital-LV", "Musterleben", "10020030-01", 137.63m);

        for (var i = 0; i < 30; i++)
        {
            Booking("Musterleben Beitrag", 137.63m, "BEITRAG VERTRAG 10020030-01",
                am: new DateOnly(2024, 6, 1).AddMonths(i));
        }

        var gefunden = (await Service().GetAsync(vertrag))!.Payments;

        Assert.Equal(30, gefunden.Count);
    }

    /// <summary>
    /// Die Beitragssuche traegt ueberhaupt keine Obergrenze.
    /// </summary>
    /// <remarks>
    /// <para>Am Quelltext gelesen und nicht am Verhalten — mit Absicht. Eine Grenze laesst
    /// sich am Verhalten erst nachweisen, wenn der Test so viele Buchungen stellt, wie sie
    /// zulaesst. Beim Eichen hat genau das zugeschlagen: Die Pruefung darueber wurde rot,
    /// als das alte Fenster von vierhundert zurueckkam, blieb aber gruen bei einem von
    /// fuenfzehnhundert. Eine grosszuegig gewaehlte Grenze bestuende jede ertraegliche
    /// Pruefung und riesse trotzdem irgendwann — lautlos, weil der Bildschirm dann nicht
    /// „Auswahl zu klein“ meldet, sondern einfach weniger zeigt.</para>
    /// <para>Begrenzt ist die Menge ohnehin: durch den Haushaltsfilter des Kontexts und
    /// dadurch, dass nur Ausgaben gelesen werden.</para>
    /// </remarks>
    [Fact]
    public void Die_Beitragssuche_traegt_keine_Obergrenze()
    {
        var quelle = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Dienste", "PolicyService.cs"));

        var anfang = quelle.IndexOf("var rows = await db.Transactions", StringComparison.Ordinal);
        Assert.True(anfang >= 0, "Die Beitragssuche sieht nicht mehr so aus.");

        var abfrage = quelle[anfang..quelle.IndexOf("ToListAsync(ct);", anfang, StringComparison.Ordinal)];

        Assert.DoesNotContain(".Take(", abfrage, StringComparison.Ordinal);
        Assert.DoesNotContain(".Skip(", abfrage, StringComparison.Ordinal);
    }
}
