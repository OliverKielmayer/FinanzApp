using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Die Mail am Vorgang: aufgehoben, lesbar, und nur einmal.
/// </summary>
/// <remarks>
/// <para>Bis zum 15.12.2026 stand an einem Vorgang aus dem Postfach nur, von wem und wann die
/// Mail kam und wie viele Anhänge sie trug. Worum es geht, wusste nur, wer daneben sein
/// Mailprogramm aufmachte. Genau deshalb gibt es den Umbenennen-Knopf: Der abgeleitete Titel
/// ist eine Betreffzeile.</para>
/// <para><b>Und ein zweiter Mangel fiel damit.</b> Der Riegel gegen doppelte Vorgänge hing am
/// <em>Ziel</em>. Kommt dieselbe Mail ein zweites Mal und ist ihr Anhang schon abgelegt,
/// entsteht gar kein neuer Beleg — es gibt dann kein Ziel, der Riegel greift nicht, und neben
/// dem ersten Vorgang steht ein zweiter. Am 14.12.2026 trat genau das am lebenden Bestand ein.
/// Die <c>Message-Id</c> der Mail ist der zweite Riegel.</para>
/// <para>Alle Mails hier sind erfunden. Keine Zeile stammt aus dem Bestand des Nutzers.</para>
/// </remarks>
public sealed class MailAmVorgangTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 15);

    /// <summary>
    /// Der Text der Mail steht danach am Vorgang.
    /// </summary>
    [Fact]
    public async Task Der_Mailtext_wird_am_Vorgang_aufgehoben()
    {
        var vorgang = await AnlegenAsync("Rechnung ansehen", Post("<a-1@example.net>",
            text: "Sehr geehrte Damen und Herren,\n\nanbei die Abrechnung."));

        var mail = await Dienst().GetMailAsync(vorgang.Id);

        Assert.NotNull(mail);
        Assert.Equal("Sehr geehrte Damen und Herren,\n\nanbei die Abrechnung.", mail.Body);
        Assert.Equal("absender@example.net", mail.From);
        Assert.False(mail.FromHtml);
    }

    /// <summary>
    /// Der Betreff bleibt an der Mail, auch wenn der Vorgang umbenannt wird.
    /// </summary>
    /// <remarks>
    /// Nach dem Umbenennen ist die Mail die einzige Stelle, an der noch steht, wie die
    /// Nachricht wirklich hiess. Verlöre sie ihn, wäre die Herkunft des Vorgangs nicht mehr
    /// nachzuvollziehen — und das Umbenennen gibt es gerade deshalb, weil Betreffzeilen
    /// schlechte Titel sind.
    /// </remarks>
    [Fact]
    public async Task Der_Betreff_bleibt_an_der_Mail_nach_dem_Umbenennen()
    {
        var vorgang = await AnlegenAsync("Ihre Rechnung Nr. ABC", Post("<a-2@example.net>",
            betreff: "Ihre Rechnung Nr. ABC"));

        await Dienst().RenameAsync(vorgang.Id, "Stromabrechnung prüfen");

        var mail = await Dienst().GetMailAsync(vorgang.Id);

        Assert.Equal("Ihre Rechnung Nr. ABC", mail!.Subject);
    }

    /// <summary>
    /// Die Zeile weiß, dass es eine Mail gibt — und sonst nichts von ihr.
    /// </summary>
    /// <remarks>
    /// Der Knopf muss wissen, ob er dasteht. Der Text gehört nicht an die Zeile: Die Liste wird
    /// ganz geladen, und bei vielen Vorgängen lägen ebenso viele Mailtexte auf der Leitung, von
    /// denen höchstens einer gelesen wird.
    /// </remarks>
    [Fact]
    public async Task Die_Zeile_sagt_ob_eine_Mail_dahintersteht()
    {
        await AnlegenAsync("Aus dem Postfach", Post("<a-3@example.net>"));
        await AnlegenAsync("Von Hand", mail: null);

        var liste = await Dienst().GetListAsync();

        Assert.True(liste.Items.Single(i => i.Title == "Aus dem Postfach").HasMail);
        Assert.False(liste.Items.Single(i => i.Title == "Von Hand").HasMail);
    }

    /// <summary>
    /// Ohne Mail gibt es nichts zu lesen — und das sagt der Dienst auch.
    /// </summary>
    [Fact]
    public async Task Ohne_Mail_liefert_der_Dienst_nichts()
    {
        var vorgang = await AnlegenAsync("Von Hand", mail: null);

        Assert.Null(await Dienst().GetMailAsync(vorgang.Id));
    }

    /// <summary>
    /// Dieselbe Mail ein zweites Mal bekommt keinen zweiten Vorgang.
    /// </summary>
    /// <remarks>
    /// Der Fall vom 14.12.2026, und zwar in seiner schwierigen Form: <b>ohne Ziel</b>. Mit Ziel
    /// hätte der ältere Riegel gegriffen. Zurückgegeben wird der vorhandene Vorgang, nicht ein
    /// Fehler — der Aufrufer wollte „ein Vorgang zu dieser Mail“ und nicht „noch einer“.
    /// </remarks>
    [Fact]
    public async Task Dieselbe_Mail_erzeugt_keinen_zweiten_Vorgang()
    {
        var erster = await AnlegenAsync("Erste Einlieferung", Post("<gleich@example.net>"));
        var zweiter = await AnlegenAsync("Zweite Einlieferung", Post("<gleich@example.net>"));

        Assert.Equal(erster.Id, zweiter.Id);
        Assert.Single((await Dienst().GetListAsync()).Items);

        // Der Titel der ersten bleibt. Die zweite Einlieferung ist dieselbe Sache und darf
        // nicht überschreiben, was womöglich schon jemand von Hand benannt hat.
        Assert.Equal("Erste Einlieferung", (await Dienst().GetListAsync()).Items[0].Title);
    }

    /// <summary>
    /// Ein abgehakter Vorgang hält die Stelle nicht besetzt.
    /// </summary>
    /// <remarks>
    /// Wer eine Mail abgehakt hat und sie später erneut einwirft, meint eine neue Aufgabe. Der
    /// Riegel darf nur vor den offenen hängen — sonst verschwände die zweite Einlieferung
    /// stillschweigend hinter einer Zeile, die längst erledigt ist.
    /// </remarks>
    [Fact]
    public async Task Nach_dem_Abhaken_darf_dieselbe_Mail_wieder_einen_Vorgang_erzeugen()
    {
        var erster = await AnlegenAsync("Erste Einlieferung", Post("<wieder@example.net>"));
        await Dienst().SetStateAsync(erster.Id, TaskState.Done);

        var zweiter = await AnlegenAsync("Zweite Einlieferung", Post("<wieder@example.net>"));

        Assert.NotEqual(erster.Id, zweiter.Id);
    }

    /// <summary>
    /// Ohne <c>Message-Id</c> gibt es keine Wiedererkennung — mit Absicht.
    /// </summary>
    /// <remarks>
    /// Manche Nachrichten tragen keinen solchen Kopf. Dann entsteht ein zweiter Vorgang, und
    /// das ist die ehrliche Antwort: <b>Ein Vorgang zu viel ist besser als ein verschluckter.</b>
    /// Auf Betreff und Absender auszuweichen hiesse, eine monatliche Rechnung desselben
    /// Absenders ab dem zweiten Monat verschwinden zu lassen.
    /// </remarks>
    [Fact]
    public async Task Ohne_Kennung_entsteht_ein_zweiter_Vorgang()
    {
        var erster = await AnlegenAsync("Ohne Kopf", Post(kennung: null));
        var zweiter = await AnlegenAsync("Ohne Kopf", Post(kennung: null));

        Assert.NotEqual(erster.Id, zweiter.Id);
    }

    /// <summary>
    /// Fällt der Vorgang, fällt die Mail mit.
    /// </summary>
    /// <remarks>
    /// Sie erklärt ihn und sonst nichts. Stehen zu bleiben hiesse, als Zeile ohne Zugang
    /// weiterzuleben — gelesen werden kann sie nur über ihren Vorgang.
    /// </remarks>
    [Fact]
    public async Task Mit_dem_Vorgang_faellt_die_Mail()
    {
        var vorgang = await AnlegenAsync("Geht wieder weg", Post("<weg@example.net>"));

        using (var context = database.Context())
        {
            context.TaskItems.Remove(
                context.TaskItems.Single(t => t.Id == vorgang.Id));
            await context.SaveChangesAsync();
        }

        using var nachher = database.Context();
        Assert.Empty(nachher.TaskMails);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private TaskService Dienst()
    {
        var context = database.Context();

        return new TaskService(context, clock, new ObjectLabelService(context));
    }

    private static MailOriginRequest Post(
        string? kennung = "<erfunden@example.net>",
        string betreff = "Erfundener Betreff",
        string text = "Was drinsteht.") => new()
    {
        MessageId = kennung,
        Subject = betreff,
        From = "absender@example.net",
        SentAt = new DateTimeOffset(2026, 11, 3, 9, 15, 0, TimeSpan.FromHours(1)),
        Body = text,
    };

    private async Task<TaskItemDto> AnlegenAsync(string titel, MailOriginRequest? mail)
        => await Dienst().CreateAsync(new CreateTaskRequest { Title = titel, Mail = mail });

    public void Dispose() => database.Dispose();
}
