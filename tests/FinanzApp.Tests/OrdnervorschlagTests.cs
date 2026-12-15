using FinanzApp.Client.Services;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Wohin eine Mail vorgeschlagen wird.
/// </summary>
/// <remarks>
/// <para><b>Der schwierige Teil ist das Schweigen.</b> Ein Vorschlag, der oft danebenliegt,
/// ist schlimmer als keiner: Er wird zur Gewohnheit, und dann drückt man ihn auch an dem Tag,
/// an dem er falsch ist. Mehr als die Hälfte der Prüfungen hier hält darum fest, wann
/// <em>nichts</em> vorgeschlagen wird.</para>
/// <para>Alle Absender, Betreffe und Ordnernamen sind erfunden.</para>
/// </remarks>
public sealed class OrdnervorschlagTests
{
    /// <summary>Der Absender trifft einen Ordner gleichen Namens.</summary>
    [Fact]
    public void Der_Absender_findet_seinen_Ordner()
    {
        var treffer = Waehlen(
            "Beispielstrom AG <rechnung@beispielstrom.example>",
            "Ihre Jahresabrechnung",
            "Beispielstrom", "Verein", "Erledigt");

        Assert.Equal("Beispielstrom", treffer?.Name);
    }

    /// <summary>
    /// Auch aus der Adresse allein — der Namensteil der Domäne zählt.
    /// </summary>
    /// <remarks>
    /// Viele Absender tragen gar keinen Klarnamen, sondern nur <c>noreply@…</c>. Stünde nur
    /// der Anzeigename zur Verfügung, schwiege der Vorschlag genau bei den Absendern, die am
    /// regelmäßigsten schreiben.
    /// </remarks>
    [Fact]
    public void Auch_ohne_Klarnamen_zaehlt_die_Domaene()
    {
        var treffer = Waehlen(
            "noreply@beispielstrom.example", "Abschlag", "Beispielstrom", "Erledigt");

        Assert.Equal("Beispielstrom", treffer?.Name);
    }

    /// <summary>Die Endung der Adresse ist kein Ordnername.</summary>
    /// <remarks>
    /// Sonst führte ein Ordner namens „Example“ dazu, dass jede Mail dorthin vorgeschlagen
    /// wird — und zwar mit dem höchsten Rang, weil es ein genauer Treffer wäre.
    /// </remarks>
    [Fact]
    public void Die_Endung_der_Adresse_schlaegt_nicht_an()
    {
        Assert.Null(Waehlen("noreply@irgendwo.example", "Hallo", "Example"));
    }

    /// <summary>Einzahl und Mehrzahl finden zueinander.</summary>
    [Fact]
    public void Mehrzahl_trifft_Einzahl()
    {
        var treffer = Waehlen(
            "Musterkasse <post@musterkasse.example>",
            "Ihre Versicherung",
            "Versicherungen", "Erledigt");

        Assert.Equal("Versicherungen", treffer?.Name);
    }

    /// <summary>Umlaute und ihre Umschrift gelten als dasselbe.</summary>
    /// <remarks>
    /// Ein Ordner heißt „Gebäude“, der Betreff schreibt „Gebaeude“ — oder umgekehrt. Ohne das
    /// Einebnen wäre das für einen Vergleich zweierlei, und zwar still.
    /// </remarks>
    [Fact]
    public void Umlaut_und_Umschrift_sind_dasselbe()
    {
        var treffer = Waehlen(
            "verwaltung@beispielhaus.example", "Abrechnung Gebaeude", "Gebäude", "Erledigt");

        Assert.Equal("Gebäude", treffer?.Name);
    }

    /// <summary>
    /// Der Absender zählt mehr als der Betreff.
    /// </summary>
    /// <remarks>
    /// Ein Betreff nennt oft einen Dritten („Ihre Bestellung bei …“). Wer die Mail ablegt,
    /// denkt an den Absender.
    /// </remarks>
    [Fact]
    public void Der_Absender_schlaegt_den_Betreff()
    {
        var treffer = Waehlen(
            "Musterbank <post@musterbank.example>",
            "Zahlung an Beispielstrom",
            "Beispielstrom", "Musterbank", "Erledigt");

        Assert.Equal("Musterbank", treffer?.Name);
    }

    /// <summary>
    /// Ohne Treffer kommt „Erledigt“.
    /// </summary>
    /// <remarks>
    /// Derselbe Name, den der Ordnerdienst für Abgearbeitetes verwendet: Wer beide Wege
    /// nutzt, findet alles an einer Stelle.
    /// </remarks>
    [Fact]
    public void Ohne_Treffer_kommt_Erledigt()
    {
        var treffer = Waehlen(
            "jemand@woanders.example", "Kurze Frage", "Verein", "Urlaub", "Erledigt");

        Assert.Equal("Erledigt", treffer?.Name);
    }

