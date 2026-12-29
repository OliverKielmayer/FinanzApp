using FinanzApp.Api.Data.Entities;
using FinanzApp.Mail;
using FinanzApp.Shared.Contracts;
using MimeKit;

namespace FinanzApp.Api.Application;

/// <summary>
/// Aus einer Mail wird ein Eingang: die Anhänge in die Ablage, sonst ein Vorgang.
/// </summary>
/// <remarks>
/// <para><b>Anhänge zuerst, Vorgang zuletzt</b> — dieselbe Reihenfolge wie im Ordnerdienst
/// und aus demselben Grund: Erst danach gibt es den Beleg, auf den der Vorgang zeigen kann.
/// Umgekehrt zeigte er auf nichts, und wer die Zeile anfasste, landete im Leeren, während
/// der Anhang zwei Klicks weiter in der Ablage lag.</para>
/// <para><b>Die Mail bleibt liegen.</b> Übernehmen heißt hier: eine Abschrift anlegen. Was
/// mit der Nachricht im Postfach geschieht, entscheidet der Mensch.</para>
/// <para><b>Warum das hier steht und nicht im Endpunkt:</b> Es gibt zwei Wege hierher — den
/// Knopf am Postfach und den Zeitplan. Stünde die Regel am Endpunkt, hätte der Zeitplan eine
/// zweite Fassung davon, und die ginge beim ersten Nachbessern auseinander.</para>
/// </remarks>
public sealed class MailIntakeService(
    TaskService vorgaenge,
    ScanIntakeService belege,
    NewsletterService verteiler,
    ILogger<MailIntakeService> log)
{
    public async Task<MailIntakeResultDto> UebernehmenAsync(
        MimeMessage nachricht, CancellationToken ct = default)
    {
        var (text, ausHtml) = MailText.Read(nachricht);
        var betreff = string.IsNullOrWhiteSpace(nachricht.Subject)
            ? MailText.OhneBetreff
            : nachricht.Subject.Trim();
        var von = Absender(nachricht);

        // Einmal gebaut und zweimal gebraucht: Der Umschlag haengt sich an jeden Anhang,
        // und wenn keiner kam, an den Vorgang.
        var umschlag = new MailOriginRequest
        {
            MessageId = nachricht.MessageId?.Trim(),
            Subject = betreff,
            From = von,
            SentAt = nachricht.Date,
            Body = text,
            FromHtml = ausHtml,
        };

        // Die Anhänge gehen denselben Weg wie jeder andere Beleg: durch den Eingang, mit
        // Dublettenprüfung am Abdruck. Was der Eingang nicht will, bleibt liegen — ohne
        // die Übernahme zu verhindern, denn die Mail selbst ist die Sache.
        var abgelegt = new List<int>();
        var versucht = 0;
        foreach (var teil in nachricht.Attachments.OfType<MimePart>())
        {
            if (string.IsNullOrWhiteSpace(teil.FileName))
            {
                continue;
            }

            versucht++;

            try
            {
                using var speicher = new MemoryStream();
                await teil.Content.DecodeToAsync(speicher, ct);
                speicher.Position = 0;

                var ergebnis = await belege.TakeInAsync(
                    speicher,
                    teil.FileName,
                    $"Postfach: „{betreff}“ von {von} ({nachricht.Date:dd.MM.yyyy})",
                    IntakeSource.Mailbox,

                    // Der Betreff als Titel — ausdruecklich weitergereicht und nicht
                    // aus dem Herkunftssatz darueber gelesen. Ein Filter, der an einer
                    // Formulierung haengt, zerbricht beim ersten Umformulieren.
                    titel: MailTitle.Fuer(betreff),

                    // Der Umschlag haengt am Beleg und nicht am Vorgang: Den gibt es
                    // jetzt noch nicht, und bei einer Rechnung oder einer Frist steht
                    // sie oft nur in der Mail und nicht im Anhang.
                    post: umschlag,
                    ct: ct);

                if (ergebnis.DocumentId is { } nr)
                {
                    abgelegt.Add(nr);
                }
            }
            catch (Exception ex)
            {
                log.LogWarning(
                    ex, "Anhang {Datei} aus „{Betreff}“ nicht abgelegt.", teil.FileName, betreff);
            }
        }

        // Hier endet die Uebernahme, wenn etwas mitkam: Die Anhaenge liegen im Eingang
        // und werden dort angesehen. Ein Vorgang entsteht erst, wenn jemand ihn dort
        // anlegt — vorher weiss niemand, ob es ueberhaupt Handlungsbedarf gibt.
        if (abgelegt.Count > 0)
        {
            return new MailIntakeResultDto { Documents = abgelegt.Count };
        }

        // Ein Verteiler nennt im eigenen Kopf den Weg hinaus. Steht der da, ist die Mail
        // keine Sache, die jemanden ruft, sondern eine, die an vielen zugleich geht —
        // und sie gehoert in die Liste der Verteiler, nicht in die der Vorgaenge.
        //
        // Jede Mail ohne Anhang wurde ein Vorgang. Das war hier mit Bedacht so gebaut, als
        // das Postfach von Hand abgerufen wurde, und erst falsch, als der Zeitplan es
        // taeglich tat: Weihnachtsgruesse, Gewinnspiele und Anmeldecodes stehen seither in
        // derselben Liste wie eine Kuendigungsfrist.
        //
        // Geprueft wird der Kopf und kein Wort im Betreff: Siehe NewsletterKopf. Und
        // weggeworfen wird nichts — die Mail bleibt im Postfach liegen, wie jede andere.
        if (NewsletterKopf.Lesen(nachricht) is { Gangbar: true } weg)
        {
            // Nachtragen in jedem Fall, auch beim Behalten: Sonst stuende ein Verteiler,
            // den jemand behalten will, nirgends — und waere nicht abzumelden, wenn er
            // es einmal nicht mehr sein soll.
            var behalten = await verteiler.NachtragenAsync(von, betreff, weg, ct);

            if (!behalten)
            {
                return new MailIntakeResultDto { Documents = 0, NewsletterFrom = von };
            }
        }

        // Ohne Anhang ist die Mail selbst die Sache. Es gaebe nichts anzusehen, also
        // entsteht der Vorgang gleich — wie bisher.
        var vorgang = await vorgaenge.CreateAsync(
            new CreateTaskRequest
            {
                Title = betreff,
                // Nicht pauschal „ohne Anhang“: Kam einer und liess sich nicht
                // ablegen, stuende hier das Gegenteil der Wahrheit, und niemand
                // suchte danach.
                Detail = $"Mail von {von} vom {nachricht.Date:dd.MM.yyyy} · "
                         + (versucht == 0 ? "ohne Anhang" : "Anhang nicht übernommen"),

                // Keine Quelle: Es gibt keinen Beleg.
                Mail = umschlag,
            },
            ct);

        return new MailIntakeResultDto { Documents = 0, Task = vorgang };
    }

    /// <summary>Wie der Absender dasteht: Name und Anschrift, sonst nur die Anschrift.</summary>
    public static string Absender(MimeMessage nachricht)
    {
        if (nachricht.From.Mailboxes.FirstOrDefault() is not { } von)
        {
            return "(ohne Absender)";
        }

        return string.IsNullOrWhiteSpace(von.Name) ? von.Address : $"{von.Name} <{von.Address}>";
    }
}
