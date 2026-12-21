using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Jede Angabe am Beleg trägt ihre eigene Beschriftung, und eine Lücke wird benannt.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 21.12.2026 fehlte genau einem Beleg der ganzen Ablage
/// das Belegdatum. Der Nutzer suchte ihn am Bildschirm und meldete zurück, er finde kein
/// fehlendes Datum — zu Recht: Die Anwendung zeigte die Lücke an keiner Stelle. In der
/// Listenzeile wurde der fehlende Teil einfach weggelassen, die Zeile also einen
/// Mittelpunkt kürzer. Im Belegblatt standen drei Angaben unter einer gemeinsamen
/// Beschriftung („Typ · Dokumentdatum · Gültigkeit“), und waren alle leer, erschien dort ein
/// einzelner Strich, der für jede von ihnen stehen konnte.</para>
/// <para><b>Was die Messung ergab.</b> Jeder Beleg trug ein Datum, nicht einmal ein Viertel
/// eine Belegart, keiner eine Gültigkeit. Die Beschriftung nannte also ein Feld, das nirgends
/// gepflegt war, und gut drei Viertel der Belege zeigten unter drei versprochenen Angaben nur
/// eine. Welche, war nicht zu lesen.</para>
/// <para><b>Was hier bewacht wird.</b> Dass Datum und Art je eine eigene Zeile haben und auch
/// dann dastehen, wenn sie fehlen — beide sind der Schlüssel zur Zuordnung, und eine Lücke,
/// die niemand sieht, schließt niemand. Dass die Gültigkeit verschwindet, solange sie leer
/// ist, statt an jedem Beleg einen nichtssagenden Strich zu hinterlassen. Und dass keine
/// Beschriftung des Belegblatts mehr mehrere Felder in sich sammelt.</para>
/// </remarks>
public sealed class BelegangabenTests
{
    /// <summary>Keine Beschriftung des Belegblatts sammelt mehrere Felder.</summary>
    /// <remarks>
    /// Der Mittelpunkt in einer Beschriftung ist das Kennzeichen: Er kündigt mehrere Felder
    /// an, und der Wert daneben kann dann nicht mehr sagen, welches davon fehlt.
    /// </remarks>
    [Fact]
    public void Keine_Beschriftung_des_Belegblatts_sammelt_mehrere_Felder()
    {
        var treffer = Beschriftungen("DocumentPane.razor")
            .Where(b => b.Contains('·', StringComparison.Ordinal))
            .ToList();

        Assert.True(treffer.Count == 0,
            "Sammelbeschriftung im Belegblatt: " + string.Join(" | ", treffer));
    }

    /// <summary>Belegdatum und Belegart stehen je unter eigenem Namen.</summary>
    [Theory]
    [InlineData("Belegdatum")]
    [InlineData("Belegart")]
    public void Die_Angabe_traegt_ihren_eigenen_Namen(string name)
        => Assert.Contains(name, Beschriftungen("DocumentPane.razor"));

    /// <summary>Fehlt eine der beiden Pflichtangaben, steht das da.</summary>
    /// <remarks>
    /// „ohne Datum“ ist die Hausform; sie stand schon in der Policenansicht und im
    /// Steuerbericht, bevor das Belegblatt sie übernahm.
    /// </remarks>
    [Theory]
    [InlineData("ohne Datum")]
    [InlineData("ohne Art")]
    public void Eine_fehlende_Pflichtangabe_wird_benannt(string wort)
        => Assert.Contains(wort, Quelltext("DocumentPane.razor"));

    /// <summary>Das Belegblatt zeigt keinen nackten Strich mehr als Wert.</summary>
    /// <remarks>
    /// Ein Strich hinter einer Beschriftung, die ein einzelnes Feld nennt, ist eindeutig und
    /// anderswo in der Anwendung richtig. Hinter einer Sammelbeschriftung war er es nicht:
    /// Er stand für vier mögliche Felder auf einmal.
    /// </remarks>
    [Fact]
    public void Das_Belegblatt_zeigt_keinen_nackten_Strich()
        => Assert.DoesNotContain("\"—\"", Quelltext("DocumentPane.razor"));

    /// <summary>Die Gültigkeit liefert leer statt eines Strichs, damit der Block entfällt.</summary>
    /// <remarks>
    /// Der Unterschied entscheidet, ob an jedem Beleg der Ablage eine leere Zeile steht
    /// oder keine. Geprüft wird am Quelltext, weil die Methode privat ist: Sie darf
    /// keinen Strich als Rückfall kennen, und der Block muss an ihrem Ergebnis hängen.
    /// </remarks>
    [Fact]
    public void Die_Gueltigkeit_laesst_den_Block_entfallen()
    {
        var quelle = Quelltext("DocumentPane.razor");

        Assert.Contains("Gueltigkeit(document) is { Length: > 0 }", quelle);
        Assert.Contains("return string.Join(\" \", teile);", quelle);
    }

    /// <summary>Die Depotzeile nennt jedes Feld, das sie zeigen kann.</summary>
    /// <remarks>
    /// Dieselbe Familie, am selben Tag gefunden: Die Beschriftung nannte ISIN, WKN und
    /// Verwahrung, der Wert daneben zeigte zusätzlich das Land — bei jeder Position im
    /// Bestand gefüllt, also an jedem Auszug ein unbenannter vierter Wert.
    /// </remarks>
    [Fact]
    public void Die_Depotzeile_nennt_jedes_Feld_das_sie_zeigt()
    {
        var quelle = Quelltext("DepotStatementsTab.razor");

        var felder = Regex.Match(quelle, @"new\[\] \{ p\.Isin[^}]*\}").Value
            .Split(',').Length;
        var genannt = Beschriftungen("DepotStatementsTab.razor")
            .First(b => b.StartsWith("ISIN", StringComparison.Ordinal))
            .Split('·').Length;

        Assert.Equal(felder, genannt);
    }

    /// <summary>Der Messgriff erkennt eine Sammelbeschriftung.</summary>
    /// <remarks>
    /// Ohne diese Probe wäre nicht zu unterscheiden, ob die Prüfung oben nichts findet oder
    /// nichts sieht: Sie liest einen Bildschirm, der im Testverzeichnis liegen muss.
    /// </remarks>
    [Fact]
    public void Der_Messgriff_erkennt_eine_Sammelbeschriftung()
    {
        Assert.NotEmpty(Beschriftungen("DocumentPane.razor"));
        Assert.Contains("Abschlag · Konto", Beschriftungen("ContractDetail.razor"));
    }

    private static string Quelltext(string datei)
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        Assert.True(Directory.Exists(wurzel), $"Bildschirme fehlen: {wurzel}");

        var pfad = Directory.EnumerateFiles(wurzel, datei, SearchOption.AllDirectories)
            .FirstOrDefault();

        Assert.True(pfad is not null, $"Bildschirm fehlt: {datei}");
        return OhneKommentare(File.ReadAllText(pfad!));
    }

    private static List<string> Beschriftungen(string datei)
        => Regex.Matches(Quelltext(datei), @"detail-label"">([^<@]+)<")
            .Select(t => t.Groups[1].Value.Trim())
            .ToList();

    private static string OhneKommentare(string text)
    {
        var ohne = Regex.Replace(text, @"@\*.*?\*@", string.Empty, RegexOptions.Singleline);

        return string.Join('\n', ohne.Split('\n')
            .Where(z => !z.TrimStart().StartsWith("//", StringComparison.Ordinal)));
    }
}
