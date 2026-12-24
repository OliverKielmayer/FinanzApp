using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Eine eigene Notiz an einer Kontobuchung.
/// </summary>
/// <remarks>
/// <para><b>Warum es den Weg vorher nicht gab:</b> Die Spalte, der Vertrag und die Anzeige
/// standen seit jeher da — geschrieben werden konnte die Notiz aber nur beim Erfassen einer
/// Buchung von Hand. Da so gut wie jede Buchung aus dem Bankabruf stammt, trug im ganzen
/// Bestand keine einzige eine. Die Anzeige zeigte ein Feld, das nie etwas enthielt.</para>
/// <para><b>Geprueft ist vor allem, was nicht geht:</b> eine Notiz an einer Buchung, die es
/// nicht gibt, eine ueber der Grenze, und — am wichtigsten — dass das Wegnehmen wirklich
/// wegnimmt und nicht einen leeren Text hinterlaesst. Zwei Schreibweisen fuer „keine Notiz"
/// muesste sonst jede Abfrage kennen.</para>
/// <para>Die Zahlen und Namen hier sind erfunden.</para>
/// </remarks>
public sealed class BuchungsnotizTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 24);
    private readonly int konto;

    public BuchungsnotizTests()
    {
        using var context = database.Context();

        var giro = new Account
        {
            Name = "Musterbank Giro",
            ShortName = "Musterbank",
            BankName = "Musterbank",
            Kind = AccountKind.Checking,
            BalanceAsOf = new DateOnly(2026, 12, 24),
        };

        context.Accounts.Add(giro);
        context.SaveChanges();
        konto = giro.Id;
    }

    [Fact]
    public async Task Eine_abgerufene_Buchung_nimmt_nachtraeglich_eine_Notiz_an()
    {
        var buchung = Buchung();

        var geaendert = await Dienst().SetNoteAsync(buchung, Wunsch("Geschenk fuer Sabine"));

        Assert.Equal("Geschenk fuer Sabine", geaendert?.Note);
        Assert.Equal("Geschenk fuer Sabine", Gespeichert(buchung));
    }

    [Fact]
    public async Task Ein_leeres_Feld_nimmt_die_Notiz_weg()
    {
        var buchung = Buchung("Steht schon was da");

        var geaendert = await Dienst().SetNoteAsync(buchung, Wunsch(string.Empty));

        Assert.Null(geaendert?.Note);
        Assert.Null(Gespeichert(buchung));
    }

    /// <summary>
    /// Weggenommen heisst <c>null</c> — nicht leerer Text.
    /// </summary>
    /// <remarks>
    /// Das ist der eigentliche Punkt: Gaebe es zwei Schreibweisen fuer „keine Notiz", muesste
    /// jede Abfrage und jede Anzeige beide kennen, und die erste, die es vergisst, zeigt einen
    /// leeren Notizblock an.
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t ")]
    public async Task Nichts_als_Leerraum_hinterlaesst_keinen_leeren_Text(string? eingabe)
    {
        var buchung = Buchung("Steht schon was da");

        await Dienst().SetNoteAsync(buchung, Wunsch(eingabe));

        Assert.Null(Gespeichert(buchung));
    }

    [Fact]
    public async Task Leerraum_am_Rand_faellt_weg()
    {
        var buchung = Buchung();

        var geaendert = await Dienst().SetNoteAsync(buchung, Wunsch("  Rueckzahlung  "));

        Assert.Equal("Rueckzahlung", geaendert?.Note);
    }

    /// <summary>
    /// Ueber der Grenze wird abgewiesen — und es bleibt, wie es war.
    /// </summary>
    /// <remarks>
    /// Die Grenze steht am Modell, aber SQLite setzt sie nicht durch: Ohne die Pruefung im
    /// Dienst wuerde der Text einfach gespeichert.
    /// </remarks>
    [Fact]
    public async Task Eine_zu_lange_Notiz_wird_abgewiesen_und_aendert_nichts()
    {
        var buchung = Buchung("Steht schon was da");

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().SetNoteAsync(buchung, Wunsch(new string('a', 501))));

        Assert.Equal("Steht schon was da", Gespeichert(buchung));
    }

    [Fact]
    public async Task Genau_auf_der_Grenze_geht_noch()
    {
        var buchung = Buchung();

        var geaendert = await Dienst().SetNoteAsync(buchung, Wunsch(new string('a', 500)));

        Assert.Equal(500, geaendert?.Note?.Length);
    }

    /// <summary>
    /// Der Name des Zahlungspartners bleibt, wie er ist.
    /// </summary>
    /// <remarks>
    /// Beim Erfassen von Hand hat die Notiz eine zweite Aufgabe: Sie wird dort zum Namen des
    /// Partners, wenn keiner angegeben ist. Nachtraeglich den Namen mitzuaendern waere eine
    /// Wirkung, die niemand an einem Notizfeld erwartet — und an einer abgerufenen Buchung
    /// stuende dann ein erfundener Partner im Auszug.
    /// </remarks>
    [Fact]
    public async Task Der_Zahlungspartner_bleibt_unberuehrt()
    {
        var buchung = Buchung();

        var geaendert = await Dienst().SetNoteAsync(buchung, Wunsch("Etwas ganz anderes"));

        Assert.Equal("Musterhaendler", geaendert?.Payee);
    }

    /// <summary>
    /// Eine Buchung, die es nicht gibt, gibt nichts zurueck — und ruehrt keine andere an.
    /// </summary>
    /// <remarks>
    /// Der zweite Teil ist der wichtigere, und die Eichung hat ihn erzwungen: Die Antwort
    /// entsteht aus der gesuchten Nummer, nicht aus der gefundenen Zeile. Griffe die Suche
    /// daneben, schriebe der Dienst die Notiz an irgendeine Buchung und gaebe trotzdem
    /// nichts zurueck — von aussen sieht genau dieser Fall richtig aus. Ohne die Gegenprobe
    /// bliebe die Pruefung dabei gruen.
    /// </remarks>
    [Fact]
    public async Task Eine_Buchung_die_es_nicht_gibt_ruehrt_keine_andere_an()
    {
        var vorhanden = Buchung("Steht schon was da");

        Assert.Null(await Dienst().SetNoteAsync(vorhanden + 9999, Wunsch("Egal")));
        Assert.Equal("Steht schon was da", Gespeichert(vorhanden));
    }

    private TransactionService Dienst() => new(database.Context(), clock);

    private static SetTransactionNoteRequest Wunsch(string? text) => new() { Note = text };

    /// <summary>Eine Buchung, wie sie aus dem Bankabruf kaeme.</summary>
    private int Buchung(string? notiz = null)
    {
        using var context = database.Context();

        var eintrag = new Transaction
        {
            BookingDate = new DateOnly(2026, 12, 20),
            Payee = "Musterhaendler",
            Kind = TransactionKind.Expense,
            Amount = -42.50m,
            AccountId = konto,
            Note = notiz,
            CreatedAt = clock.Now,
        };

        context.Transactions.Add(eintrag);
        context.SaveChanges();

        return eintrag.Id;
    }

    private string? Gespeichert(int id)
    {
        using var context = database.Context();

        return context.Transactions.Single(t => t.Id == id).Note;
    }

    public void Dispose() => database.Dispose();
}
