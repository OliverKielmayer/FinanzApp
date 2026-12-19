using System.Reflection;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Die Mail hängt am Beleg, mit dem sie kam.
/// </summary>
/// <remarks>
/// <para>Am 19.12.2026 entschieden: Ein Anhang aus dem Postfach geht zuerst in den Eingang
/// und wird dort angesehen. Ein Vorgang entsteht erst, wenn jemand Handlungsbedarf sieht.
/// Bis dahin hätte die Mail nirgends gelegen — und bei einer Rechnung oder einer Frist steht
/// die oft nur in ihr und nicht im Anhang.</para>
/// <para>Geprüft wird darum beides: dass der Umschlag am Beleg ankommt, und dass ein später
/// angelegter Vorgang ihn erbt, ohne dass ihn jemand noch einmal mitschicken muss.</para>
/// </remarks>
public sealed class UmschlagAmBelegTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 19);

    private static MailOriginRequest Post(string betreff = "Rechnung zu Ihrem Kaufvertrag")
        => new()
        {
            MessageId = "<abc123@beispiel.invalid>",
            Subject = betreff,
            From = "Beispiel Versand <keine-antwort@beispiel.invalid>",
            SentAt = new DateTimeOffset(2026, 12, 11, 9, 30, 0, TimeSpan.FromHours(1)),
            Body = "Ihre Rechnung ist am 05.01.2027 fällig.",
            FromHtml = true,
        };

    /// <summary>
    /// Kein Feld bleibt beim Abschreiben liegen.
    /// </summary>
    /// <remarks>
    /// Die Form, nicht die Aufzählung: Geprüft wird über die Schnittstelle und nicht über eine
    /// Liste von Feldnamen. Käme morgen ein siebtes Feld dazu und schriebe es niemand, bliebe
    /// eine Liste grün — sie kennt das neue Feld nicht. Diese Prüfung kennt es.
    /// </remarks>
    [Fact]
    public void Der_Umschlag_laesst_kein_Feld_aus()
    {
        var jetzt = new DateTime(2026, 12, 19, 11, 0, 0);
        IMailOrigin[] traeger =
        [
            MailOrigins.FuerVorgang(new TaskItem { Title = "Vorgang" }, Post(), jetzt),
            MailOrigins.FuerBeleg(7, Post(), jetzt),
        ];

        foreach (var umschlag in traeger)
        {
            foreach (var feld in typeof(IMailOrigin).GetProperties())
            {
                var wert = feld.GetValue(umschlag);

                Assert.True(
                    wert is not null && !Equals(wert, Leerwert(feld.PropertyType)),
                    $"{umschlag.GetType().Name}.{feld.Name} wurde nicht geschrieben.");
            }
        }
    }

    /// <summary>Was in einem Feld stünde, wenn es niemand geschrieben hätte.</summary>
    private static object? Leerwert(Type art)
        => art == typeof(string) ? string.Empty
            : art.IsValueType ? Activator.CreateInstance(art)
            : null;

    [Fact]
    public void Beide_Traeger_bekommen_dieselben_Angaben()
    {
        var jetzt = new DateTime(2026, 12, 19, 11, 0, 0);
        var post = Post();

        var amVorgang = MailOrigins.FuerVorgang(new TaskItem { Title = "Vorgang" }, post, jetzt);
        var amBeleg = MailOrigins.FuerBeleg(7, post, jetzt);

        foreach (var feld in typeof(IMailOrigin).GetProperties())
        {
            Assert.Equal(feld.GetValue(amVorgang), feld.GetValue(amBeleg));
        }
    }

    /// <summary>
    /// Ein langer Betreff wird gekürzt, und zwar für beide Träger gleich.
    /// </summary>
    /// <remarks>
    /// Stünde das Kürzen zweimal da, könnte dieselbe Mail je nach Weg anders abschneiden — und
    /// auf dem Weg ohne Kürzung wirft die Datenbank sie zurück.
    /// </remarks>
    [Fact]
    public void Ein_zu_langer_Betreff_wird_auf_beiden_Wegen_gleich_gekuerzt()
    {
        var jetzt = new DateTime(2026, 12, 19, 11, 0, 0);
        var post = Post(new string('a', 500));

        Assert.Equal(
            MailOrigins.Feldlaenge,
            MailOrigins.FuerVorgang(new TaskItem { Title = "V" }, post, jetzt).Subject.Length);
        Assert.Equal(
            MailOrigins.Feldlaenge,
            MailOrigins.FuerBeleg(7, post, jetzt).Subject.Length);
    }

    [Fact]
    public async Task Der_Vorgang_erbt_den_Umschlag_vom_Beleg()
    {
        var beleg = await BelegMitUmschlagAsync();

        using var context = database.Context();
        var vorgang = await new TaskService(context, clock, new ObjectLabelService(context))
            .CreateAsync(new CreateTaskRequest
            {
                Title = "Rechnung prüfen",
                SourceType = LinkTargetType.Document,
                SourceId = beleg,
            });

        Assert.True(vorgang.HasMail);

        var mail = context.TaskMails.Single(m => m.TaskItemId == vorgang.Id);
        Assert.Equal(Post().Subject, mail.Subject);
        Assert.Equal(Post().Body, mail.Body);
        Assert.True(mail.FromHtml);
    }

    /// <summary>Ohne Beleg als Quelle gibt es nichts zu erben.</summary>
    [Fact]
    public async Task Ein_Vorgang_aus_einem_Vertrag_erbt_keinen_Umschlag()
    {
        await BelegMitUmschlagAsync();

        using var context = database.Context();
        var vorgang = await new TaskService(context, clock, new ObjectLabelService(context))
            .CreateAsync(new CreateTaskRequest
            {
                Title = "Kündigen",
                SourceType = LinkTargetType.Contract,
                SourceId = 1,
            });

        Assert.False(vorgang.HasMail);
        Assert.Empty(context.TaskMails.Where(m => m.TaskItemId == vorgang.Id));
    }

    /// <summary>
    /// Ein mitgeschickter Umschlag schlägt den am Beleg.
    /// </summary>
    /// <remarks>
    /// Wer ausdrücklich eine Mail mitgibt, meint sie — und nicht die, mit der der Beleg
    /// irgendwann hereinkam.
    /// </remarks>
    [Fact]
    public async Task Eine_mitgeschickte_Mail_geht_vor()
    {
        var beleg = await BelegMitUmschlagAsync();

        using var context = database.Context();
        var vorgang = await new TaskService(context, clock, new ObjectLabelService(context))
            .CreateAsync(new CreateTaskRequest
            {
                Title = "Anderes",
                SourceType = LinkTargetType.Document,
                SourceId = beleg,
                Mail = Post("Ein ganz anderer Betreff"),
            });

        Assert.Equal(
            "Ein ganz anderer Betreff",
            context.TaskMails.Single(m => m.TaskItemId == vorgang.Id).Subject);
    }

    /// <summary>Legt einen Beleg an und hängt ihm den Umschlag an.</summary>
    private async Task<int> BelegMitUmschlagAsync()
    {
        using var context = database.Context();
        var dokument = new Document
        {
            Title = "Rechnung zu Ihrem Kaufvertrag",
            RelativePath = "Sonstiges/480000111222.pdf",
            FileName = "480000111222.pdf",
            CreatedAt = clock.Now,
        };

        context.Documents.Add(dokument);
        await context.SaveChangesAsync();

        context.DocumentMails.Add(MailOrigins.FuerBeleg(dokument.Id, Post(), clock.Now));
        await context.SaveChangesAsync();

        return dokument.Id;
    }

    public void Dispose() => database.Dispose();
}