    /// <summary>Gibt es weder Treffer noch „Erledigt“, wird nichts vorgeschlagen.</summary>
    [Fact]
    public void Ohne_Treffer_und_ohne_Erledigt_kommt_nichts()
    {
        Assert.Null(Waehlen("jemand@woanders.example", "Kurze Frage", "Verein", "Urlaub"));
    }

    /// <summary>
    /// Allerweltswörter schlagen nicht an.
    /// </summary>
    /// <remarks>
    /// <b>Der Kern der Sache.</b> „Service“, „Info“, „GmbH“ stehen in fast jeder
    /// Absenderzeile. Ein Ordner dieses Namens bekäme sonst alles vorgeschlagen — und der
    /// Vorschlag wäre nicht falsch an einem Tag, sondern jeden Tag ein bisschen.
    /// </remarks>
    [Theory]
    [InlineData("Kundenservice <info@woanders.example>", "Service")]
    [InlineData("Beispiel GmbH <post@woanders.example>", "GmbH")]
    [InlineData("noreply@woanders.example", "Noreply")]
    [InlineData("post@woanders.example", "Information")]
    public void Allerweltswoerter_schlagen_nicht_an(string absender, string ordner)
    {
        Assert.Null(Waehlen(absender, "Ihre Nachricht", ordner));
    }

    /// <summary>
    /// Kurze Wörter schlagen nicht an.
    /// </summary>
    /// <remarks>
    /// Drei Zeichen stecken irgendwo in jedem Text. Lieber einen Treffer verlieren als
    /// täglich einen erfinden.
    /// </remarks>
    [Fact]
    public void Kurze_Woerter_schlagen_nicht_an()
    {
        Assert.Null(Waehlen("AOK <post@woanders.example>", "Beitrag", "AOK"));
    }

    /// <summary>
    /// Ein kurzer Ordnername steckt nicht in jedem Wort.
    /// </summary>
    /// <remarks>
    /// Die Gegenrichtung zu <see cref="Kurze_Woerter_schlagen_nicht_an"/>, und sie hat eine
    /// eigene Schranke: Ein Ordner „Ver“ steckt in „Versicherung“, „Verein“, „Vertrag“ — in
    /// fast allem. Dass kurze <em>Woerter</em> ausgesiebt werden, hilft hier nichts; die
    /// Laengen stehen auf beiden Seiten des Vergleichs.
    /// </remarks>
    [Fact]
    public void Ein_kurzer_Ordnername_steckt_nicht_in_jedem_Wort()
    {
        Assert.Null(Waehlen("post@woanders.example", "Ihre Versicherung", "Ver"));
    }

    /// <summary>Zahlen sind Rechnungsnummern und keine Ordnernamen.</summary>
    [Fact]
    public void Zahlen_schlagen_nicht_an()
    {
        Assert.Null(Waehlen("post@woanders.example", "Rechnung 884421", "884421"));
    }

    /// <summary>Ohne Ordner gibt es nichts vorzuschlagen.</summary>
    [Fact]
    public void Ohne_Ordner_kommt_nichts()
    {
        Assert.Null(Ordnervorschlag.Waehlen("wer@woanders.example", "Betreff", []));
    }

    /// <summary>Eine Mail ohne Absender und ohne Betreff bringt den Vorschlag nicht aus dem Tritt.</summary>
    [Fact]
    public void Ohne_Absender_und_Betreff_kommt_Erledigt()
    {
        Assert.Equal("Erledigt", Waehlen(null, null, "Verein", "Erledigt")?.Name);
    }

    /// <summary>
    /// Der Vorschlag nennt den vollen Pfad, nicht nur den Namen.
    /// </summary>
    /// <remarks>
    /// Verschoben wird über den Pfad. Käme nur der Name zurück, träfe es bei zwei gleich
    /// benannten Ordnern unter verschiedenen Eltern den falschen — oder gar keinen.
    /// </remarks>
    [Fact]
    public void Der_Vorschlag_traegt_den_vollen_Pfad()
    {
        var ordner = new List<MailFolderDto>
        {
            new() { Path = "INBOX.Haus.Beispielstrom", Name = "Beispielstrom", Depth = 2 },
        };

        var treffer = Ordnervorschlag.Waehlen(
            "Beispielstrom AG <post@beispielstrom.example>", "Abschlag", ordner);

        Assert.Equal("INBOX.Haus.Beispielstrom", treffer?.Path);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private static MailFolderDto? Waehlen(
        string? absender, string? betreff, params string[] ordner)
        => Ordnervorschlag.Waehlen(
            absender,
            betreff,
            [.. ordner.Select(o => new MailFolderDto { Path = o, Name = o, Depth = 0 })]);
}
