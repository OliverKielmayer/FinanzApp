using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Writer;

namespace FinanzApp.Api.Infrastructure;

/// <summary>Warum aus einem Bild kein durchsuchbares PDF wurde.</summary>
public enum SearchablePdfRefusal
{
    /// <summary>Es wurde eines.</summary>
    None = 0,

    /// <summary>Die Kodierung lässt sich nicht unverändert in eine Seite legen.</summary>
    Encoding,

    /// <summary>Die Erkennung nennt keine Bildgröße, an der sich eine Seite aufspannen ließe.</summary>
    NoSize,

    /// <summary>Die Erkennung hat kein Wort geliefert.</summary>
    NoWords,
}

/// <summary>Was beim Erzeugen herauskam.</summary>
/// <param name="Bytes">Das fertige PDF, oder nichts, wenn es keines wurde.</param>
/// <param name="Words">Wie viele Wörter in der Textebene stehen.</param>
/// <param name="Skipped">
/// Wie viele übergangen wurden. Gründe gibt es zwei: ein Wort, dessen Zeichen die Schrift nicht
/// kennt, und ein Kasten ohne Breite. Beides fällt still aus — aber nicht unbemerkt, sonst
/// stünde am Ende eine Textebene mit Löchern da, in der eine Suche grundlos nichts findet.
/// </param>
/// <param name="Refusal">Woran es lag, wenn gar keines entstand.</param>
public sealed record SearchablePdfResult(
    byte[]? Bytes,
    int Words,
    int Skipped,
    SearchablePdfRefusal Refusal)
{
    /// <summary>Ob ein PDF entstand.</summary>
    public bool Ok => Bytes is not null;

    internal static SearchablePdfResult Nein(SearchablePdfRefusal grund) => new(null, 0, 0, grund);
}

/// <summary>
/// Macht aus einem fotografierten Blatt ein PDF, das den erkannten Text mitführt.
/// </summary>
/// <remarks>
/// <para><b>Wozu.</b> Ein Handyfoto ist in der Ablage eine Sackgasse: nicht durchsuchbar, nicht
/// mit anderen Unterlagen in einem Zug zu drucken, und wer es weitergibt, gibt ein Bild weiter
/// statt eines Schreibens. Dasselbe Blatt als PDF mit unsichtbarer Textebene verhält sich wie
/// jeder Beleg, den ein Flachbett geliefert hat.</para>
///
/// <para><b>Unsichtbar ist nicht versteckt.</b> Die Wörter stehen als echter Text im Dokument,
/// nur mit der Zeichenart <see cref="TextRenderingMode.Neither"/> — weder gefüllt noch umrandet.
/// Eine Suche findet sie, das Auge sieht das Foto.</para>
///
/// <para><b>Die Drehung ist der heikle Teil.</b> Das Erkennungsprogramm stellt die <em>Wörter</em>
/// gerade und lässt das Bild liegen. Bei einer quer gehaltenen Aufnahme stehen beide deshalb um
/// 90 Grad zueinander — und gerade die quer gehaltenen sind der Grund, warum es diese Klasse
/// gibt.</para>
///
/// <para><b>Warum das Bild gedreht wird und nicht die Seite.</b> Naheliegender wäre, die Seite
/// im Rahmen des Bildes aufzuspannen und sie über <c>/Rotate</c> gerade anzeigen zu lassen. Das
/// dreht aber alles mit, auch die Schrift: Sie läuft dann senkrecht über das Blatt, weil sie
/// waagrecht in einen Raum gezeichnet wurde, der selbst gedreht wird. Gemessen am fertigen PDF
/// landete ein Wort dadurch an der Oberkante seines Kastens statt an der Unterkante. Deshalb
/// steht die Seite hier von vornherein gerade, und nur das Bild bekommt beim Zeichnen seine
/// Drehung mit. Der Text wird schlicht waagrecht gesetzt.</para>
/// </remarks>
public static class SearchablePdf
{
    /// <summary>Die lange Kante von A4 in Punkten.</summary>
    private const double A4Lang = 842;

    /// <summary>Die kurze Kante von A4 in Punkten.</summary>
    private const double A4Kurz = 595;

    /// <summary>
    /// Unterhalb dieses Maßes ist ein Kasten kein Kasten mehr.
    /// </summary>
    /// <remarks>
    /// Ein Wort ohne Breite ergibt keine Schriftgröße — die Rechnung teilte durch null. Das kommt
    /// vor: Ein einzelnes Satzzeichen am Rand bekommt von der Erkennung gelegentlich einen
    /// Kasten ohne Ausdehnung.
    /// </remarks>
    private const double Winzig = 0.01;

