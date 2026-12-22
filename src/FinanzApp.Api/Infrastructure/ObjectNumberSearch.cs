using System.Text;
using System.Text.RegularExpressions;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Findet die Nummer eines Objekts im Text eines Belegs — Policennummer, Vertragsnummer,
/// Depotnummer.
/// </summary>
/// <remarks>
/// <para>Der Zweck ist ein <em>Vorschlag</em>, kein Zuordnen. Wer einen Beleg vor sich hat,
/// auf dem die Policennummer steht, soll die Police nicht erst suchen müssen. Gedrückt wird
/// trotzdem von Hand: Die Eichung am eigenen Bestand lag bei knapp zwei von hundert daneben,
/// und ein stilles Zuordnen wäre damit eine Behauptung.</para>
///
/// <para><b>Trennzeichen sind der ganze Nutzen.</b> Eine Nummer steht auf dem Papier so gut
/// wie nie so, wie sie in der Verwaltung gepflegt ist: Sie ist gruppiert, mit Leerzeichen,
/// Punkten oder Bindestrichen, und bei langen Nummern bricht die Zeile mitten hinein. Eine
/// Suche nach der nackten Zeichenfolge findet im eigenen Bestand nur einen Bruchteil dessen,
/// was tatsächlich dasteht. Deshalb <see cref="Zwischenraum"/> zwischen jedem Zeichenpaar.</para>
///
/// <para><b>Die Grenzen außen sind keine Feinheit.</b> Ohne sie findet sich eine achtstellige
/// Nummer auch mitten in einer fünfzehnstelligen — gemessen am eigenen Bestand waren das
/// mehrere Fehltreffer, alle wortlos falsch. <c>(?&lt;![0-9A-Za-z])</c> und das Gegenstück am
/// Ende verlangen, dass links und rechts kein weiteres Zeichen der Nummer folgt.</para>
///
/// <para><b>Kontonummern gehören nicht hierher.</b> Eine IBAN steht auf jeder Lastschrift —
/// sie sagt, von welchem Konto abgebucht wird, nicht, zu welchem Objekt der Beleg gehört. In
/// der Eichung traf sie in keinem einzigen Fall das Objekt, mit dem der Beleg tatsächlich
/// verknüpft war. Wer sie hier ergänzt, baut die Falle wieder ein.</para>
/// </remarks>
public static partial class ObjectNumberSearch
{
    /// <summary>
    /// Kürzeste Nummer, die noch gesucht wird — in Zeichen, nach <see cref="Kern"/>.
    /// </summary>
    /// <remarks>
    /// Darunter wird es Zufall: Eine vierstellige Zahl steht auf jedem zweiten Beleg, und eine
    /// Postleitzahl hat fünf. Die Grenze kostet im eigenen Bestand nichts — die kürzeste dort
    /// gepflegte Nummer ist länger —, sie hält nur eine künftige kurze Nummer davon ab,
    /// überall zu treffen.
    /// </remarks>
    public const int MindestLaenge = 6;

    /// <summary>
    /// Was zwischen zwei Zeichen einer Nummer stehen darf.
    /// </summary>
    /// <remarks>
    /// Zwei Zeichen, nicht eines: Ein Zeilenumbruch ist unter Windows <c>\r\n</c> und damit
    /// selbst schon zwei. Mehr braucht es nicht — im eigenen Bestand trug die weiteste
    /// Trefferstelle fünf Trennzeichen auf zweiundzwanzig Nummernzeichen.
    /// </remarks>
    private const string Zwischenraum = @"[\s.\-/]{0,2}";

    /// <summary>Die Nummer ohne alles, was keine Ziffer und kein Buchstabe ist, in Großschrift.</summary>
    public static string Kern(string? wert)
        => wert is null ? string.Empty : NurZeichen().Replace(wert, string.Empty).ToUpperInvariant();

    /// <summary>Taugt diese Nummer überhaupt zum Suchen?</summary>
    public static bool Suchbar(string? nummer) => Kern(nummer).Length >= MindestLaenge;

    /// <summary>
    /// Steht diese Nummer im Text — auch gruppiert, auch über einen Zeilenumbruch hinweg?
    /// </summary>
    public static bool Enthalten(string? nummer, string? text)
    {
        if (text is not { Length: > 0 } || !Suchbar(nummer))
        {
            return false;
        }

        return Muster(Kern(nummer)).IsMatch(text);
    }

    /// <summary>
    /// Das Suchmuster zu einer bereits gekernten Nummer.
    /// </summary>
    /// <remarks>
    /// Getrennt und öffentlich, weil ein Aufrufer, der viele Belege gegen dieselbe Nummer
    /// hält, das Muster einmal bauen und behalten soll. Jedes Mal neu zu übersetzen ist bei
    /// einer Handvoll Objekten gleichgültig und bei einer Liste nicht mehr.
    /// </remarks>
    public static Regex Muster(string kern)
    {
        var bau = new StringBuilder("(?<![0-9A-Za-z])");

        for (var i = 0; i < kern.Length; i++)
        {
            if (i > 0)
            {
                bau.Append(Zwischenraum);
            }

            bau.Append(Regex.Escape(kern[i].ToString()));
        }

        return new Regex(bau.Append("(?![0-9A-Za-z])").ToString(),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    [GeneratedRegex("[^0-9A-Za-z]")]
    private static partial Regex NurZeichen();
}
