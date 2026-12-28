using System.Text.RegularExpressions;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Findet die Bestellnummer eines Versandhändlers in Belegtext und Verwendungszweck.
/// </summary>
/// <remarks>
/// <para><b>Warum das lohnt.</b> Ein Versandhändler schreibt dieselbe Bestellnummer auf die
/// Rechnung und in den Verwendungszweck der Lastschrift. Das ist ein Beweis und keine
/// Vermutung: Beträge und Daten treffen sich zufällig, eine siebzehnstellige Nummer nicht.
/// Für Amazon gibt es keine Schnittstelle zu den eigenen Bestellungen — die Nummer ersetzt
/// sie.</para>
/// <para><b>Die Form.</b> Drei Ziffern, sieben, sieben, mit Bindestrichen. Das ist Amazons
/// Schreibweise und die einzige hier geprüfte; andere Händler nummerieren anders, und ein
/// Muster zu erfinden, das niemand verwendet, brächte nur falsche Treffer. Weitere Formen
/// kommen dazu, wenn ein Beleg sie zeigt.</para>
/// <para><b>Warum nicht jede Zahl.</b> <see cref="PaymentMatching"/> sucht beliebige Kennungen
/// im Verwendungszweck, aber erst, nachdem der Betrag auf den Cent stimmt — die Nummer ist
/// dort nur die Bestätigung. Hier trägt sie allein, deshalb muss die Form eng sein. Eine
/// fünfstellige Zahl stünde irgendwann zufällig in einem anderen Verwendungszweck.</para>
/// </remarks>
public static partial class OrderNumberMatching
{
    /// <summary>
    /// Amazons Bestellnummer: 3-7-7 Ziffern.
    /// </summary>
    /// <remarks>
    /// Die Wortgrenzen sind nötig. Ohne sie findet das Muster seinen Teil auch mitten in einer
    /// längeren Ziffernfolge, und eine Kontonummer im Verwendungszweck trüge plötzlich eine
    /// Bestellnummer in sich.
    /// </remarks>
    [GeneratedRegex(@"\b\d{3}-\d{7}-\d{7}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Bestellnummer();

    /// <summary>Alle Bestellnummern in einem Text, jede einmal.</summary>
    /// <remarks>
    /// Eine Menge und keine Liste: Auf einer Rechnung steht die Nummer im Kopf und oft noch
    /// einmal in der Fußzeile, und zweimal dieselbe Nummer ist kein zweiter Beweis.
    /// </remarks>
    public static IReadOnlySet<string> In(string? text)
    {
        if (text is not { Length: > 0 })
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var treffer = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Bestellnummer().Matches(text))
        {
            treffer.Add(m.Value);
        }

        return treffer;
    }

    /// <summary>Ob zwei Texte dieselbe Bestellnummer nennen.</summary>
    /// <remarks>
    /// Die gefundene Nummer wird zurückgegeben und nicht nur ein Ja: Der Schirm soll sagen
    /// können, <em>warum</em> er diese Buchung vorschlägt. Ein Vorschlag ohne Begründung
    /// zwingt zum Nachsehen, und dann hat er nichts gespart.
    /// </remarks>
    public static string? Gemeinsame(string? links, string? rechts)
    {
        var a = In(links);
        if (a.Count == 0)
        {
            return null;
        }

        foreach (var nummer in In(rechts))
        {
            if (a.Contains(nummer))
            {
                return nummer;
            }
        }

        return null;
    }
}
