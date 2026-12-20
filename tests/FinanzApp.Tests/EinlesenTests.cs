using System;
using System.IO;
using Xunit;

namespace FinanzApp.Tests;

/// <summary>
/// Das Feld zum Einlesen heißt am Rechner anders als am Telefon.
///
/// Dasselbe Feld tut auf beiden Geräten etwas anderes: Am Rechner öffnet es den
/// Dateiwähler, am Telefon die Kamera-App — dafür sorgt <c>capture="environment"</c>.
/// „Datei" wäre am Telefon irreführend und „Foto" am Rechner falsch, also steht
/// beides da und das Stilblatt wählt aus.
///
/// Gemessen am 13.12.2026 über die Adresse im Heimnetz: Dort meldet der Browser
/// weder einen gesicherten Kontext noch <c>navigator.mediaDevices</c>. Die
/// Live-Kamera kann am Telefon also gar nicht laufen — sie steht deshalb nur am
/// Rechner, wo sie der einzige Weg zu einer Webcam ist.
/// </summary>
public class EinlesenTests
{
    [Theory]
    [InlineData("Scan.razor")]
    [InlineData("ScanBill.razor")]
    public void Das_Feld_heisst_am_Rechner_Datei_und_am_Telefon_Foto(string datei)
    {
        var maske = Bildschirm(datei);

        Assert.Contains("<span class=\"pointer-only\">Datei</span>", maske, StringComparison.Ordinal);
        Assert.Contains("<span class=\"touch-only\">Foto</span>", maske, StringComparison.Ordinal);
    }

    [Fact]
    public void Die_Live_Kamera_steht_nur_am_Rechner()
    {
        var maske = Bildschirm("Scan.razor");

        Assert.Contains("class=\"picker last pointer-only\"", maske, StringComparison.Ordinal);
    }

    /// <summary>
    /// Entschieden wird am Zeigegerät, nicht an der Fensterbreite.
    /// </summary>
    /// <remarks>
    /// Ein schmal gezogenes Fenster am Rechner ist kein Telefon: Dort öffnet
    /// <c>capture</c> keine Kamera, und „Foto" wäre gelogen. Umgekehrt ist ein
    /// quer gehaltenes Telefon breiter als mancher Schwellenwert. Die Breite
    /// beantwortet die Frage also in beide Richtungen falsch.
    /// </remarks>
    [Fact]
    public void Die_Unterscheidung_haengt_am_Geraet_und_nicht_an_der_Breite()
    {
        var regel = System.Text.RegularExpressions.Regex.Match(
            Stilblatt(), @"@media ([^{]*)\{[^{]*\.touch-only");

        Assert.True(regel.Success, "Es gibt keine Abfrage, die .touch-only einschaltet.");

        var bedingung = regel.Groups[1].Value;

        Assert.Contains("pointer: coarse", bedingung, StringComparison.Ordinal);
        Assert.Contains("hover: none", bedingung, StringComparison.Ordinal);
        Assert.DoesNotContain("width", bedingung, StringComparison.Ordinal);
    }

    /// <summary>Jede benutzte Klasse hat im Stilblatt auch eine Regel.</summary>
    /// <remarks>
    /// Gesucht wird eine Zeile, die den Namen trägt und mit <c>{</c> oder <c>,</c>
    /// endet — also ein Selektor und kein Fließtext: Die Kommentare dieses Blattes
    /// nennen Klassennamen, und die sind keine Regel. Dahinter darf kein Buchstabe
    /// und kein Bindestrich stehen, sonst würde <c>.feedx</c> als <c>.feed</c>
    /// durchgehen. Der Name muss nicht allein stehen: <c>.picker.photo-picker</c>
    /// ist eine Regel für <c>photo-picker</c>.
    /// </remarks>
    [Theory]
    [InlineData("touch-only")]
    [InlineData("pointer-only")]
    [InlineData("capture")]
    [InlineData("capture-word")]
    public void Jede_benutzte_Klasse_hat_eine_Regel(string klasse)
    {
        var male = System.Text.RegularExpressions.Regex.Matches(
            Stilblatt(),
            $@"(?m)^[^/\n]*\.{System.Text.RegularExpressions.Regex.Escape(klasse)}(?![-\w])[^\n]*[{{,]\s*$")
            .Count;

        Assert.True(male >= 1, $".{klasse} steht nirgends als Regel im Stilblatt.");
    }

    private static string Bildschirm(string datei)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", datei));

    private static string Stilblatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));
}
