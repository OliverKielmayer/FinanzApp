using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Welche Tastatur ein Feld am Telefon aufruft.
/// </summary>
/// <remarks>
/// <para><c>inputmode</c> ändert nichts daran, was ein Feld annimmt — getippt werden kann
/// immer alles. Es entscheidet allein, welche Tastatur das Telefon hochfährt. Steht dort
/// <c>numeric</c>, erscheint der Ziffernblock, und bei manchen Tastaturen führt von dort kein
/// sichtbarer Weg zu den Buchstaben zurück.</para>
/// <para><b>Darum diese Prüfung:</b> Eine Bank-PIN muss nicht aus Ziffern bestehen. Zwei
/// PIN-Felder trugen <c>numeric</c>, und wer eine PIN mit Buchstaben hat, kam am Telefon nicht
/// hinein — ohne Fehlermeldung, denn das Feld selbst war in Ordnung. Dieselbe Familie wie ein
/// Betragsfeld, das kein Komma annimmt: das Feld ist enger getippt als das, was hineinsoll.</para>
/// <para>Die Gegenrichtung steht gleich daneben. Ein sechsstelliger Anmeldecode <em>ist</em>
/// eine Zahl, und ein Betrag braucht das Komma. Beides soll seine Tastatur behalten — eine
/// Prüfung, die jedes <c>inputmode</c> verbietet, wäre genauso falsch wie keine.</para>
/// </remarks>
public sealed partial class PinFeldTests
{
    private static string[] Schirme()
        => Directory.GetFiles(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme"),
            "*.razor", SearchOption.AllDirectories);

    /// <summary>Die Felder eines Schirms, je als ein Stück Text von <c>&lt;input</c> bis zum Ende.</summary>
    private static IEnumerable<string> Felder(string datei)
    {
        var text = File.ReadAllText(datei);
        var ab = text.IndexOf("<input", StringComparison.Ordinal);

        while (ab >= 0)
        {
            var bis = text.IndexOf("/>", ab, StringComparison.Ordinal);

            if (bis < 0)
            {
                yield break;
            }

            yield return text[ab..bis];
            ab = text.IndexOf("<input", bis, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Ob das Feld eine PIN aufnimmt.
    /// </summary>
    /// <remarks>
    /// Nicht <c>Contains("pin")</c>: Das trifft auch „Spinner", „Pinnwand" und jedes
    /// <c>transferPin</c> einer Bindung. Gesucht wird das Wort selbst — vor und hinter ihm
    /// darf kein Buchstabe stehen. Damit bleiben <c>id="bank-pin"</c>, <c>id="ue-pin"</c> und
    /// <c>fresh.Pin</c> übrig, und die drei sind es, um die es geht.
    /// </remarks>
    private static bool IstPinFeld(string feld) => PinWort().IsMatch(feld);

    [GeneratedRegex(@"(?<![a-z])pin(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex PinWort();

    [Fact]
    public void Kein_PIN_Feld_zwingt_zur_Zifferntastatur()
    {
        var gefunden = new List<string>();

        foreach (var datei in Schirme())
        {
            foreach (var feld in Felder(datei))
            {
                if (IstPinFeld(feld)
                    && feld.Contains("inputmode=\"numeric\"", StringComparison.Ordinal))
                {
                    gefunden.Add(Path.GetFileName(datei));
                }
            }
        }

        Assert.True(
            gefunden.Count == 0,
            "Ein PIN-Feld ruft die Zifferntastatur auf. Eine PIN darf Buchstaben enthalten; "
            + "am Telefon käme sie dort nicht hinein. Betroffen: "
            + string.Join(", ", gefunden.Distinct()));
    }

    /// <summary>
    /// Die Gegenprobe: Was aus gutem Grund eine Zifferntastatur hat, behält sie.
    /// </summary>
    /// <remarks>
    /// Ohne sie ginge die Prüfung oben auch dann durch, wenn jemand <c>inputmode</c> überall
    /// entfernte — und der Betrag einer Überweisung bekäme am Telefon die Buchstabentastatur.
    /// </remarks>
    [Fact]
    public void Das_Betragsfeld_der_Ueberweisung_behaelt_seine_Kommatastatur()
    {
        var konten = Schirme().Single(d => Path.GetFileName(d) == "Accounts.razor");

        var betrag = Felder(konten)
            .Where(f => !IstPinFeld(f))
            .Where(f => f.Contains("inputmode=\"decimal\"", StringComparison.Ordinal))
            .ToList();

        Assert.True(
            betrag.Count > 0,
            "Am Konto hat kein Feld mehr die Kommatastatur. Ein Betrag braucht sie.");
    }
}