    /// <summary>Die Schrift der unsichtbaren Textebene.</summary>
    /// <remarks>
    /// <para><b>Nicht aus den vierzehn Grundschriften</b>, die jedes PDF-Programm mitbringt:
    /// Die tragen keine deutschen Umlaute. PdfPig bricht dort an einem „ü“ mit
    /// <c>The font does not contain a character</c> ab — und ein einziges solches Zeichen
    /// riß das ganze PDF mit. In einer deutschen Belegablage trifft das fast jeden Beleg.</para>
    /// <para><b>Eingebettet und nicht vom Betriebssystem geholt.</b> Eine Schrift, die im
    /// Behälter liegt und auf dem Entwicklungsrechner nicht, fällt erst im Betrieb auf —
    /// und dann als fehlendes PDF ohne Fehlermeldung.</para>
    /// <para><b>Einmal geladen.</b> Die Datei mißt dreiviertel Megabyte; sie bei jedem Beleg
    /// neu aus dem Ressourcenstrom zu lesen wäre Arbeit ohne Ertrag. Ins fertige PDF kommt
    /// ohnehin nur ein Auszug: PdfPig setzt die benutzten Zeichen ein, nicht die Datei.</para>
    /// </remarks>
    private static readonly byte[] Schrift = Geladen();

    private static byte[] Geladen()
    {
        const string name = "FinanzApp.Api.Schriften.DejaVuSans.ttf";

        using var strom = typeof(SearchablePdf).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException(
                $"Die eingebettete Schrift {name} fehlt. Ohne sie entsteht aus keinem Foto "
                + "ein durchsuchbares PDF.");

        using var puffer = new MemoryStream();
        strom.CopyTo(puffer);

        return puffer.ToArray();
    }

    /// <summary>
    /// Schreibt das Bild als PDF, mit dem erkannten Text unsichtbar darüber.
    /// </summary>
    public static SearchablePdfResult Build(byte[] image, OcrResponse recognised)
    {
        var jpeg = ImageFormats.IsJpeg(image);

        if (!jpeg && !ImageFormats.IsPng(image))
        {
            return SearchablePdfResult.Nein(SearchablePdfRefusal.Encoding);
        }

        if (recognised.Width <= 0 || recognised.Height <= 0)
        {
            return SearchablePdfResult.Nein(SearchablePdfRefusal.NoSize);
        }

        var woerter = recognised.Words ?? [];

        if (woerter.Count == 0)
        {
            return SearchablePdfResult.Nein(SearchablePdfRefusal.NoWords);
        }

        // Die Seite ist das GERADE Blatt: Genau die Maße meldet die Erkennung, und in deren
        // Rahmen stehen auch ihre Wörter.
        var mass = Passend(recognised.Width, recognised.Height);
        var seiteBreit = recognised.Width * mass;
        var seiteHoch = recognised.Height * mass;

        using var bau = new PdfDocumentBuilder();
        var schrift = bau.AddTrueTypeFont(Schrift);
        var seite = bau.AddPage(seiteBreit, seiteHoch);

        Bild(seite, image, jpeg, recognised.Rotation, seiteBreit, seiteHoch);

        seite.SetTextRenderingMode(TextRenderingMode.Neither);

        int gesetzt = 0, uebergangen = 0;

        foreach (var wort in woerter)
        {
            if (Setzen(seite, schrift, wort, recognised.Height, mass))
            {
                gesetzt++;
            }
            else
            {
                uebergangen++;
            }
        }

        return new SearchablePdfResult(bau.Build(), gesetzt, uebergangen, SearchablePdfRefusal.None);
    }

    /// <summary>
    /// Legt das Bild unter die Seite — gedreht, wenn es quer aufgenommen wurde.
    /// </summary>
    /// <remarks>
    /// Liegt keine Drehung an, ist es ein Rechteck über die ganze Seite. Sonst wird die
    /// Zeichenebene vorher gekippt: Das Bild behält seine eigenen Maße, und die Kippung bringt
    /// es zur Deckung mit der Seite. Eingeklammert wird sie, damit sie nicht auch den Text
    /// erwischt, der danach kommt.
    /// </remarks>
    private static void Bild(
        PdfPageBuilder seite, byte[] bild, bool jpeg, int drehung, double breit, double hoch)
    {
        var quer = drehung is 90 or 270;

        // Quer aufgenommen heißt: Was auf der Seite die Höhe ist, war im Bild die Breite.
        var bildBreit = quer ? hoch : breit;
        var bildHoch = quer ? breit : hoch;

        if (quer)
        {
            seite.CurrentStream.Operations.Add(Push.Value);
            seite.CurrentStream.Operations.Add(new ModifyCurrentTransformationMatrix(
                drehung == 90
                    ? [0, -1, 1, 0, 0, bildBreit]
                    : [0, 1, -1, 0, bildHoch, 0]));
        }

        var flaeche = new PdfRectangle(0, 0, bildBreit, bildHoch);

        if (jpeg)
        {
            seite.AddJpeg(bild, flaeche);
        }
        else
        {
            seite.AddPng(bild, flaeche);
        }

        if (quer)
        {
            seite.CurrentStream.Operations.Add(Pop.Value);
        }
    }

