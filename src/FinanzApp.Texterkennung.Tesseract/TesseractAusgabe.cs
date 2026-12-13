using System.Globalization;

namespace FinanzApp.Texterkennung.Tesseract;

/// <summary>Ein erkanntes Wort samt Kasten, in der Form, die die API erwartet.</summary>
public sealed record Wort(int Zeile, string Text, double Links, double Rechts, double Oben, double Hoehe);

/// <summary>Was aus einer Tesseract-Tabelle zu holen war.</summary>
public sealed record Erkanntes(int Breite, int Hoehe, IReadOnlyList<Wort> Woerter);

/// <summary>
/// Liest die Tabelle, die Tesseract ausgibt.
/// </summary>
/// <remarks>
/// <para>Eine eigene Klasse und keine Zeilen im Hauptprogramm: So lässt sich das Lesen prüfen,
/// ohne Tesseract auf dem Rechner zu haben, auf dem die Prüfungen laufen.</para>
/// <para>Die Spalten: <c>level page block par line word left top width height conf text</c>.
/// Nur <c>level 5</c> ist ein Wort; die darüber beschreiben Blöcke, Absätze und Zeilen.
/// <c>level 1</c> trägt die Maße des ganzen Bildes.</para>
/// </remarks>
public static class TesseractAusgabe
{
    public static Erkanntes Lesen(string tabelle)
    {
        var woerter = new List<Wort>();
        var zeilennummern = new Dictionary<(int, int, int), int>();
        int breite = 0, hoehe = 0;

        foreach (var zeile in tabelle.Split('\n'))
        {
            var s = zeile.TrimEnd('\r').Split('\t');

            // Die Kopfzeile und alles Kurze fallen hier heraus: "level" ist keine Zahl.
            if (s.Length < 12 || !int.TryParse(s[0], out var stufe))
            {
                continue;
            }

            if (stufe == 1)
            {
                breite = Ganz(s[8]);
                hoehe = Ganz(s[9]);
                continue;
            }

            if (stufe != 5 || string.IsNullOrWhiteSpace(s[11]))
            {
                continue;
            }

            // Tesseract zählt die Zeile innerhalb ihres Absatzes und fängt in jedem Absatz
            // wieder bei eins an. Die API gruppiert aber nach dieser Zahl — zwei Absätze
            // nebeneinander ergäben sonst eine einzige Zeile aus zwei Spalten.
            var schluessel = (Ganz(s[2]), Ganz(s[3]), Ganz(s[4]));

            if (!zeilennummern.TryGetValue(schluessel, out var nummer))
            {
                nummer = zeilennummern.Count;
                zeilennummern[schluessel] = nummer;
            }

            double links = Ganz(s[6]);
            double oben = Ganz(s[7]);

            woerter.Add(new Wort(nummer, s[11].Trim(), links, links + Ganz(s[8]), oben, Ganz(s[9])));
        }

        return new Erkanntes(breite, hoehe, woerter);
    }

    /// <summary>
    /// Die Sprache, wie Tesseract sie nennt.
    /// </summary>
    /// <remarks>
    /// Die API gibt die Sprache des Papiers nach ISO mit zwei Buchstaben weiter, Tesseract
    /// will drei. Was nicht in der Liste steht, geht unverändert durch: Wer <c>nld</c> einträgt,
    /// meint Tesseract und soll nicht an einer Übersetzungstabelle scheitern.
    /// </remarks>
    public static string Sprache(string? zweibuchstabig) => zweibuchstabig?.ToLowerInvariant() switch
    {
        null or "" => "deu",
        "de" => "deu",
        "en" => "eng",
        "fr" => "fra",
        "it" => "ita",
        "es" => "spa",
        var andere => andere,
    };

    private static int Ganz(string wert)
        => int.TryParse(wert, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
}
