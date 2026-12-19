using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Ein Wert, den ein Mensch zu einem Beleg dazugeschrieben hat.
/// </summary>
/// <remarks>
/// <para>Die Leseregeln kennen je Dokumentart eine feste Liste von Feldern. Was dort nicht
/// vorkommt, war bisher nicht festzuhalten — und bei einem Beleg, dessen Art gar nicht erkannt
/// wird, ist diese Liste leer. Genau dort steht man vor einem Schreiben, dessen Zahlen man
/// sieht und nirgends hinschreiben kann.</para>
/// <para><b>Der Schlüssel trägt ein Vorzeichen</b>, damit ein eingetragenes Paar nie mit einem
/// Regelfeld zusammenstößt. Er trägt den Namen lesbar mit, weil ein undurchsichtiger Schlüssel
/// bei jeder späteren Suche einen Umweg kostet, und dazu einen kurzen Abdruck des ganzen
/// Namens: Zwei Namen, die sich erst spät unterscheiden, bekämen sonst denselben Schlüssel und
/// damit denselben Platz.</para>
/// <para><b>Derselbe Name ergibt denselben Schlüssel.</b> Wer ein Paar noch einmal einträgt,
/// berichtigt es damit, statt ein zweites daneben zu stellen.</para>
/// </remarks>
public static class FreeField
{
    /// <summary>Das Vorzeichen, an dem ein eingetragenes Paar zu erkennen ist.</summary>
    public const string Prefix = "frei:";

    /// <summary>So lang darf der Name sein — dieselbe Grenze wie die Beschriftung in der Ablage.</summary>
    public const int NameLength = 120;

    /// <summary>So lang darf der Wert sein — dieselbe Grenze wie in der Ablage.</summary>
    public const int ValueLength = 400;

    /// <summary>Wie viel vom Namen lesbar im Schlüssel steht.</summary>
    private const int Lesbar = 40;

    /// <summary>
    /// Der Name, wie er dastehen soll — oder <c>null</c>, wenn er nichts hergibt.
    /// </summary>
    /// <remarks>
    /// Leerraum zwischendrin wird zu einem Leerzeichen. Sonst wären „Zähler nummer“ und
    /// „Zähler  nummer“ zwei Felder, und niemand sähe den Unterschied.
    /// </remarks>
    public static string? Name(string? roh)
    {
        if (string.IsNullOrWhiteSpace(roh))
        {
            return null;
        }

        var sauber = string.Join(' ', roh.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        return sauber.Length <= NameLength ? sauber : sauber[..NameLength];
    }

    /// <summary>Der Wert, wie er dastehen soll — oder <c>null</c>, wenn er nichts hergibt.</summary>
    public static string? Value(string? roh)
    {
        if (string.IsNullOrWhiteSpace(roh))
        {
            return null;
        }

        var sauber = roh.Trim();

        return sauber.Length <= ValueLength ? sauber : sauber[..ValueLength];
    }

    /// <summary>
    /// Der Schlüssel zu einem Namen — oder <c>null</c>, wenn der Name nichts hergibt.
    /// </summary>
    public static string? Key(string? name)
    {
        if (Name(name) is not { } sauber)
        {
            return null;
        }

        var klein = sauber.ToLower(CultureInfo.InvariantCulture);
        var teile = new StringBuilder();

        foreach (var zeichen in klein)
        {
            if (char.IsLetterOrDigit(zeichen))
            {
                teile.Append(zeichen);
            }
            else if (teile.Length > 0 && teile[^1] != '-')
            {
                teile.Append('-');
            }
        }

        var wort = teile.ToString().Trim('-');

        if (wort.Length > Lesbar)
        {
            wort = wort[..Lesbar].TrimEnd('-');
        }

        return $"{Prefix}{wort}-{Abdruck(klein)}";
    }

    /// <summary>Ob dieser Schlüssel zu einem eingetragenen Paar gehört.</summary>
    public static bool Ist(string? schluessel)
        => schluessel is not null && schluessel.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// Acht Zeichen, die den ganzen Namen vertreten.
    /// </summary>
    /// <remarks>
    /// Nur zum Unterscheiden, nicht zum Schützen — darum genügen acht. Es geht darum, dass
    /// „Zählernummer Wärmepumpe Garage links“ und „Zählernummer Wärmepumpe Garage rechts“
    /// nicht auf demselben Platz landen, weil der lesbare Teil beide abschneidet.
    /// </remarks>
    private static string Abdruck(string name)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..8];
}
