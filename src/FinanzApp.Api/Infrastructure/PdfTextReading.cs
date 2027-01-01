using UglyToad.PdfPig;
using UglyToad.PdfPig.AcroForms.Fields;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using UglyToad.PdfPig.Tokens;

using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Eine Textzeile mit ihrer Herkunft.
/// </summary>
/// <param name="Page">Seitenzahl, ab 1. Sie steht später an jedem übernommenen Wert.</param>
/// <param name="Cells">
/// Die Zeile in Spalten zerlegt, links nach rechts. Ein breiter Zwischenraum trennt in einem
/// Formular Beschriftung von Wert; genau daran hängt die Zuordnung, und der geht verloren,
/// sobald man alles zu einer Zeichenkette zusammenzieht.
/// </param>
public sealed record PdfLine(int Page, IReadOnlyList<string> Cells)
{
    /// <summary>Die ganze Zeile, Spalten durch ein Leerzeichen getrennt.</summary>
    /// <remarks>Zum Suchen nach Überschriften und Schlüsselwörtern.</remarks>
    public string Text { get; } = string.Join(" ", Cells);
}



/// <summary>
/// Was ein PDF hergibt.
/// </summary>
/// <remarks>
/// <see cref="HasTextLayer"/> entscheidet, wie sehr man den Werten trauen kann — v5-Handoff,
/// Abschnitt 14.1. <see cref="TextIsInvisible"/> unterscheidet dabei zwei Fälle, die gleich
/// aussehen und es nicht sind: sichtbarer Text ist das, was auf dem Papier steht; unsichtbarer
/// liegt hinter einem Seitenbild und stammt aus einer Erkennung oder einer Druckstrecke.
/// </remarks>
public sealed record PdfContent
{
    public required int PageCount { get; init; }
    public required IReadOnlyList<PdfLine> Lines { get; init; }

    /// <summary>Was in die Felder eines Antragsformulars eingetragen wurde.</summary>
    /// <remarks>
    /// <para><b>Getrennt von <see cref="Lines"/>, und das ist der ganze Punkt.</b> Ein
    /// eingescanntes Formular hat beides: ein Foto der Seite ohne jede Schrift, und daneben im
    /// AcroForm die Antworten. Stünden die Antworten in <see cref="Lines"/>, wäre
    /// <see cref="HasTextLayer"/> wahr, der Leser hielte das Blatt für gelesen und liesse die
    /// Erkennung aus — am 29.12.2026 nachgerechnet hätte das aus tausenden Zeichen Fliesstext
    /// ein paar hundert Zeichen Formularantworten gemacht. Die Verbesserung hätte den Beleg
    /// verstümmelt.</para>
    /// <para>Zweitens tragen diese Zeilen keine Spaltenstruktur aus Koordinaten. Wer
    /// <see cref="Lines"/> liest, um aus „Beschriftung links, Betrag rechts“ einen Wert zu
    /// ziehen, soll sie nicht dazwischen finden.</para>
    /// </remarks>
    public IReadOnlyList<PdfLine> FormLines { get; init; } = [];

    /// <summary>Ob überhaupt Text zu holen war.</summary>
    /// <remarks>
    /// Nur der Seiteninhalt zählt. Ein Formularfeld sagt nichts darüber, ob das Blatt selbst
    /// lesbar ist — siehe <see cref="FormLines"/>.
    /// </remarks>
    public bool HasTextLayer => Lines.Count > 0;

    /// <summary>
    /// Der ganze Text am Stück, Zeile für Zeile — für Suche und Vorschlag.
    /// </summary>
    /// <remarks>
    /// Die Spalten sind hier wieder zusammengesetzt. Für die Leseregeln sind sie das
    /// Entscheidende; wer ein Wort sucht, stört sich daran nur, weil „Rechnungsnummer 4711“ sonst
    /// über zwei Zellen verteilt läge und keine Suche beides zugleich fände.
    /// </remarks>
    public string PlainText => string.Join('\n', Lines.Concat(FormLines).Select(z => z.Text));

    /// <summary>
    /// Der Text liegt unsichtbar hinter Seitenbildern.
    /// </summary>
    /// <remarks>
    /// Ein „durchsuchbares“ Scan-PDF. Lesbar, aber nicht dasselbe wie eine sichtbare Textebene:
    /// was man sieht, ist das Bild, und der Text daneben kann davon abweichen.
    /// </remarks>
    public required bool TextIsInvisible { get; init; }

    public required int ImageCount { get; init; }

