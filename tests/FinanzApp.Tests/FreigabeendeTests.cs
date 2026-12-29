using FinanzApp.Api.Infrastructure;
using Microsoft.Extensions.Logging;

namespace FinanzApp.Tests;

/// <summary>
/// Ein Bankabruf, der nicht freigegeben wird, sagt es — im Protokoll und dem Benutzer.
/// </summary>
/// <remarks>
/// <para><b>Der Fall.</b> Am 29.12.2026 endete ein Umsatzabruf ohne jede Spur. Im Protokoll
/// stand „Die Bank wartet auf die Freigabe in ihrer App“, danach nichts: kein Erfolg, kein
/// Fehler, keine offene Verbindung. Nachgesehen wurde an drei Stellen, und keine wusste
/// etwas.</para>
/// <para><b>Warum beide Wege hinaus schwiegen.</b> Läuft die Frist ab, ruft die Bibliothek
/// ihren zweiten Rückruf nicht mehr auf. Bricht der Aufrufer ab — geschlossene Seite,
/// gesperrtes Telefon —, ist das für ASP.NET kein Fehler, sondern eine beendete Anfrage; sie
/// steht auf <c>Debug</c>, und die Anwendung läuft auf <c>Information</c>.</para>
/// <para><b>Was hier prüfbar ist.</b> Der Dialog selbst steht vor einer echten Bank. Prüfbar
/// ist das Stück davor: dass das Warten seinen Ausgang kennt, ihn aufschreibt und bei einem
/// geglückten Abruf still bleibt.</para>
/// </remarks>
public sealed class FreigabeendeTests
{
    private static readonly TimeSpan Winzig = TimeSpan.FromMilliseconds(40);

    /// <summary>Ein Protokoll, das behält, was es bekam.</summary>
    private sealed class Mitschrift : ILogger
    {
        public List<string> Zeilen { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Zeilen.Add(formatter(state, exception));
    }

    private static FinTsDialog.Freigabewarten Warten(
        Mitschrift log, CancellationToken ct, TimeSpan? frist = null)
    {
        FinTsDialog.Freigabe(5, log, ct, out var warten, frist ?? Winzig);
        return warten;
    }

    /// <summary>Der Mindestfang: Ein geglückter Abruf schreibt nichts.</summary>
    /// <remarks>
    /// Ohne diese Prüfung genügte eine Zeile, die immer läuft — und ein Protokoll, das bei
    /// jedem Abruf von einer verstrichenen Frist spricht, ist schlimmer als eines, das
    /// schweigt.
    /// </remarks>
    [Fact]
    public void Wer_freigibt_steht_nicht_im_Protokoll()
    {
        var log = new Mitschrift();
        var warten = Warten(log, CancellationToken.None, TimeSpan.FromMinutes(5));

        warten.Dispose();

        Assert.False(warten.FristAbgelaufen);
        Assert.Empty(log.Zeilen);
    }

    /// <summary>Die verstrichene Frist steht im Protokoll, mit ihrer Dauer.</summary>
    [Fact]
    public async Task Die_verstrichene_Frist_wird_vermerkt()
    {
        var log = new Mitschrift();
        var warten = Warten(log, CancellationToken.None);

        await Task.Delay(TimeSpan.FromMilliseconds(260));
        warten.Dispose();

        Assert.True(warten.FristAbgelaufen);
        var zeile = Assert.Single(log.Zeilen);
        Assert.Contains("Freigabefrist", zeile, StringComparison.Ordinal);
    }

    /// <summary>Und der Abbruch durch den Aufrufer steht als solcher da.</summary>
    /// <remarks>
    /// Für den Benutzer ist das der ganze Unterschied: Hier hat er etwas übersehen, dort ist
    /// ihm der Schirm weggelaufen. Eine Zeile, die beides gleich nennt, hilft bei keinem von
    /// beiden.
    /// </remarks>
    [Fact]
    public void Der_Abbruch_des_Aufrufers_steht_als_solcher_da()
    {
        var log = new Mitschrift();
        using var quelle = new CancellationTokenSource();
        var warten = Warten(log, quelle.Token, TimeSpan.FromMinutes(5));

        quelle.Cancel();
        warten.Dispose();

        Assert.True(warten.AufruferBrachAb);
        Assert.False(warten.FristAbgelaufen);
        var zeile = Assert.Single(log.Zeilen);
        Assert.Contains("brach ab", zeile, StringComparison.Ordinal);
    }

    /// <summary>Die Meldung an den Benutzer nennt den Grund und die Dauer.</summary>
    /// <remarks>
    /// Was die Bank in diesem Fall zurückgibt, ist der Abbruch, den die Bibliothek selbst
    /// auslöste. Wer das zu lesen bekommt, erfährt eine Nummer und nicht, dass niemand
    /// hingesehen hat.
    /// </remarks>
    [Fact]
    public void Die_Meldung_sagt_was_geschah()
    {
        var text = FinTsDialog.Fristmeldung("Der Umsatzabruf");

        Assert.StartsWith("Der Umsatzabruf", text, StringComparison.Ordinal);
        Assert.Contains("nicht freigegeben", text, StringComparison.Ordinal);
        Assert.Contains(
            $"{FinTsDialog.Freigabefrist.TotalMinutes:0} Minuten", text, StringComparison.Ordinal);
    }

    /// <summary>Beide Wege zur Bank greifen auf dieselbe Meldung zurück.</summary>
    /// <remarks>
    /// Abruf und Überweisung warten auf dieselbe Weise. Hinge die Meldung nur an einem,
    /// bekäme der andere weiter die Nummer der Bibliothek zu sehen.
    /// </remarks>
    [Theory]
    [InlineData("FinTsStatementSource.cs")]
    [InlineData("FinTsTransferSource.cs")]
    public void Beide_Wege_nennen_die_Frist(string datei)
    {
        var text = File.ReadAllText(
            Quelltext.Datei("src", "FinanzApp.Api", "Infrastructure", datei));

        Assert.Contains("FristAbgelaufen", text, StringComparison.Ordinal);
        Assert.Contains("FinTsDialog.Fristmeldung", text, StringComparison.Ordinal);
    }
}
