using System.Security.Cryptography;
using System.Text;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Der zeitbasierte Einmalcode, wie ihn jede Authenticator-App rechnet.
/// </summary>
/// <remarks>
/// <para><b>Selbst gerechnet, nicht zugekauft.</b> Das Verfahren steht in RFC 6238 und ist in
/// dieser Form fünfzig Zeilen: ein HMAC über den Zähler, davon neun Stellen, davon die letzten
/// sechs. Ein Paket dafür hieße eine Abhängigkeit mehr an der Stelle, an der die Anwendung am
/// wenigsten Überraschungen verträgt — und dieselbe Arbeit, nur ungelesen.</para>
/// <para><b>Geprüft gegen die Testwerte der RFC selbst</b>, nicht gegen die eigene Rechnung.
/// Ein Code, der nur zu sich selbst passt, stimmt mit keiner App auf keinem Telefon überein,
/// und das fiele erst auf, wenn jemand sich aussperrt.</para>
/// <para><b>SHA-1, mit Absicht.</b> Es ist der Vorgabewert der RFC, und Google Authenticator,
/// Aegis, 1Password und die anderen rechnen so. Ein stärkerer Hash wäre hier kein Gewinn: Der
/// Angriff auf einen Einmalcode ist Raten, nicht Kollision, und dagegen hilft die Sperre nach
/// wenigen Fehlversuchen.</para>
/// </remarks>
public static class TimeBasedCode
{
    /// <summary>Die Schrittweite der RFC: Alle dreißig Sekunden ein neuer Code.</summary>
    public const int StepSeconds = 30;

    /// <summary>Sechs Stellen, wie jede gängige App sie zeigt.</summary>
    public const int Digits = 6;

    /// <summary>
    /// Wie viele Schritte vor und zurück noch gelten.
    /// </summary>
    /// <remarks>
    /// Einer in jede Richtung, also eine knappe Minute Spielraum. Ohne ihn scheitert jeder,
    /// dessen Telefonuhr ein paar Sekunden abweicht oder der den Code im letzten Moment
    /// abtippt. Mehr wäre kein Komfortgewinn, sondern nur ein größeres Fenster zum Raten.
    /// </remarks>
    public const int Tolerance = 1;

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>
    /// Ein frisches Geheimnis, in der Schreibweise, die Authenticator-Apps lesen.
    /// </summary>
    /// <remarks>
    /// Zwanzig Byte, wie die RFC sie für SHA-1 vorsieht, aus dem Zufallsgenerator des
    /// Betriebssystems. Base32, weil der Standard-URI der Apps nichts anderes annimmt.
    /// </remarks>
    public static string NewSecret()
    {
        var roh = RandomNumberGenerator.GetBytes(20);
        return ToBase32(roh);
    }

    /// <summary>
    /// Der Code, der zu diesem Geheimnis und diesem Zeitpunkt gehört.
    /// </summary>
    public static string Generate(string secret, DateTimeOffset moment)
        => Generate(FromBase32(secret), moment.ToUnixTimeSeconds() / StepSeconds);

    /// <summary>
    /// Ob ein eingetippter Code jetzt gilt.
    /// </summary>
    /// <remarks>
    /// <para>Verglichen wird in fester Zeit. Ein Vergleich, der beim ersten falschen Zeichen
    /// abbricht, verrät über die Dauer, wie viele Stellen stimmen — bei sechs Ziffern ist das
    /// der Unterschied zwischen einer Million Versuchen und sechzig.</para>
    /// <para>Leerzeichen fallen weg: Manche Apps zeigen „123 456“, und wer das abtippt, meint
    /// denselben Code.</para>
    /// </remarks>
    public static bool Verify(string? secret, string? code, DateTimeOffset now)
    {
        if (secret is not { Length: > 0 } || code is not { Length: > 0 })
        {
            return false;
        }

        var getippt = code.Replace(" ", string.Empty).Trim();

        if (getippt.Length != Digits)
        {
            return false;
        }

        byte[] schluessel;

        try
        {
            schluessel = FromBase32(secret);
        }
        catch (FormatException)
        {
            return false;
        }

        var schritt = now.ToUnixTimeSeconds() / StepSeconds;
        var treffer = false;

        // Ohne vorzeitigen Ausstieg: Welcher Schritt gepasst hat, soll die Dauer nicht
        // verraten.
        for (var versatz = -Tolerance; versatz <= Tolerance; versatz++)
        {
            var erwartet = Generate(schluessel, schritt + versatz);

            if (CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(erwartet), Encoding.ASCII.GetBytes(getippt)))
            {
                treffer = true;
            }
        }