    /// <summary>
    /// Die Datei ist verschlüsselt und ließ sich ohne Kennwort nicht öffnen.
    /// </summary>
    /// <remarks>
    /// <para>Das ist kein kaputtes PDF, auch wenn es bis hierher so aussah: beides endet mit
    /// null Seiten, null Zeilen und null Bildern. Die Zahlen sind dieselben, die Abhilfe ist es
    /// nicht. Bei einer kaputten Datei hilft eine heile; hier hilft nur eine Fassung ohne
    /// Kennwort — oder das Kennwort.</para>
    /// <para><b>Null Bilder heißt hier nicht „keine Bilder“</b>, sondern „nicht nachgesehen“.
    /// Wer die Zahl für einen Befund hält, schließt aus ihr, es gäbe der Erkennung nichts
    /// vorzulegen — und genau das verschweigt den eigentlichen Grund.</para>
    /// </remarks>
    public bool IsEncrypted { get; init; }

    /// <summary>
    /// Das durchsuchbare PDF, falls aus einem Bild eines gemacht wurde.
    /// </summary>
    /// <remarks>
    /// <para>Ein Handyfoto ist in der Ablage eine Sackgasse: nicht durchsuchbar, nicht mit
    /// anderen Unterlagen in einem Zug zu drucken, und wer es weitergibt, gibt ein Bild weiter
    /// statt eines Schreibens. Deshalb macht der Bildleser beim Lesen gleich ein PDF daraus —
    /// das Foto unverändert eingebettet, der erkannte Text unsichtbar darüber.</para>
    /// <para>Er macht es <em>hier</em> und nicht später auf Knopfdruck, weil nur hier die
    /// Wortkästen vorliegen. Sie werden nirgends aufgehoben — aus ihnen entstehen Zeilen, und
    /// danach sind sie fort. Ein Knopf müsste die ganze Erkennung ein zweites Mal laufen
    /// lassen.</para>
    /// <para>Steht hier nichts, bleibt die eingelieferte Datei, wie sie ist: bei jedem PDF,
    /// jeder Textdatei, und auch bei einem Bild, aus dem kein PDF wurde.</para>
    /// </remarks>
    public byte[]? SearchableCopy { get; init; }

    /// <summary>Woher der Text kommt. Vorgabe ist die Textebene eines PDF.</summary>
    public TextSource Source { get; init; } = TextSource.PdfTextLayer;

    /// <summary>Wie der Vorschlagsschritt die Beschaffenheit nennt.</summary>
    /// <remarks>
    /// <para>Vier Befunde am PDF, nicht zwei: eine Datei ohne Seiten ist nicht bildlastig,
    /// sondern gar nicht erst zu öffnen. „Nur Bild“ zu melden, wo das Format kaputt ist,
    /// schickte den Nutzer auf die Suche nach einer Texterkennung, die ihm nicht hilft.</para>
    /// <para>„Kaputt“ zu melden, wo ein Kennwort davorsteht, schickt ihn ebenso auf die Suche
    /// nach einer heilen Datei, die er längst hat. Ein Versicherungsschein kam so zweimal
    /// herein und blieb zweimal leer: AES-128, Benutzerkennwort gesetzt, und der Beleg sagte
    /// beide Male, er lasse sich nicht als PDF lesen.</para>
    /// <para>Und drei am Bild: keine Erkennung eingerichtet, Erkennung ohne Fund, Erkennung mit
    /// Text. Die ersten beiden sehen auf dem Schirm gleich aus — leere Maske — und verlangen
    /// Verschiedenes. Beim einen fehlt eine Einrichtung, beim anderen eine bessere Aufnahme.</para>
    /// </remarks>
    public string Note => Source switch
    {
        TextSource.Image =>
            "ein Bild — ohne eingerichtete Texterkennung ist daraus nichts auszulesen",

        TextSource.Recognition when !HasTextLayer =>
            "ein Bild — die Texterkennung hat darauf keinen Text gefunden",

        TextSource.Recognition => "aus dem Bild erkannter Text",

        TextSource.Text when !HasTextLayer => "eine Textdatei, in der nichts steht",

        TextSource.Text => "Text, wie er in der Datei steht",

        _ => PageCount == 0
            ? IsEncrypted
                ? "die Datei ist kennwortgeschützt — ohne das Kennwort ist daraus nichts zu lesen"
                : "die Datei ließ sich nicht als PDF lesen"
            : !HasTextLayer
                ? "nur Bild — ohne Texterkennung nichts auszulesen"
                : TextIsInvisible
                    ? "Seitenbilder mit Textebene darunter"
                    : "durchsuchbarer Text",
    };
}

