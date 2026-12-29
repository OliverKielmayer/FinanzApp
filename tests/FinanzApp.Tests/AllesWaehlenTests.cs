using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Haken fuer alles ueber der Buchungsliste — angebunden, und auch auf dem Telefon da.
/// </summary>
/// <remarks>
/// <para><b>Der erste Fehler, gegen den das steht.</b> <c>ToggleAll</c> und
/// <c>AllSelected</c> standen fertig in <c>Accounts.razor</c> und wurden von nirgendwo
/// aufgerufen — die Funktion war ganz da, nur das Kaestchen fehlte. Der Bau schweigt
/// darueber, denn eine Methode, die niemand ruft, ist kein Fehler. Aufgefallen ist es erst,
/// als jemand eine Stapelvergabe machen wollte und Haken fuer Haken setzen musste.</para>
/// <para><b>Der zweite.</b> <c>.tx-check</c> traegt ausserhalb jeder Medienabfrage ein
/// <c>display: none</c>; erst ab Tablet schaltet eine zweite Regel es ein. Eine Kopfzeile,
/// die diese Regel nicht ueberbietet, waere auf dem Telefon unsichtbar — und dort gibt es
/// keine Zeilenkaestchen, also gar keinen Weg zur Stapelvergabe. Genau deshalb weicht sie
/// hier von der Belegliste ab, wo die gleichnamige Zeile am Telefon ausgeschaltet ist.</para>
/// <para><b>Der dritte.</b> „Alle wählen" waehlt nur das Geladene. Steht die Zahl der nicht
/// erreichten Treffer nicht vor dem Griff, verspricht die Beschriftung mehr, als der Griff
/// einloest.</para>
/// <para>Was hier NICHT geprueft wird: dass die Zeilenkaestchen am Telefon aus bleiben, ist
/// eine eigene Pruefung weiter unten — die Abweichung soll schmal bleiben und nicht
/// versehentlich die ganze Spalte einschalten.</para>
/// </remarks>
public sealed class AllesWaehlenTests
{
    private static string Schirm()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Pages", "Accounts.razor"));

    private static string Blatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    /// <summary>Kommentare weg: Ein Beispiel darin ist keine Regel.</summary>
    private static string OhneKommentare(string css)
        => Regex.Replace(css, @"/\*.*?\*/", " ", RegexOptions.Singleline);

    /// <summary>
    /// Das Blatt ohne jede Medienabfrage — also das, was auf dem Telefon gilt.
    /// </summary>
    /// <remarks>
    /// Ganze Bloecke werden herausgeschnitten statt mitgezaehlt. Der erste Anlauf zaehlte
    /// Klammern mit und hielt die Tablet-Regel fuer eine ohne Abfrage; ein Schnitt ueber
    /// die passende Klammer kann sich darin nicht vertun.
    /// </remarks>
    private static string OhneMedienabfragen(string css)
    {
        var gesammelt = new System.Text.StringBuilder();
        var i = 0;

        while (i < css.Length)
        {
            var at = css.IndexOf("@media", i, StringComparison.Ordinal);

            if (at < 0)
            {
                gesammelt.Append(css, i, css.Length - i);
                break;
            }

            gesammelt.Append(css, i, at - i);

            var offen = css.IndexOf('{', at);
            if (offen < 0)
            {
                break;
            }

            var tiefe = 1;
            var k = offen + 1;

            while (k < css.Length && tiefe > 0)
            {
                if (css[k] == '{')
                {
                    tiefe++;
                }
                else if (css[k] == '}')
                {
                    tiefe--;
                }

                k++;
            }

            i = k;
        }

        return gesammelt.ToString();
    }

    /// <summary>Jede Regel des uebergebenen Blattstuecks als Paar aus Waehler und Rumpf.</summary>
    private static List<(string Waehler, string Rumpf)> Regeln(string css)
        => Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")
            .Select(m => (m.Groups[1].Value.Trim(), m.Groups[2].Value))
            .ToList();