        return treffer;
    }

    /// <summary>
    /// Die Adresse, die eine Authenticator-App als QR-Code oder von Hand aufnimmt.
    /// </summary>
    /// <remarks>
    /// Das Format ist nicht genormt, aber seit Google Authenticator überall gleich. Der
    /// Herausgeber steht zweimal darin — einmal im Pfad, einmal als Parameter: Ältere Apps
    /// lesen das eine, neuere das andere, und wer es weglässt, bekommt in der App einen
    /// Eintrag ohne Namen neben allen anderen.
    /// </remarks>
    public static string Uri(string secret, string issuer, string account)
    {
        var herausgeber = System.Uri.EscapeDataString(issuer);
        var konto = System.Uri.EscapeDataString(account);

        return $"otpauth://totp/{herausgeber}:{konto}"
               + $"?secret={secret}&issuer={herausgeber}"
               + $"&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
    }

    /// <summary>
    /// Das Geheimnis in Vierergruppen, zum Abtippen.
    /// </summary>
    /// <remarks>
    /// Für den Fall, dass niemand einen QR-Code scannen kann oder will. Zweiunddreißig Zeichen
    /// am Stück tippt sich niemand fehlerfrei ab.
    /// </remarks>
    public static string Readable(string secret)
        => string.Join(" ", Chunks(secret, 4));

    private static IEnumerable<string> Chunks(string text, int size)
    {
        for (var i = 0; i < text.Length; i += size)
        {
            yield return text.Substring(i, Math.Min(size, text.Length - i));
        }
    }

    private static string Generate(byte[] secret, long counter)
    {
        // Der Zähler als acht Byte, höchstwertiges zuerst — so steht es in RFC 4226.
        var zaehler = BitConverter.GetBytes(counter);

        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(zaehler);
        }

        var hash = HMACSHA1.HashData(secret, zaehler);

        // Die letzten vier Bit des letzten Byte sagen, wo die vier Byte stehen, auf die es
        // ankommt. Das oberste Bit davon wird abgeschnitten, damit aus dem Ergebnis keine
        // negative Zahl wird — in Sprachen ohne vorzeichenlose Typen wäre das sonst der
        // Unterschied zwischen zwei Rechnungen.
        var versatz = hash[^1] & 0x0F;

        var wert = ((hash[versatz] & 0x7F) << 24)
                   | ((hash[versatz + 1] & 0xFF) << 16)
                   | ((hash[versatz + 2] & 0xFF) << 8)
                   | (hash[versatz + 3] & 0xFF);

        return (wert % (int)Math.Pow(10, Digits)).ToString().PadLeft(Digits, '0');
    }

    private static string ToBase32(ReadOnlySpan<byte> daten)
    {
        var bau = new StringBuilder();
        var puffer = 0;
        var bits = 0;

        foreach (var b in daten)
        {
            puffer = (puffer << 8) | b;
            bits += 8;

            while (bits >= 5)
            {
                bau.Append(Base32Alphabet[(puffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            bau.Append(Base32Alphabet[(puffer << (5 - bits)) & 31]);
        }

        return bau.ToString();
    }

    private static byte[] FromBase32(string text)
    {
        // Ohne Auffüllzeichen und ohne Rücksicht auf Groß- und Kleinschreibung: Wer ein
        // Geheimnis von Hand überträgt, tippt es, wie er es liest.
        var sauber = text.Replace(" ", string.Empty).Replace("=", string.Empty).ToUpperInvariant();

        var bytes = new List<byte>(sauber.Length * 5 / 8);
        var puffer = 0;
        var bits = 0;

        foreach (var zeichen in sauber)
        {
            var wert = Base32Alphabet.IndexOf(zeichen);

            if (wert < 0)
            {
                throw new FormatException($"'{zeichen}' gehört nicht in ein Base32-Geheimnis.");
            }

            puffer = (puffer << 5) | wert;
            bits += 5;

            if (bits >= 8)
            {
                bytes.Add((byte)((puffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }

        return [.. bytes];
    }
}
