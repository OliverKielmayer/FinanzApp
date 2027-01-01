using System.Globalization;

namespace FinanzApp.Texterkennung.Tesseract;

/// <summary>Ein erkanntes Wort samt Kasten, in der Form, die die API erwartet.</summary>
public sealed record Wort(int Zeile, string Text, double Links, double Rechts, double Oben, double Hoehe);

/// <summary>Was aus einer Tesseract-Tabelle zu holen war.</summary>
/// <param name="Drehung">
/// Um wie viel Grad im Uhrzeigersinn das <em>Bild</em> zu drehen ist, damit es aufrecht steht:
/// 0, 90 oder 270. Die Wörter sind bereits gerade; diese Zahl sagt, was dem Bild dazu noch
/// fehlt. Wer beides wieder zusammenbringen will — etwa um ein PDF mit unsichtbarer
/// Textebene zu schreiben —, braucht sie, sonst stünde der Text quer zum Blatt.
/// </param>
public sealed record Erkanntes(
    int Breite,
    int Hoehe,
    IReadOnlyList<Wort> Woerter,
    int Drehung = 0);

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

        return Geradestellen(new Erkanntes(breite, hoehe, woerter));
    }

    /// <summary>Wie viele Wörter eine Zeile mindestens hat, bevor sie über die Lage mitentscheidet.</summary>
    /// <remarks>
    /// Zwei Wörter können zufällig untereinander stehen — eine Beschriftung und ihr Wert in
    /// einer Tabellenspalte tun das ständig. Erst ab drei ist der Verlauf einer Zeile eine
    /// Aussage über ihre Richtung.
    /// </remarks>
    private const int Mindestwoerter = 3;

    /// <summary>Um wie viel die eine Ausdehnung die andere übertreffen muss.</summary>
    /// <remarks>
    /// Eine waagrechte Zeile hat eine kleine senkrechte Ausdehnung und umgekehrt — aber nicht
    /// null: Buchstaben wie <c>g</c> und <c>Ä</c> verschieben den oberen Rand. Der Faktor hält
    /// die Grenze weit weg von diesem Rauschen. Und sie liegt in einer Kluft, nicht in einem
    /// Übergang: Über alle eingescannten Blätter der Ablage gerechnet — mehrere tausend Zeilen
    /// — lag keine einzige dazwischen. Jede war entweder eindeutig waagrecht oder eindeutig
    /// senkrecht.
    /// </remarks>
    private const double Laengsfaktor = 2.0;

    /// <summary>Wie viele Zeilen sich einig sein müssen, bevor das Blatt als quer gilt.</summary>
    /// <remarks>
    /// Eine einzelne Zeile kann aus zwei Spaltenresten bestehen, die zufällig untereinander
    /// stehen. Zwei voneinander unabhängige Zeilen tun das nicht — und mehr zu verlangen hieße,
    /// ein Blatt mit wenig Text gar nicht mehr geradestellen zu können. Die Mehrheitsregel
    /// darunter trägt den Rest: Gibt es ebenso viele waagrechte Zeilen, entscheidet nichts.
    /// </remarks>
    private const int Mindestzeilen = 2;

    /// <summary>Wie die Kästen zum erkannten Text stehen.</summary>
    public enum BoxOrientation
    {
        /// <summary>Die Zeilen laufen waagrecht — nichts zu tun.</summary>
        Upright,

        /// <summary>Die Zeile läuft im Bild nach oben; das Blatt liegt auf der linken Seite.</summary>
        ReadsUp,

        /// <summary>Die Zeile läuft im Bild nach unten; das Blatt liegt auf der rechten Seite.</summary>
        ReadsDown,
    }

    /// <summary>
    /// Wie die Kästen zum Text stehen.
    /// </summary>
    /// <remarks>
    /// <para>Entschieden wird an den Zeilen, die Tesseract selbst gebildet hat: Eine Zeile, deren
    /// Wörter im Bild <em>untereinander</em> stehen statt nebeneinander, gehört zu einem quer
    /// liegenden Blatt.</para>
    /// <para>Die Richtung sagt, auf welcher Seite das Blatt liegt: Läuft die Zeile im Bild nach
    /// oben, ist das Blatt nach links gekippt, sonst nach rechts. Entschieden wird an der
    /// Mehrheit der Zeilen und nicht an einer — eine einzelne kann aus zwei Spaltenresten
    /// bestehen.</para>
    /// </remarks>
    public static BoxOrientation Lage(Erkanntes erkannt)
    {
        int senkrecht = 0, waagrecht = 0, runter = 0;

        foreach (var zeile in erkannt.Woerter.GroupBy(w => w.Zeile))
        {
            var w = zeile.ToList();

            if (w.Count < Mindestwoerter)
            {
                continue;
            }

            var quer = w.Max(x => x.Links) - w.Min(x => x.Links);
            var hoch = w.Max(x => x.Oben) - w.Min(x => x.Oben);

            if (hoch > quer * Laengsfaktor)
            {
                senkrecht++;

                // Die Liste steht in LESEREIHENFOLGE und nicht nach dem Bild sortiert:
                // Tesseract gibt die Wörter einer Zeile nach ihrer Wortnummer aus, und die
                // zählt so, wie man die Zeile liest. Genau deshalb sagt das erste gegen das
                // letzte Wort, wohin die Leserichtung im Bild zeigt.
                if (w[^1].Oben > w[0].Oben)
                {
                    runter++;
                }
            }
            else if (quer > hoch * Laengsfaktor)
            {
                waagrecht++;
            }
        }

        if (senkrecht < Mindestzeilen || senkrecht <= waagrecht)
        {
            return BoxOrientation.Upright;
        }

        return runter * 2 > senkrecht ? BoxOrientation.ReadsDown : BoxOrientation.ReadsUp;
    }

    /// <summary>
    /// Dreht die Kästen mit, wenn das Blatt quer lag.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum das überhaupt nötig ist.</b> Mit Ausrichtungserkennung liest Tesseract ein
    /// quer liegendes Blatt richtig — die Wörter stimmen und stehen in der richtigen Reihenfolge.
    /// Die <em>Kästen</em> meldet es aber im ursprünglichen Bild: Die Wörter einer Zeile stehen
    /// darin untereinander, und ein Wort ist schmal und hoch statt breit und niedrig.</para>
    /// <para><b>Und das würde alles wieder zerstören.</b> Die Anwendung baut aus den Kästen
    /// eigene Zeilen — nach der Höhenmitte gruppiert, von links nach rechts sortiert. Das ist
    /// ihr ganzer Sinn: Ab dort unterscheidet nichts mehr ein Foto von einer Textebene. Mit
    /// ungedrehten Kästen zerfällt jede Zeile in Dutzende, und eine Beschriftung steht wieder
    /// nicht bei ihrem Wert. Nachgemessen an den beiden Handyaufnahmen: Ohne diesen Schritt
    /// liest der Seitenmodus allein keinen einzigen Wert mehr als vorher.</para>
    /// <para><b>Die Abbildung.</b> Liegt das Blatt auf der linken Seite, läuft die Leserichtung
    /// im Bild nach oben; die Seitenbreite ist dann die Bildhöhe. Liegt es auf der rechten,
    /// läuft sie nach unten und die Seite ist an der anderen Achse gespiegelt. Die Wortbreite
    /// wird in beiden Fällen zur Zeilenhöhe und umgekehrt.</para>
    /// </remarks>
    public static Erkanntes Geradestellen(Erkanntes erkannt)
    {
        var lage = Lage(erkannt);

        if (lage == BoxOrientation.Upright)
        {
            return erkannt;
        }

        var w = erkannt.Breite;
        var h = erkannt.Hoehe;

        var gedreht = erkannt.Woerter.Select(wort => lage == BoxOrientation.ReadsUp
            ? wort with
            {
                Links = h - (wort.Oben + wort.Hoehe),
                Rechts = h - wort.Oben,
                Oben = wort.Links,
                Hoehe = wort.Rechts - wort.Links,
            }
            : wort with
            {
                Links = wort.Oben,
                Rechts = wort.Oben + wort.Hoehe,
                Oben = w - wort.Rechts,
                Hoehe = wort.Rechts - wort.Links,
            }).ToList();

        // Liegt das Blatt auf der linken Seite, läuft die Leserichtung im Bild nach oben; das
        // Bild muss im Uhrzeigersinn gedreht werden. Auf der rechten Seite gegen ihn, was ein
        // Anzeigeprogramm als 270 liest — PDF kennt keine negativen Winkel.
        var drehung = lage == BoxOrientation.ReadsUp ? 90 : 270;

        return new Erkanntes(h, w, gedreht, drehung);
    }

    /// <summary>Wie viele Buchstaben der Fang mindestens braucht, bevor die Quote etwas heißt.</summary>
    /// <remarks>
    /// Drei Zeichen Kauderwelsch ergeben jede Quote, die man haben will. Unterhalb dieser Grenze
    /// entscheidet die Regel nicht — lieber kein zweiter Lauf als einer auf Verdacht aus Rauschen.
    /// </remarks>
    private const int Mindestfang = 50;

    /// <summary>Ab diesem Anteil gilt ein Fang als verdreht.</summary>
    /// <remarks>
    /// Über dem ganzen Belegbestand gemessen liegt der Anteil normalerweise weit darunter, und
    /// die Blätter darüber waren durchweg verdreht; dazwischen klafft eine breite Lücke, in der
    /// diese Grenze liegt. Sie ist bewusst nicht knapp gesetzt: Ein zweiter Lauf zu viel kostet
    /// Zeit, ein zweiter Lauf zu wenig lässt ein Blatt für immer unlesbar.
    /// </remarks>
    private const double Verdrehtschwelle = 0.03;

    /// <summary>
    /// Ob dieser Fang nach einem Blatt aussieht, das auf dem Kopf stand.
    /// </summary>
    /// <remarks>
    /// <para>Tesseract bekommt ohne weitere Angabe <c>--psm 3</c>: Seitenaufteilung ja,
    /// Ausrichtungserkennung ausdrücklich nein. Ein um 180 Grad gedrehtes Blatt liest es
    /// deshalb klaglos — und liefert Kauderwelsch, das wie Text aussieht. Kein Fehler, kein
    /// leerer Strom, nichts, woran der Aufrufer es merkte.</para>
    /// <para>Woran man es doch merkt: Beim Drehen wird aus <c>h</c> ein <c>y</c> und aus
    /// <c>b</c> ein <c>q</c>. Beide sind im Deutschen selten, ihre Vorlagen häufig — der Anteil
    /// von <c>y</c> und <c>q</c> an allen Buchstaben springt dadurch um eine Größenordnung.</para>
    /// <para>Warum nicht der Anteil erkennbarer Wörter: Der schlägt bei Laborwerten,
    /// Bestelltabellen und Nachträgen an, also überall dort, wo wenig zusammenhängender Text
    /// steht. Er fand die verdrehten Blätter nicht und meldete stattdessen die magersten.</para>
    /// </remarks>
    public static bool WirktVerdreht(Erkanntes erkannt)
    {
        int buchstaben = 0, verdaechtig = 0;

        foreach (var wort in erkannt.Woerter)
        {
            foreach (var z in wort.Text)
            {
                if (!char.IsLetter(z))
                {
                    continue;
                }

                buchstaben++;

                if (z is 'y' or 'Y' or 'q' or 'Q')
                {
                    verdaechtig++;
                }
            }
        }

        return buchstaben >= Mindestfang && (double)verdaechtig / buchstaben > Verdrehtschwelle;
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
