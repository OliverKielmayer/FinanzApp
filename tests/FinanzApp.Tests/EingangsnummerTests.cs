using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Nummer der Eingangszeile ist nicht die Nummer des Belegs.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Der Posteingang fuehrt zwei Zaehlungen: die Eingangszeile
/// (<c>ScanInboxEntry</c>) und den Beleg dahinter. Sie laufen meist gleich, weil beide in
/// derselben Reihenfolge entstehen — am 24.12.2026 bei neunzehn von dreiundzwanzig
/// wartenden Belegen. Genau das macht den Fehler so still: Er zeigt sich nur dort, wo die
/// Zaehlungen auseinandergelaufen sind.</para>
/// <para><b>Was er anrichtete.</b> Der Leseknopf schickte die Nummer der Eingangszeile an
/// den Belegendpunkt. Bei den vier auseinandergelaufenen las er damit einen voellig
/// anderen Beleg, zeigte dessen Werte als die des angezeigten — und legte die Abschrift
/// dort dauerhaft ab. Kein Fehler, keine Meldung; ein Ergebnis, das richtig aussieht.</para>
/// <para><b>Die Regel, die das ausschliesst.</b> Die Adresse sagt, welche Nummer gemeint
/// ist: <c>api/scan-inbox/{id}</c> die der Zeile, <c>api/documents/{id}</c> die des Belegs.
/// Diese Pruefung legt beide Seiten nebeneinander — den Aufruf im Schirm und die Adresse,
/// die der Clientbaustein dafuer bildet.</para>
/// </remarks>
public sealed class EingangsnummerTests
{
    private static string Schirm()
        => File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "ScanTriage.razor"));

    /// <summary>
    /// Erkannt wird an der Eigenschaft, nicht am Namen davor.
    /// </summary>
    /// <remarks>
    /// Der erste Entwurf dieser Pruefung zaehlte Schreibweisen auf — <c>beleg.Id</c>,
    /// <c>Aktueller?.Id</c>. Er haette die Zeile, die am selben Tag falsch war, gar nicht
    /// angesehen: Dort heisst die Hilfsgroesse <c>blatt</c>. Eine Pruefung, die an einem
    /// Variablennamen haengt, geht beim naechsten Umbenennen schweigend aus.
    /// </remarks>
    private static bool IstEingangsnummer(string wert)
        => Regex.IsMatch(wert, @"(^|\.)Id$");

    private static bool IstBelegnummer(string wert)
        => Regex.IsMatch(wert, @"(^|\.)DocumentId$");

    /// <summary>
    /// Die Nummer der Eingangszeile geht nur an Aufrufe der Eingangszeile.
    /// </summary>
    [Fact]
    public void Die_Eingangsnummer_geht_nur_an_Eingangsaufrufe()
    {
        var falsch = new List<string>();
        var gesehen = 0;

        foreach (var (name, erstes) in Aufrufe())
        {
            if (!IstEingangsnummer(erstes))
            {
                continue;
            }

            gesehen++;

            if (!name.Contains("ScanInbox", StringComparison.Ordinal))
            {
                falsch.Add($"{name}({erstes})");
            }
        }

        Assert.True(gesehen >= 2, $"Nur {gesehen} Aufrufe mit der Eingangsnummer gesehen.");

        Assert.True(
            falsch.Count == 0,
            "Diese Aufrufe bekommen die Nummer der Eingangszeile, zeigen aber nicht auf sie: "
            + string.Join(", ", falsch));
    }

    /// <summary>
    /// Und die Belegnummer nur an Aufrufe des Belegs.
    /// </summary>
    /// <remarks>
    /// Die Gegenrichtung desselben Fehlers. Sie ist bisher nie vorgekommen — und steht
    /// gerade deshalb hier: Was man erst nach dem ersten Fall einbaut, hat einmal zu lange
    /// gefehlt.
    /// </remarks>
    [Fact]
    public void Die_Belegnummer_geht_nur_an_Belegaufrufe()
    {
        var falsch = new List<string>();
        var gesehen = 0;

        foreach (var (name, erstes) in Aufrufe())
        {
            if (!IstBelegnummer(erstes))
            {
                continue;
            }

            gesehen++;

            if (name.Contains("ScanInbox", StringComparison.Ordinal))
            {
                falsch.Add($"{name}({erstes})");
            }
        }

        Assert.True(gesehen >= 5, $"Nur {gesehen} Aufrufe mit der Belegnummer gesehen.");

        Assert.True(
            falsch.Count == 0,
            "Diese Aufrufe bekommen die Nummer des Belegs, zeigen aber auf die Eingangszeile: "
            + string.Join(", ", falsch));
    }

    /// <summary>
    /// Jeder Aufruf im Schirm mit seinem ersten Wert.
    /// </summary>
    /// <remarks>
    /// Der erste Wert, denn dort steht bei allen hier die Nummer. Zeilenumbrueche dazwischen
    /// sind ueblich — <c>AssignScanInboxAsync</c> steht ueber mehrere Zeilen.
    /// </remarks>
    private static IEnumerable<(string Name, string Erstes)> Aufrufe()
    {
        foreach (Match m in Regex.Matches(
                     Schirm(), @"Api\.(\w+Async)\(\s*([^,()\s]+)\s*[,)]"))
        {
            yield return (m.Groups[1].Value, m.Groups[2].Value.Trim());
        }
    }
}
