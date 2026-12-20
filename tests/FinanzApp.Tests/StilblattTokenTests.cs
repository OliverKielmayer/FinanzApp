using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Jeder Token, den ein Stilblatt benutzt, ist auch definiert.
/// </summary>
/// <remarks>
/// <para>Ein <c>var(--gibts-nicht)</c> ist in CSS kein Fehler. Die Deklaration wird
/// stillschweigend ungültig, die Eigenschaft fällt auf ihren Anfangswert zurück, und die
/// Seite lädt ohne eine Zeile im Protokoll.</para>
/// <para><b>Was das angerichtet hatte.</b> Am 11.12.2026 benutzten die Stilblätter drei
/// Token, die es nirgends gab. Die Kopfzeile des Kalenders und die Tage der Nachbarmonate
/// standen dadurch ganz ohne Fläche; weil das Gitter seine Linien über einen farbigen Grund
/// mit Lücken zieht, schien diese Farbe durch sie hindurch. Sie traten damit <em>hervor</em>,
/// obwohl der Kommentar daneben versprach, sie träten zurück. Die Rettungsschlüssel standen
/// in Proportionalschrift, wo gleiche Schrittweite die Null vom O trennen sollte. Monatelang,
/// ohne eine einzige Fehlermeldung.</para>
/// <para>Eine solche Prüfung ist nur so viel wert wie ihre Reichweite: Sie liest beide
/// Stilblätter, nicht nur das eine, in dem die Token stehen.</para>
/// </remarks>
public sealed class StilblattTokenTests
{
    private static readonly string[] Blaetter = ["industry.css", "app.css"];

    private static string Lies(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", name));

    /// <summary>Alles, was irgendwo als <c>--name:</c> deklariert wird.</summary>
    private static HashSet<string> Definierte()
    {
        var namen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var blatt in Blaetter)
        {
            foreach (Match m in Regex.Matches(Lies(blatt), @"(?m)^\s*(--[a-z0-9-]+)\s*:"))
            {
                namen.Add(m.Groups[1].Value);
            }
        }

        return namen;
    }

    /// <summary>Jede Stelle, an der ein Token gelesen wird, mit und ohne Ersatzwert.</summary>
    private static List<(string Blatt, string Token, bool MitErsatz)> Benutzte()
    {
        var stellen = new List<(string, string, bool)>();

        foreach (var blatt in Blaetter)
        {
            foreach (Match m in Regex.Matches(Lies(blatt), @"var\(\s*(--[a-z0-9-]+)\s*(,)?"))
            {
                stellen.Add((blatt, m.Groups[1].Value, m.Groups[2].Success));
            }
        }

        return stellen;
    }

    /// <summary>Kein Stilblatt liest einen Token, den es nicht gibt.</summary>
    /// <remarks>
    /// Auch ein Ersatzwert rettet das nicht: Er verdeckt den fehlenden Token nur. Wer ihn
    /// später doch anlegt, ändert damit unbemerkt das Aussehen einer Stelle, die seit Monaten
    /// von ihrem Ersatzwert lebt — und niemand sucht den Grund im neuen Token.
    /// </remarks>
    [Fact]
    public void Kein_Stilblatt_liest_einen_Token_den_es_nicht_gibt()
    {
        var definiert = Definierte();
        var stellen = Benutzte();

        // Ohne Untergrenze wäre diese Prüfung über einem leeren Stilblatt grün.
        Assert.True(stellen.Count > 500, $"Nur {stellen.Count} Token-Lesungen gefunden.");

        var geister = stellen
            .Where(s => !definiert.Contains(s.Token))
            .Select(s => $"{s.Token} in {s.Blatt}"
                         + (s.MitErsatz ? " (mit Ersatzwert, aber trotzdem ein Geist)" : string.Empty))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(geister.Count == 0, "Token ohne Definition: " + string.Join("; ", geister));
    }

    /// <summary>
    /// Die vier Stellen, an denen es geklemmt hat, haben wieder eine Fläche.
    /// </summary>
    /// <remarks>
    /// Die Prüfung darüber fängt den allgemeinen Fall. Diese hier nennt die Stellen beim
    /// Namen, damit eine Umbenennung des Tokens nicht wieder genau hier landet — und damit
    /// beim Lesen sichtbar bleibt, worum es ging.
    /// </remarks>
    [Theory]
    [InlineData(".cal-head")]
    [InlineData(".cal-day.aussen")]
    [InlineData(".schluessel")]
    [InlineData(".rights-panel")]
    public void Die_eingelassenen_Flaechen_haben_einen_Grund(string klasse)
    {
        var rumpf = Rumpf("app.css", klasse);

        Assert.Contains("background:", rumpf);
        Assert.DoesNotContain("transparent", rumpf);
    }

    /// <summary>Die Kennungen stehen in gleicher Schrittweite.</summary>
    /// <remarks>
    /// Rettungsschlüssel werden abgetippt, meist unter Druck. In Proportionalschrift sind
    /// Null und O kaum zu trennen, Eins und kleines L gar nicht.
    /// </remarks>
    [Theory]
    [InlineData(".schluessel")]
    [InlineData(".camt-element")]
    public void Abzutippendes_steht_in_gleicher_Schrittweite(string klasse)
        => Assert.Contains("font-family: var(--font-mono)", Rumpf("app.css", klasse));

