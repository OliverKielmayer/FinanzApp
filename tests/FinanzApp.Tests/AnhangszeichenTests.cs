using FinanzApp.Client.Components;

namespace FinanzApp.Tests;

/// <summary>
/// Die Büroklammer an einer Mailzeile.
/// </summary>
/// <remarks>
/// Für Blazor-Komponenten gibt es in diesem Projekt kein Prüfwerk. Geprüft wird darum, was
/// sich prüfen lässt: die Angabe in Worten, und dass die Seite das Zeichen auch wirklich
/// setzt statt das Wort weiter in die Zeile zu schreiben.
/// </remarks>
public class AnhangszeichenTests
{
    [Theory]
    [InlineData(1, "1 Anhang")]
    [InlineData(2, "2 Anhänge")]
    [InlineData(7, "7 Anhänge")]
    public void Die_Angabe_steht_in_der_richtigen_Zahlform(int anzahl, string erwartet)
        => Assert.Equal(erwartet, AttachmentMark.Text(anzahl));

    /// <summary>
    /// Ohne Anhang wird nichts gezeichnet.
    /// </summary>
    /// <remarks>
    /// Die Bedingung steht im Markup und nicht in <c>Text</c> — darum hier als Formprüfung.
    /// Ohne sie stünde an jeder Mail ohne Anhang eine leere Klammer.
    /// </remarks>
    [Fact]
    public void Ohne_Anhang_wird_nichts_gezeichnet()
    {
        var datei = Quelltext.Datei(
            "src", "FinanzApp.Client", "Components", "AttachmentMark.razor");

        Assert.Contains("@if (Count > 0)", File.ReadAllText(datei), StringComparison.Ordinal);
    }

    /// <summary>
    /// Bei genau einem Anhang steht keine Zahl daneben.
    /// </summary>
    [Fact]
    public void Bei_einem_Anhang_steht_keine_Zahl_daneben()
    {
        var datei = Quelltext.Datei(
            "src", "FinanzApp.Client", "Components", "AttachmentMark.razor");

        Assert.Contains("@if (Count > 1)", File.ReadAllText(datei), StringComparison.Ordinal);
    }

    /// <summary>
    /// Für Vorleser bleibt das Wort erhalten.
    /// </summary>
    /// <remarks>
    /// Anders als beim Sinnbild eines Bereichs steht neben der Klammer kein Name, der
    /// dasselbe schon sagt. Fiele der verdeckte Text weg, wäre die Angabe für Vorleser
    /// verschwunden — die Zeichnung selbst ist für sie unsichtbar gestellt.
    /// </remarks>
    [Fact]
    public void Fuer_Vorleser_bleibt_das_Wort_erhalten()
    {
        var text = File.ReadAllText(Quelltext.Datei(
            "src", "FinanzApp.Client", "Components", "AttachmentMark.razor"));

        Assert.Contains("aria-hidden=\"true\"", text, StringComparison.Ordinal);
        Assert.Contains("class=\"visually-hidden\">@Text(Count)", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Seite setzt das Zeichen — und schreibt das Wort nicht mehr in die Zeile.
    /// </summary>
    /// <remarks>
    /// Beides zusammen, sonst stünde am Ende eine Klammer <b>und</b> das Wort. Genau das ist
    /// der Fehler, den eine Prüfung nur auf das Zeichen durchgehen ließe.
    /// </remarks>
    [Fact]
    public void Die_Seite_setzt_das_Zeichen_statt_des_Wortes()
    {
        var seite = Quelltext.Datei("src", "FinanzApp.Client", "Pages", "Postfach.razor");

        Assert.Contains(
            "<AttachmentMark Count=\"mail.Attachments\" />",
            File.ReadAllText(seite),
            StringComparison.Ordinal);

        Assert.DoesNotContain("Anhang", Quelltext.Rumpf(seite, "Zeile"), StringComparison.Ordinal);
    }

    /// <summary>Die Klassen aus dem Markup stehen auch im Stylesheet.</summary>
    /// <remarks>
    /// Eine Klasse ohne Regel fällt beim Bauen nicht auf: Die Zeichnung erschiene dann in
    /// voller Größe mitten im Text.
    /// </remarks>
    [Fact]
    public void Jede_benutzte_Klasse_hat_eine_Regel()
    {
        var css = File.ReadAllText(Quelltext.Datei(
            "src", "FinanzApp.Client", "wwwroot", "css", "app.css"));

        foreach (var klasse in new[] { "mail-clip", "mail-clip-icon", "mail-clip-count" })
        {
            Assert.Contains("." + klasse + " {", css, StringComparison.Ordinal);
        }
    }
}