    /// <summary>
    /// Wie stark das Bild zu verkleinern ist, damit es als A4 taugt.
    /// </summary>
    /// <remarks>
    /// Punkt für Bildpunkt gerechnet wäre eine Handyaufnahme ein Blatt von gut einem Meter
    /// Kantenlänge — zu sehen erst, wenn es jemand zu drucken versucht. Das Seitenverhältnis
    /// bleibt, wie es ist: Ein gestauchtes Blatt wäre schlimmer als ein großes.
    /// </remarks>
    private static double Passend(int breite, int hoehe)
    {
        var lang = Math.Max(breite, hoehe);
        var kurz = Math.Min(breite, hoehe);

        return Math.Min(A4Lang / lang, A4Kurz / kurz);
    }

    /// <summary>Setzt ein Wort unsichtbar an seine Stelle. Gibt zurück, ob es gelang.</summary>
    private static bool Setzen(
        PdfPageBuilder seite,
        PdfDocumentBuilder.AddedFont schrift,
        OcrWord wort,
        int blattHoehe,
        double mass)
    {
        if (string.IsNullOrWhiteSpace(wort.Text))
        {
            return false;
        }

        var breite = (wort.Right - wort.Left) * mass;

        if (breite < Winzig)
        {
            return false;
        }

        // PDF zählt von unten links, die Erkennung von oben links. Die Grundlinie liegt an der
        // Unterkante des Kastens.
        var grundlinie = (blattHoehe - (wort.Top + wort.Height)) * mass;
        var stelle = new PdfPoint(wort.Left * mass, grundlinie);

        try
        {
            var groesse = Schriftgroesse(seite, wort.Text, breite, schrift);

            if (groesse < Winzig)
            {
                return false;
            }

            seite.AddText(wort.Text, groesse, stelle, schrift);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Ein Wort darf das ganze PDF nicht mitreißen.
            //
            // Die Erkennung liefert auch Zeichen, die keine Schrift trägt — fremde Alphabete,
            // Kastenzeichen aus einem verrauschten Rand, Einzelstücke aus zerschlagenen
            // Buchstaben. Ein solches Wort fällt aus der Textebene; das Bild bleibt unberührt,
            // und die übrigen Wörter stehen weiter.
            //
            // Die Liste war erst eng gefaßt — <c>NotSupportedException</c> und
            // <c>ArgumentException</c> — und das ging am ersten echten Beleg schief: PdfPig
            // wirft an einem Zeichen, das die Schrift nicht kennt, eine
            // <c>InvalidOperationException</c>. Sie flog durch, und aus einem einzigen Umlaut
            // wurde ein Beleg ohne PDF. Welche Arten hier noch auftauchen können, weiß diese
            // Stelle nicht — und der Preis, es falsch zu raten, ist jedesmal das ganze Blatt.
            return false;
        }
    }

    /// <summary>
    /// Sucht die Schriftgröße, bei der das Wort genau so breit wird wie sein Kasten.
    /// </summary>
    /// <remarks>
    /// Nicht die Höhe entscheidet, sondern die Breite: Beim Markieren mit der Maus zählt, wo ein
    /// Wort anfängt und aufhört. Da die Schrift unsichtbar ist, stört es niemanden, dass die
    /// Buchstaben dadurch zu hoch oder zu flach geraten.
    /// </remarks>
    private static double Schriftgroesse(
        PdfPageBuilder seite, string text, double wunsch, PdfDocumentBuilder.AddedFont schrift)
    {
        var gemessen = seite.MeasureText(text, 1, new PdfPoint(0, 0), schrift);

        if (gemessen.Count == 0)
        {
            return 0;
        }

        var breite = gemessen.Max(b => b.BoundingBox.Right);

        return breite < Winzig ? 0 : wunsch / breite;
    }
}
