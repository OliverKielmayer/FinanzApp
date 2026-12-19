using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Lässt ein einzelnes Blatt von Claude lesen — auf Knopfdruck, nie von selbst.
/// </summary>
/// <remarks>
/// <para><b>Dieser Dienst speichert nichts.</b> Er gibt zurück, was gelesen wurde; abgelegt
/// wird, was ein Mensch im Posteingang bestätigt. Das ist der Unterschied zur Forderungssuche,
/// die über den ganzen Bestand läuft und ihr Ergebnis vermerkt: Dort prüft
/// <see cref="ActionEvidence"/> jede Zeile gegen den Text, hier gibt es bei einem Foto gar
/// keinen Text, gegen den sich prüfen ließe. Also prüft ein Mensch.</para>
/// <para><b>Es gibt bewusst keinen Nachlauf über den Bestand.</b> Ein Knopf, der hundert
/// Belege auf einmal hinausschickt, ist etwas anderes als einer, der einen schickt — auch
/// wenn beide gleich aussehen.</para>
/// </remarks>
public sealed class DocumentReadingService(
    FinanzAppDbContext db, DocumentService documents, IDocumentReader reader)
{
    /// <summary>Dieselbe Obergrenze wie bei jedem anderen gelesenen Text.</summary>
    private const int MaxTextLength = 1_000_000;

    /// <summary>Ob der Knopf überhaupt erscheinen soll.</summary>
    public bool Available => reader.Available;

    /// <summary>Welches Modell antwortet, und ob der Beleg dabei hierbleibt.</summary>
    public DocumentReaderStateDto Zustand => new()
    {
        Available = reader.Available,
        Model = reader.ModelName,
        Local = reader.Local,
    };

    /// <summary>
    /// Was auf diesem Beleg steht — oder <c>null</c>, wenn es nicht geklappt hat.
    /// </summary>
    public async Task<DocumentReadingDto?> ReadAsync(int id, CancellationToken ct = default)
    {
        if (!reader.Available)
        {
            return null;
        }

        if (await db.Documents.FirstOrDefaultAsync(d => d.Id == id, ct) is not { } beleg)
        {
            return null;
        }

        if (await documents.OpenAsync(id, forDisplay: false, ct) is not { } datei)
        {
            return null;
        }

        byte[] inhalt;

        await using (datei.Content)
        {
            using var speicher = new MemoryStream();
            await datei.Content.CopyToAsync(speicher, ct);
            inhalt = speicher.ToArray();
        }

        // Der schon vorhandene Text geht mit. Wer das Blatt selbst ansieht, lässt ihn liegen;
        // wer nur Text verarbeitet, hätte ohne ihn nichts zu lesen — und welcher Leser gerade
        // eingerichtet ist, entscheidet diese Stelle nicht.
        if (await reader.ReadAsync(inhalt, datei.ContentType, beleg.ContentText, ct)
                is not { } gelesen)
        {
            return null;
        }

        // Der abgeschriebene Text wird abgelegt, die Werte nicht. Das ist kein Widerspruch:
        // Für ein Blatt ohne Textebene legt diese Anwendung den gelesenen Text ohnehin selbst
        // ab — genau das tut die Texterkennung. Hier tritt Claude an ihre Stelle, und der
        // Vermerk sagt, dass es ein Modell war und keine Erkennung.
        //
        // Nur, wo keiner steht. Ein vorhandener Text kommt aus der Textebene eines PDF; den
        // durch eine Abschrift zu ersetzen, hiesse Sicheres gegen Wahrscheinliches tauschen.
        var textAbgelegt = false;

        if (beleg.ContentText is null && gelesen.Text.Length > 0)
        {
            beleg.ContentText = gelesen.Text.Length <= MaxTextLength
                ? gelesen.Text
                : gelesen.Text[..MaxTextLength];
            beleg.TextSource = TextSource.LanguageModel;

            await db.SaveChangesAsync(ct);
            textAbgelegt = true;
        }

        return new DocumentReadingDto
        {
            DocumentId = id,
            TextStored = textAbgelegt,
            Text = gelesen.Text,
            DocumentDate = gelesen.DocumentDate,
            Amount = gelesen.Amount,
            DueDate = gelesen.DueDate,
            Sender = gelesen.Sender,
            Number = gelesen.Number,
            Kind = gelesen.Kind,
            Title = gelesen.Title,
            Model = gelesen.Model,
        };
    }
}
