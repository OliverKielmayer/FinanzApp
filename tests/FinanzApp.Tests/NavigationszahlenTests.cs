namespace FinanzApp.Tests;

/// <summary>
/// Die Zahlen neben der Navigation müssen nachgeführt werden.
/// </summary>
/// <remarks>
/// <para>Sie wurden genau einmal geholt, beim Start der Anwendung. Wer danach eine Rechnung
/// einer Buchung zuordnete oder gelesene Werte übernahm, sah daneben weiter den Stand von
/// vorhin — bis er die Seite neu lud. Eine Zahl, die unverändert weiterzählt, obwohl eben
/// einer weggefallen ist, ist schlimmer als gar keine: Sie sieht aus wie eine Antwort.</para>
/// <para>Der Melder sitzt im API-Client (<c>ApiClientTests</c> prüft ihn). Hier steht die
/// andere Hälfte: dass das Layout zuhört — und sich wieder abmeldet.</para>
/// </remarks>
public sealed class NavigationszahlenTests
{
    private static string Layout()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Layout", "MainLayout.razor"));

    /// <summary>Das Layout hört auf die Änderungsmeldung des Clients.</summary>
    /// <remarks>
    /// Ohne diese Zeile bleibt alles gebaut und nichts wirkt: Der Client meldet in eine
    /// Veranstaltung, die niemand abonniert hat. Genau die Art Bruch, die kein Bau und kein
    /// Start anzeigt.
    /// </remarks>
    [Fact]
    public void Das_Layout_hoert_auf_Aenderungen()
    {
        Assert.Contains("Api.Changed +=", Layout());
    }

    /// <summary>Und es meldet sich wieder ab.</summary>
    /// <remarks>
    /// Jedes <c>+=</c> ohne sein <c>-=</c> hält die Komponente am Leben, die es angemeldet
    /// hat. Die beiden anderen Anmeldungen dieses Layouts räumen seit jeher auf; eine dritte,
    /// die es nicht tut, fiele zwischen ihnen nicht auf.
    /// </remarks>
    [Fact]
    public void Das_Layout_meldet_sich_wieder_ab()
    {
        Assert.Contains("Api.Changed -=", Layout());
    }

    /// <summary>Ein Nachholen überholt kein anderes.</summary>
    /// <remarks>
    /// Die Zahlen sind teuer — Belegliste, Vorgänge, Vermögen, Kostentrend. Fünf Änderungen
    /// hintereinander dürfen nicht fünf solche Abrufe auslösen, die einander überholen und in
    /// unbekannter Reihenfolge ankommen. Der letzte Stand gewinnt, und zwar genau einmal.
    /// </remarks>
    [Fact]
    public void Ein_Nachholen_ueberholt_kein_anderes()
    {
        var text = Layout();
        var beginn = text.IndexOf(
            "private async Task NachholenAsync()", StringComparison.Ordinal);

        Assert.True(beginn > 0, "Das Nachholen ist nicht zu finden.");

        // Ab dem Methodenkopf und nicht die ganze Datei: Die Felder stehen weiter oben, und
        // ihre bloße Anwesenheit sagt nichts darüber, ob sie jemand benutzt. Genau daran ist
        // die erste Fassung dieser Prüfung gescheitert — die Eichung blieb grün.
        var rumpf = text[beginn..];

        Assert.Contains("nochEinmal = true", rumpf);
        Assert.Contains("while (nochEinmal)", rumpf);
    }
}
