using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Ein Zustand wird durch ein anderes Zeichen gezeigt, nicht durch ein gedrehtes.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Die Gruppen des Importschirms trugen zugeklappt ein
/// <c>+</c>, und das Stilblatt drehte es aufgeklappt um 45 Grad. Gemeint war „ist offen",
/// zu sehen war ein <c>×</c> — das Zeichen fuers Schliessen und Loeschen, an einer Zeile,
/// die weder schliesst noch loescht. Dazu stand eine Ebene tiefer ein Knopf „+ Neue
/// Kategorie", der wirklich etwas anlegt. Der Nutzer hat am 23.12.2026 genau danach
/// gefragt, und beantwortet wurde es damals mit einem Satz daneben.</para>
/// <para>Ein gedrehtes Zeichen ist ein anderes Zeichen. Welches es wird, entscheidet die
/// Schrift und nicht der, der die Drehung schreibt: Aus <c>+</c> wird <c>×</c>, aus
/// <c>–</c> wird <c>|</c>. Deshalb die Regel, und nicht nur die eine behobene Stelle.</para>
/// </remarks>
public sealed class AufklappmarkeTests
{
    private static string[] Blaetter => ["industry.css", "app.css"];

    private static string Stilblatt(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", name));

    private static string Schirm(params string[] teile)
        => File.ReadAllText(Path.Combine(
            [AppContext.BaseDirectory, "Bildschirme", .. teile]));

    /// <summary>Selektor und Rumpf jeder Regel, Kommentare entfernt.</summary>
    private static IEnumerable<(string Blatt, string Selektor, string Rumpf)> Regeln()
    {
        foreach (var blatt in Blaetter)
        {
            var text = Regex.Replace(Stilblatt(blatt), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);

            foreach (Match m in Regex.Matches(text, @"([^{}]+)\{([^{}]*)\}"))
            {
                yield return (blatt, m.Groups[1].Value.Trim(), m.Groups[2].Value);
            }
        }
    }

    /// <summary>
    /// Keine Zustandsregel dreht ein Zeichen.
    /// </summary>
    /// <remarks>
    /// <para>Geprueft wird die Paarung aus beidem: eine Zustandsklasse im Selektor
    /// (<c>.open</c>, <c>.active</c>, <c>.picked</c> …) und eine Drehung im Rumpf. Eine
    /// Drehung fuer sich bleibt erlaubt — ein Ladezeichen darf sich drehen; es zeigt damit
    /// keinen Zustand, sondern dass ueberhaupt etwas laeuft.</para>
    /// <para>Heute gibt es in beiden Blaettern genau drei Verschiebungen und keine einzige
    /// Drehung. Der Fang zaehlt deshalb die Zustandsregeln, nicht die Drehungen: Faende der
    /// Griff gar keine Regel mehr, ginge „keine Drehung" als Erfolg durch.</para>
    /// </remarks>
    [Fact]
    public void Keine_Zustandsregel_dreht_ein_Zeichen()
    {
        var zustaende = 0;
        var gedreht = new List<string>();

        foreach (var (blatt, selektor, rumpf) in Regeln())
        {
            if (!Regex.IsMatch(selektor, @"\.(open|active|picked|selected|current|on)\b")) { continue; }

            zustaende++;
            if (Regex.IsMatch(rumpf, @"(?:^|[^-\w])transform\s*:[^;]*\brotate"))
            {
                gedreht.Add($"{blatt}: {selektor}");
            }
        }

        Assert.True(zustaende >= 10,
            $"Nur {zustaende} Zustandsregeln gelesen — der Griff greift nicht mehr.");

        Assert.True(gedreht.Count == 0,
            "Hier zeigt eine Drehung einen Zustand. Ein gedrehtes Zeichen ist ein anderes "
            + "Zeichen, und welches, entscheidet die Schrift:"
            + Environment.NewLine + string.Join(Environment.NewLine, gedreht.Select(z => "  " + z)));
    }

    /// <summary>
    /// Die Aufklappmarke der Importgruppe traegt ein Paar, kein festes Zeichen.
    /// </summary>
    /// <remarks>
    /// <para>Diese Pruefung ist mit Absicht auf eine Stelle gemuenzt. Allgemein zu fassen,
    /// „jede Marke an einem Aufklapper", ginge nur ueber ein Merkmal, das es nicht gibt: Von
    /// den dreizehn <c>-mark</c>-Klassen der Anwendung sind die meisten keine Aufklapper,
    /// sondern Anfangsbuchstaben, Wortmarken und Haken. Ein Griff, der sie alle fasst,
    /// faengt das Falsche — und das waere schlimmer als eine Pruefung, die ehrlich sagt,
    /// dass sie eine Stelle haelt.</para>
    /// <para>Dieselbe Form steht in <c>PolicyDetail</c> zweimal; dort war sie von Anfang an
    /// richtig.</para>
    /// </remarks>
    [Fact]
    public void Die_Aufklappmarke_der_Importgruppe_traegt_ein_Paar()
    {
        var marke = Regex.Match(
            Schirm("Pages", "Import.razor"),
            @"<span class=""import-group-mark""[^>]*>(.*?)</span>",
            RegexOptions.Singleline);

        Assert.True(marke.Success, "Die Marke der Importgruppe ist nicht mehr zu finden.");

        var zeichen = Regex.Matches(marke.Groups[1].Value, @"""([^""]+)""")
            .Select(m => m.Groups[1].Value)
            .ToArray();

        Assert.True(zeichen.Length == 2,
            "Die Marke zeigt kein Paar, sondern "
            + (zeichen.Length == 0 ? "ein festes Zeichen" : $"{zeichen.Length} Zeichen")
            + $": {marke.Groups[1].Value.Trim()}");

        Assert.True(zeichen[0] != zeichen[1],
            $"Zugeklappt und aufgeklappt steht dasselbe da: {zeichen[0]}");
    }
}
