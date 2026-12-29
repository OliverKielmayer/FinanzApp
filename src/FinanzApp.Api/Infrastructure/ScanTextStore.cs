using System.Text.Json;
using System.Text.Json.Serialization;

using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Schreibt den gelesenen Text eines Belegs weg und holt ihn wieder.
/// </summary>
/// <remarks>
/// <para>Aufgehoben wird, was aus der Datei kam — nicht, was eine Leseregel daraus gemacht hat.
/// Der Unterschied entscheidet alles: Ein weggeschriebenes Leseergebnis wäre beim nächsten
/// Öffnen die Regel von damals, und eine verbesserte Regel wirkte erst, wenn jemand den
/// Zwischenspeicher leerte. Der Text altert dagegen nicht; er steht auf dem Papier.</para>
/// <para><b>Mit Spalten.</b> Der Fließtext allein genügt nicht: Leseregeln, die an einer
/// Beschriftung oder einem Abschnitt hängen, suchen in den Spalten einer Zeile. Wer sie
/// zusammenzöge, hielte einen Text in der Hand, aus dem dieselben Regeln weniger finden als
/// beim ersten Mal — und niemand sähe, warum.</para>
/// <para><b>Die Herkunft als Wort, nicht als Zahl.</b> Eine Reihenfolge in
/// <see cref="TextSource"/> zu ändern wäre sonst genug, um jeden aufgehobenen Beleg still
/// umzudeuten: aus „Texterkennung“ würde „Bild“, und der Beleg behauptete, er sei nie gelesen
/// worden.</para>
/// </remarks>
public static class ScanTextStore
{
    private static readonly JsonSerializerOptions Form = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Eine Zeile, wie sie weggeschrieben wird.</summary>
    private sealed record GespeicherteZeile(int Seite, string[] Spalten);

    /// <summary>Der ganze Beleg, wie er weggeschrieben wird.</summary>
    private sealed record GespeicherterText(
        int Seiten,
        bool TextUnsichtbar,
        int Bilder,
        bool Verschluesselt,
        TextSource Herkunft,
        GespeicherteZeile[] Zeilen,
        GespeicherteZeile[]? Formularzeilen = null);

    public static string Write(PdfContent inhalt)
        => JsonSerializer.Serialize(
            new GespeicherterText(
                inhalt.PageCount,
                inhalt.TextIsInvisible,
                inhalt.ImageCount,
                inhalt.IsEncrypted,
                inhalt.Source,
                [.. inhalt.Lines.Select(z => new GespeicherteZeile(z.Page, [.. z.Cells]))],
                [.. inhalt.FormLines.Select(z => new GespeicherteZeile(z.Page, [.. z.Cells]))]),
            Form);

    /// <summary>
    /// Zurücklesen — <c>null</c>, wenn daraus nichts zu machen ist.
    /// </summary>
    /// <remarks>
    /// Kein Werfen. Was hier steht, hat eine frühere Fassung dieser Anwendung geschrieben; eine
    /// Form, die sie seither geändert hat, ist ein Grund neu zu lesen und keiner, dem Benutzer
    /// den Prüfschritt zu verweigern. Er merkt dann nur, dass es wieder dauert.
    /// </remarks>
    public static PdfContent? Read(string? json)
    {
        if (json is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            if (JsonSerializer.Deserialize<GespeicherterText>(json, Form) is not { } gespeichert)
            {
                return null;
            }

            return new PdfContent
            {
                PageCount = gespeichert.Seiten,
                TextIsInvisible = gespeichert.TextUnsichtbar,
                ImageCount = gespeichert.Bilder,
                IsEncrypted = gespeichert.Verschluesselt,
                Source = gespeichert.Herkunft,
                Lines = [.. gespeichert.Zeilen.Select(z => new PdfLine(z.Seite, z.Spalten))],

                // Hinten angehaengt und darum mit Vorgabe: Ein Eintrag, der vor dem
                // 29.12.2026 geschrieben wurde, kennt das Feld nicht und kommt mit
                // leerer Liste zurueck -- richtig, denn damals wurde es nicht gelesen.
                FormLines = [.. (gespeichert.Formularzeilen ?? [])
                    .Select(z => new PdfLine(z.Seite, z.Spalten))],
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
