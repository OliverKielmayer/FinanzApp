using System.Globalization;

namespace FinanzApp.Shared.Formatting;

/// <summary>
/// Deutsche Darstellung von Geldbeträgen, Prozentwerten und Daten.
/// </summary>
/// <remarks>
/// Die Zahlenformate sind hier explizit definiert statt über <c>CultureInfo("de-DE")</c> aufgelöst.
/// Damit liefert der WebAssembly-Client dieselbe Ausgabe wie der Server, unabhängig davon, welche
/// ICU-Daten der Browser lädt oder welche Sprache im Betriebssystem eingestellt ist.
/// </remarks>
public static class GermanFormat
{
    /// <summary>Typografisches Minus (U+2212), nicht der Bindestrich.</summary>
    public const string Minus = "\u2212";

    /// <summary>Geschütztes Leerzeichen zwischen Zahl und Einheit.</summary>
    public const string Nbsp = "\u00a0";

    /// <summary>Platzhalter, wenn die Beträge-Maske aktiv ist.</summary>
    public const string Masked = "••••••";

    private static readonly NumberFormatInfo Numbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NumberGroupSizes = [3],
        NumberNegativePattern = 1,
    };

    private static readonly string[] MonthsShort =
        ["JAN", "FEB", "MRZ", "APR", "MAI", "JUN", "JUL", "AUG", "SEP", "OKT", "NOV", "DEZ"];

    /// <summary>Betrag mit zwei Nachkommastellen: <c>1.234,56 €</c>.</summary>
    public static string Euro(decimal value, bool withPlusSign = false)
        => Sign(value, withPlusSign) + Math.Abs(value).ToString("N2", Numbers) + Nbsp + "€";

    /// <summary>Betrag ohne Nachkommastellen: <c>1.234 €</c>.</summary>
    public static string EuroRounded(decimal value, bool withPlusSign = false)
        => Sign(value, withPlusSign) + Math.Abs(value).ToString("N0", Numbers) + Nbsp + "€";

    /// <summary>Reine Zahl mit zwei Nachkommastellen, ohne Währung: <c>1.234,56</c>.</summary>
    public static string Decimal2(decimal value) => value.ToString("N2", Numbers);

    /// <summary>
    /// Eine Zahl mit fester Stellenzahl und <em>ohne</em> Einheit.
    /// </summary>
    /// <remarks>
    /// <see cref="Euro"/> und <see cref="Price"/> hängen das Eurozeichen an. Eine
    /// Vertragskennzahl trägt ihre eigene Einheit — „€/kWh“, „kWh“ —, und zwei Zeichen in
    /// einer Zeile wären eines zu viel.
    /// </remarks>
    public static string Decimals(decimal value, int decimals)
        => value.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), Numbers);

    /// <summary>
    /// Ein Wertpapierkurs: mindestens zwei, höchstens vier Nachkommastellen.
    /// </summary>
    /// <remarks>
    /// Broker rechnen mit mehr als zwei — 89,238 auf 89,24 zu runden hieße, dass Stück × Kurs
    /// nicht mehr den Wert ergibt, der in derselben Zeile steht.
    /// </remarks>
    public static string Price(decimal value)
        => value.ToString("#,##0.00##", Numbers) + Nbsp + "€";

    /// <summary>Stückzahl: ganze Zahlen ohne Nachkommastellen, Bruchteile mit so vielen wie nötig.</summary>
    public static string Quantity(decimal value)
        => value == Math.Truncate(value)
            ? value.ToString("N0", Numbers)
            : value.ToString("#,##0.####", Numbers);

    /// <summary>Prozentwert: <c>31 %</c> bzw. <c>+11,4 %</c>.</summary>
    public static string Percent(decimal value, int decimals = 0, bool withPlusSign = false)
        => Sign(value, withPlusSign) + Math.Abs(value).ToString("N" + decimals, Numbers) + Nbsp + "%";

    /// <summary>Datum <c>22.08.2026</c>.</summary>
    public static string Date(DateOnly value) => value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>Kurzdatum <c>22.08</c> für die Buchungsliste.</summary>
    public static string DateShort(DateOnly value) => value.ToString("dd.MM", CultureInfo.InvariantCulture);

    /// <summary>Zeitstempel <c>22.08.2026, 17:35</c> für Kursstände.</summary>
    public static string DateTime(DateTime value) => value.ToString("dd.MM.yyyy, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Wie lange etwas her ist — in Worten, solange es sich lohnt.
    /// </summary>
    /// <remarks>
    /// <para>„Gestern“ sagt sofort, was „12.12.“ erst nach einer Rechnung sagt. Ab einer Woche
    /// kippt es, denn „vor sechs Tagen“ ist seinerseits eine Rechenaufgabe.</para>
    /// <para>Die Regel stand bis zum 14.12.2026 im Startbildschirm und war von dort nicht zu
    /// erreichen, ohne eine Seite aus einer anderen aufzurufen. Sie steht hier, weil eine
    /// zweite Abschrift derselben Staffelung eines Tages auseinanderläuft — und zwar still,
    /// denn beide Fassungen sehen für sich richtig aus.</para>
    /// </remarks>
    public static string Wann(DateOnly tag, DateOnly? heute = null)
    {
        var jetzt = heute ?? DateOnly.FromDateTime(System.DateTime.Now);
        var tage = jetzt.DayNumber - tag.DayNumber;

        return tage switch
        {
            0 => "Heute",
            1 => "Gestern",
            > 1 and < 7 => $"vor {tage} Tagen",
            _ => Date(tag),
        };
    }

    /// <summary>
    /// Dasselbe zum Anhängen hinter ein Wort: „angelegt heute“.
    /// </summary>
    /// <remarks>
    /// <b>Nur der erste Buchstabe.</b> Das ganze Wort kleinzuschreiben machte aus „vor 3 Tagen“
    /// ein „vor 3 tagen“ — im Deutschen ist das falsch, und ein Datum hat gar keinen
    /// Großbuchstaben, an dem sich etwas ändern ließe. Eine zweite Staffelung mit kleinen
    /// Wörtern wäre die Regel ein zweites Mal; hier ist es dieselbe, einmal angefasst.
    /// </remarks>
    public static string WannKlein(DateOnly tag, DateOnly? heute = null)
    {
        var wort = Wann(tag, heute);
        return char.IsUpper(wort[0]) ? char.ToLowerInvariant(wort[0]) + wort[1..] : wort;
    }

    /// <summary>Eine Anzahl mit ihrem Hauptwort: „1 Tag", „5 Tage".</summary>
    /// <remarks>
    /// <para>Die Zahl kommt mit heraus. Gäbe die Methode nur das Wort zurück, stünde an jeder
    /// Stelle dieselbe Zahl zweimal im Satz — einmal zum Beugen, einmal zum Anzeigen — und das
    /// erste Versehen schriebe „noch Tage".</para>
    /// <para><b>Zwei Fälle, zwei Namen.</b> Jede Methode heißt wie die Mehrzahl, die sie
    /// liefert: <see cref="Tage"/> für „noch 5 Tage", <see cref="Tagen"/> für „in 5 Tagen".
    /// Nach „in", „seit" und „vor" steht der Wemfall, sonst der Werfall. Eine einzige Methode
    /// für beides schriebe an der Hälfte der Stellen falsches Deutsch — und zwar still, denn
    /// bei jeder Zahl außer eins liest sich beides richtig.</para>
    /// <para>Es gibt keine Methode für den Wemfall der Jahre und keine für Minuten oder
    /// Stunden. Sie kämen an keiner Stelle vor, und eine Form, die niemand ruft, ist nicht
    /// geprüft.</para>
    /// </remarks>
    public static string Tage(int anzahl) => anzahl == 1 ? "1 Tag" : $"{anzahl} Tage";

    /// <summary>Wemfall dazu: „in 1 Tag", „in 5 Tagen".</summary>
    public static string Tagen(int anzahl) => anzahl == 1 ? "1 Tag" : $"{anzahl} Tagen";

    /// <summary>„1 Monat", „5 Monate".</summary>
    public static string Monate(int anzahl) => anzahl == 1 ? "1 Monat" : $"{anzahl} Monate";

    /// <summary>Wemfall dazu: „seit 1 Monat", „seit 5 Monaten".</summary>
    public static string Monaten(int anzahl) => anzahl == 1 ? "1 Monat" : $"{anzahl} Monaten";

    /// <summary>„1 Jahr", „5 Jahre".</summary>
    public static string Jahre(int anzahl) => anzahl == 1 ? "1 Jahr" : $"{anzahl} Jahre";

    /// <summary>Monat <c>09/2026</c> für den Tilgungsplan.</summary>
    public static string MonthYear(DateOnly value) => value.ToString("MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>Achsenbeschriftung <c>AUG 26</c>.</summary>
    public static string MonthAxis(DateOnly value)
        => MonthsShort[value.Month - 1] + " " + (value.Year % 100).ToString("00", CultureInfo.InvariantCulture);

    /// <summary>
    /// Monatsname in Kurzform: <c>DEZ</c>. Für Beschriftungen, denen die volle Breite
    /// fehlt — auf einem Telefon von dreihundertzwanzig Pixeln braucht
    /// „Übrig · September“ mehr Platz, als die Kachel hat.
    /// </summary>
    public static string MonthShort(int month) => MonthsShort[month - 1];

    /// <summary>Voller Monatsname für Überschriften wie „Budgets August“.</summary>
    public static string MonthName(int month) => month switch
    {
        1 => "Januar", 2 => "Februar", 3 => "März", 4 => "April",
        5 => "Mai", 6 => "Juni", 7 => "Juli", 8 => "August",
        9 => "September", 10 => "Oktober", 11 => "November", 12 => "Dezember",
        _ => throw new ArgumentOutOfRangeException(nameof(month)),
    };

    /// <summary>
    /// Die Gegenrichtung: ein getippter Betrag, deutsch geschrieben oder mit Punkt.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum nicht <c>decimal.TryParse</c> mit <c>NumberStyles.Any</c>.</b> Das liest
    /// „412,50“ unter <c>InvariantCulture</c> als Tausendertrennung und gibt vierhunderttausend
    /// zurück — eine falsche Zahl, die genauso aussieht wie eine richtige. Mit der deutschen
    /// Kultur zu lesen hätte dasselbe Problem spiegelverkehrt, und im WebAssembly-Client hängt
    /// es zusätzlich davon ab, welche ICU-Daten der Browser geladen hat.</para>
    /// <para><b>Warum überhaupt.</b> Ein Feld mit <c>type="number"</c> weist „412,50“ ab und
    /// meldet einen leeren Wert: Die Zahl ist weg, ohne dass jemand etwas merkt. Die Geldfelder
    /// stehen darum auf Text, und dann muss jemand das Komma lesen. Vier Stellen in dieser
    /// Anwendung tun das heute jede für sich; neue hängen sich hier ein.</para>
    /// <para>Was <see cref="Decimal2"/> schreibt, liest diese Stelle zurück. Dass das gilt, ist
    /// gemessen — ohne das wäre eine aufgeschlagene Akte nach dem Speichern eine andere.</para>
    /// </remarks>
    public static decimal? Read(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var sauber = text.Trim()
            .Replace("€", string.Empty)
            .Replace(Nbsp, string.Empty)
            .Replace(" ", string.Empty)
            .Replace(Minus, "-");

        // Steht ein Komma da, ist es das Dezimaltrennzeichen und jeder Punkt gruppiert.
        // Ohne Komma trennt der Punkt — „412.50“ tippt, wer eine Tastatur ohne Komma hat
        // oder aus einer englischen Quelle kopiert.
        // Steht ein Komma da, ist es das Dezimaltrennzeichen und jeder Punkt gruppiert.
        // Ohne Komma trennt der Punkt — „412.50“ tippt, wer eine Tastatur ohne Komma hat
        // oder aus einer englischen Quelle kopiert.
        if (sauber.Contains(','))
        {
            sauber = sauber.Replace(".", string.Empty).Replace(',', '.');
        }

        return decimal.TryParse(
            sauber, NumberStyles.Number, CultureInfo.InvariantCulture, out var wert)
            ? wert
            : null;
    }

    private static string Sign(decimal value, bool withPlusSign)
        => value < 0 ? Minus : withPlusSign ? "+" : string.Empty;
}