/// <summary>
/// Liest die Textebene eines PDF.
/// </summary>
/// <remarks>
/// Eine Schnittstelle, weil der Leser austauschbar bleiben soll — v5-Handoff, Abschnitt 14.6:
/// „Anbieterabhängige OCR bleibt austauschbar und ist nie Voraussetzung.“ Wo kein Text zu holen
/// ist, kommt eine leere Antwort mit Begründung, und die Maske erscheint unausgefüllt.
/// </remarks>
public interface IPdfTextReader
{
    PdfContent Read(Stream content);
}

/// <summary>
/// Der eingebaute Leser auf Basis von PdfPig.
/// </summary>
/// <remarks>
/// <para>Er braucht keine Texterkennung: beide Beispieldokumente tragen eine Textebene — die
/// Quartalsaufstellung sichtbar, der Statusreport unsichtbar hinter vier Seitenbildern. Der
/// Handoff nahm für den Statusreport OCR an; an der echten Datei geprüft ist sie unnötig.</para>
/// <para>Ausgegeben werden Zeilen in Spalten, aus den Koordinaten gesetzt — nicht in der
/// Reihenfolge, in der die Zeichen im Dokument stehen. Eine Beschriftung links, ihr Betrag
/// rechts: das ist die Struktur, an der die Zuordnung hängt. Und je Seite getrennt, weil jeder
/// übernommene Wert seine Herkunftsseite tragen muss.</para>
/// </remarks>
public sealed class PdfPigTextReader : IPdfTextReader
{
    public PdfContent Read(Stream content)
    {
        using var buffer = new MemoryStream();
        content.CopyTo(buffer);

        try
        {
            using var pdf = PdfDocument.Open(buffer.ToArray());

            var lines = new List<PdfLine>();
            var bilder = 0;
            var sichtbar = 0;
            var unsichtbar = 0;

            foreach (var page in pdf.GetPages())
            {
                bilder += page.GetImages().Count();
                Count(page, ref sichtbar, ref unsichtbar);

                lines.AddRange(Lines(page));
            }

            // Die ausgefuellten Felder eines Antragsformulars stehen nicht im Seiteninhalt,
            // sondern im AcroForm daneben. Ohne sie liest die Anwendung den Fragebogen und
            // uebersieht die Antworten -- am 29.12.2026 im Bestand nachgemessen: einige
            // Antragsunterlagen trugen so Hunderte Zeichen, die kein Leser je sah.
            //
            // Getrennt von lines, siehe PdfContent.FormLines: Zusammengeworfen haetten sie
            // bei einem *gescannten* Formular die Erkennung abgeschaltet und den Beleg um
            // seinen Fliesstext gebracht.
            var formular = Formularzeilen(pdf).ToList();

            return new PdfContent
            {
                PageCount = pdf.NumberOfPages,
                Lines = lines,
                FormLines = formular,

                // Unsichtbar nur, wenn praktisch nichts sichtbar ist. Ein einzelnes verstecktes
                // Wort in einem normalen Dokument macht daraus keinen Scan.
                TextIsInvisible = unsichtbar > 0 && sichtbar < unsichtbar / 10,
                ImageCount = bilder,
            };
        }
        catch (UglyToad.PdfPig.Exceptions.PdfDocumentEncryptedException)
        {
            // Verschlüsselt ist etwas anderes als kaputt, und es vorher zu wissen ist der
            // Unterschied zwischen einer Abhilfe und einer Suche: Der Leser kam nicht hinein,
            // also hat er auch nichts gezählt. Ohne diesen Zweig fiele die Datei in den Fang
            // darunter, käme mit null Bildern zurück — und sähe damit aus wie ein PDF, an dem
            // es nichts zu erkennen gibt.
            return Leer() with { IsEncrypted = true };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Ein unlesbares PDF ist kein Absturz, sondern eine leere Maske mit Begründung.
            return Leer();
        }
    }

    /// <summary>Die ausgefüllten Formularfelder, je Seite, als Beschriftung und Wert.</summary>
    /// <remarks>
    /// <para>Dieselbe Form wie eine gelesene Zeile: Beschriftung links, Wert rechts — das ist
    /// die Struktur, an der die Zuordnung ohnehin hängt. Ein Feld ohne Antwort wird
    /// weggelassen; ein leeres Kästchen ist kein Inhalt, sondern Rauschen, und ein
    /// Formular hat davon mehr als ausgefüllte.</para>
    /// <para>Die Seitennummer kommt aus dem Formular selbst. Wo sie fehlt — das Feld hängt an
    /// keiner Seite —, steht es hinter der letzten; verloren geht so nichts, und jeder
    /// übernommene Wert behält eine Herkunftsseite.</para>
    /// </remarks>
    private static IEnumerable<PdfLine> Formularzeilen(PdfDocument pdf)
    {
        if (!pdf.TryGetForm(out var form))
        {
            yield break;
        }

        // Seite je Feld, einmal aufgebaut: GetFieldsForPage je Feld zu fragen hiesse, das
        // Formular so oft zu durchlaufen, wie es Seiten hat.
        var seiten = new Dictionary<AcroFieldBase, int>();

        for (var nummer = 1; nummer <= pdf.NumberOfPages; nummer++)
        {
            foreach (var feld in form.GetFieldsForPage(nummer))
            {
                seiten.TryAdd(feld, nummer);
            }
        }

        foreach (var feld in form.Fields)
        {
            if (Feldwert(feld) is not { Length: > 0 } wert)
            {
                continue;
            }

            var seite = seiten.TryGetValue(feld, out var n) ? n : pdf.NumberOfPages;
            var beschriftung = Feldname(feld);

            yield return beschriftung is { Length: > 0 }
                ? new PdfLine(seite, [beschriftung, wert])
                : new PdfLine(seite, [wert]);
        }
    }