    /// <summary>
    /// Ob ein Rumpf <c>display</c> auf etwas anderes als <c>none</c> setzt.
    /// </summary>
    /// <remarks>
    /// Mit dem Wert verglichen und nicht per <c>(?!none)</c> geprueft: Der Lookahead stand
    /// nach <c>\s*</c>, und das darf beim Zuruecksetzen leer bleiben — dann sass er auf dem
    /// Leerzeichen vor <c>none</c> und meldete Erfolg. <c>display: none</c> galt damit als
    /// eingeschaltet.
    /// </remarks>
    private static bool SchaltetEin(string rumpf)
        => Regex.Matches(rumpf, @"display\s*:\s*([a-zA-Z-]+)")
            .Any(m => !string.Equals(m.Groups[1].Value, "none", StringComparison.Ordinal));

    [Fact]
    public void Der_Haken_fuer_alles_haengt_an_der_Methode()
    {
        var schirm = Schirm();

        Assert.Contains("checked=\"@AllSelected\"", schirm, StringComparison.Ordinal);
        Assert.Contains("@onchange=\"ToggleAll\"", schirm, StringComparison.Ordinal);
    }

    [Fact]
    public void Die_Kopfzeile_traegt_die_Hausklassen()
    {
        var schirm = Schirm();

        // Zwei Klassen und nicht eine: siehe die Begruendung im Stilblatt.
        Assert.Contains("class=\"tx-line tx-line-head\"", schirm, StringComparison.Ordinal);
        Assert.Contains("<span class=\"tx-check\">", schirm, StringComparison.Ordinal);
    }

    [Fact]
    public void Das_Kaestchen_der_Kopfzeile_steht_auch_auf_dem_Telefon()
    {
        var regeln = Regeln(OhneMedienabfragen(OhneKommentare(Blatt())));

        var schaltet = regeln.Any(r =>
            r.Waehler.Contains(".tx-line-head", StringComparison.Ordinal)
            && r.Waehler.Contains(".tx-check", StringComparison.Ordinal)
            && SchaltetEin(r.Rumpf));

        Assert.True(schaltet,
            "Ohne eine Regel ausserhalb jeder Medienabfrage bleibt das Kaestchen der "
            + "Kopfzeile auf dem Telefon unsichtbar — und dort ist es der einzige Weg zur "
            + "Stapelvergabe.");
    }

    [Fact]
    public void Die_Zeilenkaestchen_bleiben_auf_dem_Telefon_aus()
    {
        var regeln = Regeln(OhneMedienabfragen(OhneKommentare(Blatt())));

        // Wer `.tx-check` ausserhalb der Medienabfrage sichtbar macht, muss es auf die
        // Kopfzeile einschraenken. Sonst steht am Telefon vor jeder Buchung ein Kaestchen,
        // und die Spalte dafuer ist dort gar nicht vorgesehen.
        var breit = regeln.Where(r =>
                r.Waehler.Contains(".tx-check", StringComparison.Ordinal)
                && SchaltetEin(r.Rumpf)
                && !r.Waehler.Contains(".tx-line-head", StringComparison.Ordinal))
            .Select(r => r.Waehler)
            .ToList();

        Assert.True(breit.Count == 0,
            "Diese Waehler schalten die Zeilenkaestchen schon auf dem Telefon ein: "
            + string.Join(" | ", breit));
    }

    [Fact]
    public void Der_Haken_sagt_vorher_was_er_nicht_erreicht()
    {
        var schirm = Schirm();

        Assert.Contains("NotLoaded", schirm, StringComparison.Ordinal);
        Assert.Contains("@NotLoadedNote", schirm, StringComparison.Ordinal);

        // Die Zahl steht in der Kopfzeile, nicht erst in der Rueckmeldung danach.
        var kopf = schirm.IndexOf("tx-line-head", StringComparison.Ordinal);
        var hinweis = schirm.IndexOf("@NotLoadedNote", StringComparison.Ordinal);
        var liste = schirm.IndexOf("class=\"tx-days\"", StringComparison.Ordinal);

        Assert.True(kopf >= 0 && hinweis > kopf && hinweis < liste,
            "Der Hinweis gehoert in die Kopfzeile und damit vor die Liste.");
    }

    [Fact]
    public void Die_Mehrzahl_stimmt()
    {
        var schirm = Schirm();

        Assert.Contains("Eine weitere Buchung steht", schirm, StringComparison.Ordinal);
        Assert.Contains("weitere Buchungen stehen", schirm, StringComparison.Ordinal);
    }
}
