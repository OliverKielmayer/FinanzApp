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
    FinanzAppDbContext db, DocumentService documents, IDocumentReaderChoice wahl,
    ILocalDateReader oertlich, IClock clock)
{
    /// <summary>Dieselbe Obergrenze wie bei jedem anderen gelesenen Text.</summary>
    private const int MaxTextLength = 1_000_000;

    /// <summary>
    /// Wer diesen einen Beleg laese — oder <c>null</c>, wenn es ihn nicht gibt.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum je Beleg und nicht einmal.</b> Bis zum 24.12.2026 fragte der
    /// Posteingang einmal beim Laden: Die Antwort haenge an der Einrichtung und nicht am
    /// Blatt. Das stimmte nicht. Ein Blatt ohne Textebene ging an den oertlichen Leser, der
    /// nur Text verarbeitet — und Claude, der einzige, der es haette ansehen koennen, wurde
    /// nie gefragt. Im Bestand betraf das gut jeden zehnten Beleg.</para>
    /// <para><b>Dieselbe Antwort beschriftet und liest.</b> Der Knopf nennt das Modell, das
    /// gleich darauf wirklich gefragt wird, und sagt wahrheitsgemaess, ob das Blatt dabei den
    /// Rechner verlaesst. Zwei getrennte Wege zu derselben Zeile gehen irgendwann
    /// auseinander.</para>
    /// </remarks>
    public async Task<DocumentReaderStateDto?> ZustandFuerAsync(
        int id, CancellationToken ct = default)
    {
        if (await db.Documents
                .Where(d => d.Id == id)
                .Select(d => new { d.ContentText })
                .FirstOrDefaultAsync(ct) is not { } beleg)
        {
            return null;
        }

        var leser = wahl.For(beleg.ContentText);

        return new DocumentReaderStateDto
        {
            Available = leser.Available,
            Model = leser.ModelName,
            Local = leser.Local,
        };
    }

    /// <summary>
    /// Was auf diesem Beleg steht — oder <c>null</c>, wenn es nicht geklappt hat.
    /// </summary>
    /// <summary>
    /// Trägt bei mehreren Belegen den Tag nach, an dem sie ausgestellt wurden.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum es diesen Sammellauf gibt, den Satz darüber zum Trotz.</b> Der Einwand
    /// oben gilt dem <em>Hinausschicken</em>: Ein Knopf, der hundert Belege auf einmal
    /// verschickt, ist etwas anderes als einer, der einen schickt. Dieser Lauf schickt
    /// keinen. Er fragt ausschließlich das Modell auf diesem Rechner, und einen Beleg, den
    /// es nicht lesen kann, lässt er liegen — er reicht ihn nicht weiter. Was hier im Stapel
    /// geschieht, geschieht nur in diesem Haus.</para>
    /// <para><b>Darum <see cref="ILocalDateReader"/> und nicht die Wahl.</b>
    /// <see cref="IDocumentReaderChoice"/> gäbe einen Beleg ohne Text nach draußen — richtig
    /// für den einzelnen Knopf, bei dem ein Mensch danebensteht, falsch für einen Lauf über
    /// hundert. Die Schranke steht hier im Typ und nicht in einer Bedingung, die jemand
    /// später versehentlich umdreht.</para>
    /// <para><b>Nur der Einlesetag weicht.</b> Dieselbe Schranke wie beim Datum aus dem
    /// Dateinamen: Was jemand gesetzt oder eine Leseregel gefunden hat, bleibt. Der
    /// Einlesetag ist keine Angabe über den Beleg, sondern über den Tag, an dem er ankam.</para>
    /// <para><b>Ein Tag in der Zukunft gilt nicht.</b> Ein Briefdatum kann nicht nach heute
    /// liegen; was dort steht, ist dann eine Frist oder ein Ablauf. Das fängt die Gegenprobe
    /// des Lesers nicht, denn so ein Tag steht ja wirklich auf dem Blatt.</para>
    /// <para><b>Gespeichert wird genau ein Feld.</b> Das Modell beantwortet hier nur eine
    /// Frage; alles andere, was auf dem Blatt steht, bleibt Sache des Menschen im
    /// Posteingang.</para>
    /// </remarks>
    public async Task<ModelDateResultDto> DateFromModelBatchAsync(
        BatchModelDateRequest request, CancellationToken ct = default)
    {
        var ids = request.DocumentIds.Distinct().ToList();

        var treffer = await db.Documents
            .Where(d => ids.Contains(d.Id))
            .ToListAsync(ct);

        var datiert = 0;
        var stumm = 0;
        var ohneText = 0;
        var schonDatiert = 0;

        foreach (var beleg in treffer)
        {
            if (beleg.DocumentDate != DateOnly.FromDateTime(beleg.CreatedAt.Date))
            {
                schonDatiert++;
                continue;
            }

            // Vor dem Fragen und nicht danach: Ein Beleg ohne Text kostet sonst erst eine
            // Anfrage und dann dieselbe Antwort.
            if (!oertlich.CanRead(beleg.ContentText))
            {
                ohneText++;
                continue;
            }

            if (await oertlich.DatumAsync(beleg.ContentText, ct) is not { } tag)
            {
                stumm++;
                continue;
            }

            // Ein Brief, der morgen geschrieben wird, liegt heute nicht in der Ablage. Die
            // Gegenprobe des Lesers faengt das nicht: Sie prueft, ob der Tag auf dem Blatt
            // steht, und ein Ablaufdatum oder eine Frist steht dort sehr wohl. Am 28.12.2026
            // trug genau ein Beleg danach einen Tag aus dem uebernaechsten Jahr.
            //
            // Die Schranke steht hier und nicht im Leser. Der meldet, was auf dem Blatt
            // steht, und ein Mensch sieht es sich an; hier wird ohne Menschen geschrieben,
            // und was ohne Aufsicht schreibt, haelt sich an das engere Mass.
            if (tag > clock.Today)
            {
                stumm++;
                continue;
            }

            beleg.DocumentDate = tag;
            beleg.UpdatedAt = clock.Now;
            datiert++;
        }

        if (datiert > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return new ModelDateResultDto
        {
            Changed = datiert,
            Silent = stumm,
            WithoutText = ohneText,
            AlreadyDated = schonDatiert + (ids.Count - treffer.Count),
        };
    }

    public async Task<DocumentReadingDto?> ReadAsync(int id, CancellationToken ct = default)
    {
        if (await db.Documents.FirstOrDefaultAsync(d => d.Id == id, ct) is not { } beleg)
        {
            return null;
        }

        // Erst jetzt, denn wer liest, haengt am Blatt. Eine Schranke davor haette die
        // Einrichtung gefragt und nicht den Beleg — und genau daran lag der Fehler, den
        // diese Fassung behebt.
        var leser = wahl.For(beleg.ContentText);

        if (!leser.Available)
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

        // Wie der Haushalt seine Belegarten nennt. Ohne diese Liste antwortet das Modell in
        // eigenen Worten -- und das ist oft dieselbe Sache anders benannt, also unbrauchbar
        // fuer einen Vergleich. Ausgemusterte bleiben draussen: Ein Name, den niemand mehr
        // fuehrt, waere ein Vorschlag auf ein Kaestchen, das es nicht mehr gibt.
        var arten = await db.DocumentTypes
            .AsNoTracking()
            .Where(t => !t.IsRetired)
            .OrderBy(t => t.Name)
            .Select(t => t.Name)
            .ToListAsync(ct);

        // Der schon vorhandene Text geht mit. Wer das Blatt selbst ansieht, lässt ihn liegen;
        // wer nur Text verarbeitet, hätte ohne ihn nichts zu lesen.
        if (await leser.ReadAsync(inhalt, datei.ContentType, beleg.ContentText, arten, ct)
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