    /// <summary>Die Antwort in einem Feld, als Text.</summary>
    /// <remarks>
    /// Ein Textfeld trägt sie als Zeichenkette, ein Kästchen als Namen (<c>/Ja</c>, <c>/Off</c>)
    /// — beides ist eine Antwort. <c>/Off</c> ist keine: So heißt ein leeres Kästchen.
    /// </remarks>
    private static string? Feldwert(AcroFieldBase feld)
    {
        if (!feld.Dictionary.TryGet(NameToken.Create("V"), out var roh))
        {
            return null;
        }

        var wert = roh switch
        {
            StringToken s => s.Data,
            HexToken h => h.Data,
            NameToken n => n.Data,
            NumericToken z => z.Data.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => null,
        };

        return string.Equals(wert, "Off", StringComparison.OrdinalIgnoreCase) ? null : wert?.Trim();
    }

    /// <summary>Wie das Feld heißt — der sprechende Name, wo es einen gibt.</summary>
    /// <remarks>
    /// <c>TU</c> ist der Text, den ein Betrachter beim Überfahren zeigt, und er ist fast immer
    /// die Frage selbst. <c>T</c> ist der technische Name und oft nur eine Nummer — besser als
    /// nichts, aber nur als zweite Wahl.
    /// </remarks>
    private static string? Feldname(AcroFieldBase feld)
    {
        foreach (var schluessel in (string[])["TU", "T"])
        {
            if (feld.Dictionary.TryGet(NameToken.Create(schluessel), out var roh) &&
                roh switch { StringToken s => s.Data, HexToken h => h.Data, _ => null } is { Length: > 0 } name)
            {
                return name.Trim();
            }
        }

        return null;
    }

    /// <summary>Nichts gelesen — die leere Maske, zu der eine Begründung gehört.</summary>
    private static PdfContent Leer() => new()
    {
        PageCount = 0,
        Lines = [],
        TextIsInvisible = false,
        ImageCount = 0,
    };

    /// <summary>
    /// Wie viel Text sichtbar ist und wie viel nicht.
    /// </summary>
    /// <remarks>
    /// Der Textdarstellungsmodus 3 heißt „unsichtbar“. Genau ihn benutzen durchsuchbare Scans,
    /// um den erkannten Text hinter das Seitenbild zu legen.
    /// </remarks>
    private static void Count(Page page, ref int sichtbar, ref int unsichtbar)
    {
        foreach (var letter in page.Letters)
        {
            if (letter.RenderingMode == UglyToad.PdfPig.Core.TextRenderingMode.Neither)
            {
                unsichtbar++;
            }
            else
            {
                sichtbar++;
            }
        }
    }

    /// <summary>
    /// Die Wörter einer Seite, an den gemeinsamen Zeilensetzer gereicht.
    /// </summary>
    /// <remarks>
    /// Das Vorzeichen ist der ganze Unterschied zwischen einem PDF und einem Bild: hier wächst Y
    /// nach oben, dort nach unten. <see cref="TextWord.Middle"/> zählt in Leserichtung, also
    /// kehrt die Umrechnung es um. Alles Weitere — bündeln, ordnen, in Spalten trennen — gilt
    /// für beide Quellen gleich und steht deshalb in <see cref="TextLayout"/>.
    /// </remarks>
    private static IEnumerable<PdfLine> Lines(Page page)
        => TextLayout.Lines(
            page.Number,
            page.GetWords(NearestNeighbourWordExtractor.Instance)
                .Select(w => new TextWord(
                    w.Text,
                    w.BoundingBox.Left,
                    w.BoundingBox.Right,
                    -(w.BoundingBox.Bottom + w.BoundingBox.Top) / 2.0,
                    w.BoundingBox.Height)));
}