    /// <summary>
    /// Kein Klassenname steht zweimal mit verschiedener Gestalt im Blatt.
    /// </summary>
    /// <remarks>
    /// <para><b>Was das angerichtet hatte.</b> <c>.report-line</c> hiess zweierlei: oben die
    /// Knopfzeile der Auswertungen (<c>display: flex</c>, Abstand 8) und weiter unten die
    /// gezeichnete Verlaufslinie einer Police (<c>display: block</c>, Hoehe 72). Bei gleicher
    /// Staerke gilt die spaetere — also standen beide Knopfzeilen der Auswertungen als
    /// 72 Pixel hohe Bloecke da, ohne Abstand zwischen ihren Knoepfen. Monatelang, und nichts
    /// meldete sich: Kein Werkzeug haelt es fuer einen Fehler, wenn eine Regel die andere
    /// verdeckt. Dasselbe lag bei <c>.import-row</c> (flex, dann grid), dort folgenlos, weil
    /// jede benutzte Zeile ohnehin einen Zusatz trug.</para>
    /// <para>Gefunden wurde es nur, weil am Bildschirm nachgemessen wurde, warum zwischen
    /// zwei Knoepfen drei Pixel standen statt der acht aus der Regel. Gemessen worden war
    /// eine Regel, die gar nicht galt — der teuerste Fehler beim Nachmessen.</para>
    /// <para>Gelesen werden nur Regeln der obersten Ebene und nur einfache Klassenselektoren:
    /// In einem <c>@@media</c>-Block ist ein zweites <c>display</c> gerade der Sinn der Sache,
    /// und <c>.import-row.plain</c> ist absichtlich etwas anderes als <c>.import-row</c>.</para>
    /// <para>Beide Blaetter zusammen und in der Reihenfolge, in der die Seite sie laedt:
    /// Eine Klasse, die in industry.css steht und in app.css noch einmal, verdeckt sich
    /// genauso wie zwei Regeln im selben Blatt.</para>
    /// </remarks>
    [Fact]
    public void Kein_Klassenname_traegt_zwei_Gestalten()
    {
        var gesehen = new Dictionary<string, (string Wert, string Blatt)>(StringComparer.Ordinal);
        var doppelt = new List<string>();
        var regeln = 0;

        foreach (var (blatt, selektor, koerper) in AlleObersteRegeln())
        {
            var gestalt = Regex.Match(koerper, @"(?m)^\s*display\s*:\s*([^;]+);");
            if (!gestalt.Success) { continue; }

            foreach (var einzel in selektor.Split(','))
            {
                var m = Regex.Match(einzel.Trim(), @"^\.([a-z][a-z0-9-]*)$");
                if (!m.Success) { continue; }

                regeln++;
                var name = m.Groups[1].Value;
                var wert = gestalt.Groups[1].Value.Trim();

                if (gesehen.TryGetValue(name, out var frueher))
                {
                    if (!string.Equals(frueher.Wert, wert, StringComparison.Ordinal))
                    {
                        doppelt.Add($".{name}: {frueher.Blatt} {frueher.Wert}, dann {blatt} {wert}");
                    }
                }
                else
                {
                    gesehen[name] = (wert, blatt);
                }
            }
        }

        // Ohne Mindestfang ginge ein Leser, der nichts mehr findet, als „alles in Ordnung"
        // durch — derselbe Fehlschluss wie bei den leeren Flaechen.
        Assert.True(regeln >= 50, $"Nur {regeln} Gestaltregeln gelesen — der Griff greift nicht mehr.");

        Assert.True(doppelt.Count == 0,
            "Eine spaetere Regel verdeckt eine fruehere: " + string.Join(" | ", doppelt));
    }

    /// <summary>Alle obersten Regeln beider Blaetter, in der Ladereihenfolge der Seite.</summary>
    private static IEnumerable<(string Blatt, string Selektor, string Koerper)> AlleObersteRegeln()
    {
        foreach (var blatt in Blaetter)
        {
            foreach (var (selektor, koerper) in ObersteRegeln(blatt))
            {
                yield return (blatt, selektor, koerper);
            }
        }
    }

    /// <summary>Selektor und Rumpf jeder Regel, die in keinem <c>@@media</c>-Block steht.</summary>
    private static IEnumerable<(string Selektor, string Koerper)> ObersteRegeln(string blatt)
    {
        var text = Regex.Replace(Lies(blatt), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        var oben = new System.Text.StringBuilder();

        for (var i = 0; i < text.Length;)
        {
            if (text[i] == '@' && Regex.IsMatch(text[i..], @"^@(media|supports|container|print)\b"))
            {
                var auf = text.IndexOf('{', i);
                if (auf < 0) { break; }

                var tiefe = 1;
                var k = auf + 1;
                while (k < text.Length && tiefe > 0)
                {
                    if (text[k] == '{') { tiefe++; }
                    else if (text[k] == '}') { tiefe--; }
                    k++;
                }

                i = k;
                continue;
            }

            oben.Append(text[i]);
            i++;
        }

        foreach (Match m in Regex.Matches(oben.ToString(), @"([^{}]+)\{([^{}]*)\}"))
        {
            yield return (m.Groups[1].Value.Trim(), m.Groups[2].Value);
        }
    }

    /// <summary>Der Rumpf der ersten Regel mit genau diesem Selektor.</summary>
    private static string Rumpf(string blatt, string selektor)
    {
        var m = Regex.Match(
            Lies(blatt),
            @"(?m)^" + Regex.Escape(selektor) + @"\s*\{([^}]*)\}");

        Assert.True(m.Success, $"Keine Regel für {selektor} in {blatt}.");
        return m.Groups[1].Value;
    }
}
