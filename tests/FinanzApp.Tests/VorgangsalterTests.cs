using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Client.Pages;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;

namespace FinanzApp.Tests;

/// <summary>
/// An der Vorgangszeile steht, wann der Vorgang entstanden ist.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 14.12.2026 wurde eine Mail ein zweites Mal in den
/// Postfachordner geschoben. Der Anhang lag schon in der Ablage und wurde nicht noch einmal
/// abgelegt — aber ein zweiter Vorgang entstand. Auf dem Schirm standen danach zwei Zeilen zu
/// derselben Mail, und beide trugen dasselbe Datum: das der <em>Mail</em>. Welche die neue
/// war, war nicht zu sehen. Der Entstehungstag stand nirgends.</para>
/// <para><b>Was hier bewacht wird.</b> Dass der Tag an der Zeile steht, dass er klein
/// geschrieben hinter „angelegt“ passt, und dass er bis in die <em>Liste</em> kommt — nicht
/// nur in die Zeile, die beim Anlegen zurückgegeben wird. Zwei Wege zur selben Zeile sind in
/// dieser Anwendung schon einmal auseinandergelaufen, und keine Prüfung sah es.</para>
/// <para><b>Warum gegen <see cref="Tasks.Describe"/> und nicht gegen den Quelltext der
/// Seite.</b> Eine Prüfung, die die Datei nach einem Wort durchsucht, findet es auch dann
/// noch, wenn es an der Stelle, auf die es ankommt, längst fehlt. Das ist in dieser Anwendung
/// dreimal passiert. Hier wird die fertige Zeile gelesen.</para>
/// </remarks>
public sealed class VorgangsalterTests : IDisposable
{
    private static readonly DateOnly Heute = new(2026, 12, 14);

    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 14);

    /// <summary>
    /// Der Fall vom 14.12.2026: zwei Zeilen, dieselbe Mail, derselbe Text.
    /// </summary>
    /// <remarks>
    /// Ohne den Entstehungstag sind die beiden Zeilen Zeichen für Zeichen gleich — und die
    /// Frage „welche ist die neue?“ hat am Schirm keine Antwort.
    /// </remarks>
    [Fact]
    public void Zwei_Zeilen_zur_selben_Sache_unterscheiden_sich()
    {
        const string gleich = "Mail von dienst@beispiel.de vom 19.11.2026 · 1 Anhang";

        var alt = Tasks.Describe(Zeile(gleich, Heute.AddDays(-23)), Heute);
        var neu = Tasks.Describe(Zeile(gleich, Heute), Heute);

        Assert.NotEqual(alt, neu);
    }

    /// <summary>
    /// „angelegt heute“ — klein, weil ein Wort mitten im Satz steht.
    /// </summary>
    /// <remarks>
    /// Und mit dem Wort „angelegt“ davor: Ein blosses „Heute“ am Ende der Zeile läse sich wie
    /// eine Frist, und „heute fällig“ steht zwei Felder weiter in derselben Zeile.
    /// </remarks>
    [Fact]
    public void Von_heute_steht_klein_hinter_dem_Wort_angelegt()
    {
        var zeile = Tasks.Describe(Zeile("Irgendwas", Heute), Heute);

        Assert.EndsWith("angelegt heute", zeile, StringComparison.Ordinal);
    }

    /// <summary>
    /// „vor 3 Tagen“ — der Tag bleibt gross.
    /// </summary>
    /// <remarks>
    /// Die Falle beim Kleinschreiben: Wer das ganze Wort kleinschreibt, bekommt „vor 3 tagen“.
    /// Im Deutschen ist das falsch, und es fällt niemandem auf, der nur „heute“ geprüft hat.
    /// </remarks>
    [Fact]
    public void Die_Tage_bleiben_gross_geschrieben()
    {
        var zeile = Tasks.Describe(Zeile("Irgendwas", Heute.AddDays(-3)), Heute);

        Assert.EndsWith("angelegt vor 3 Tagen", zeile, StringComparison.Ordinal);
    }

    /// <summary>
    /// Ab einer Woche das Datum — „vor dreiundzwanzig Tagen“ wäre selbst eine Rechenaufgabe.
    /// </summary>
    [Fact]
    public void Was_laenger_her_ist_bekommt_sein_Datum()
    {
        var zeile = Tasks.Describe(Zeile("Irgendwas", new DateOnly(2026, 11, 3)), Heute);

        Assert.EndsWith("angelegt 03.11.2026", zeile, StringComparison.Ordinal);
    }

    /// <summary>
    /// Der Tag steht hinter dem, was zu tun ist — nicht davor.
    /// </summary>
    /// <remarks>
    /// Er sagt am wenigsten darüber, was zu tun ist. Vorn verdrängte er die Angabe, derentwegen
    /// die Zeile überhaupt gelesen wird.
    /// </remarks>
    [Fact]
    public void Der_Tag_steht_hinter_der_Sache()
    {
        var zeile = Tasks.Describe(Zeile("Mail von dienst@beispiel.de · 1 Anhang", Heute), Heute);

        Assert.StartsWith("Mail von dienst@beispiel.de · 1 Anhang", zeile, StringComparison.Ordinal);
    }

    /// <summary>
    /// Und er kommt bis in die Liste.
    /// </summary>
    /// <remarks>
    /// <para>Die Liste legt über jede Zeile das, was nur sie kennt. Am 09.12.2026 stand dort
    /// eine zweite Aufzählung aller Felder, und zwei neue gingen der Liste dadurch still
    /// verloren — die Prüfungen fragten nach der Frist, und die stand in beiden
    /// Aufzählungen.</para>
    /// <para>Diese Prüfung geht deshalb durch den echten Dienst und nicht an ihm vorbei.</para>
    /// </remarks>
    [Fact]
    public async Task Der_Entstehungstag_kommt_bis_in_die_Liste()
    {
        using (var context = database.Context())
        {
            context.TaskItems.Add(new TaskItem
            {
                HouseholdId = database.HouseholdId,
                Title = "Von Hand",
                Source = TaskSource.Manual,
                State = TaskState.Open,
                CreatedAt = new DateTime(2026, 11, 3, 9, 15, 0, DateTimeKind.Unspecified),
            });

            await context.SaveChangesAsync();
        }

        using var lesen = database.Context();
        var liste = await new TaskService(lesen, clock, new ObjectLabelService(lesen)).GetListAsync();

        var vorgang = Assert.Single(liste.Items, i => i.Title == "Von Hand");

        Assert.Equal(new DateOnly(2026, 11, 3), vorgang.CreatedOn);
    }

    /// <summary>
    /// Die Staffelung steht an einer Stelle, und der Startbildschirm liest dieselbe.
    /// </summary>
    /// <remarks>
    /// Bis zum 14.12.2026 stand sie im Startbildschirm. Eine zweite Abschrift wäre still
    /// auseinandergelaufen: Beide Fassungen sähen für sich richtig aus.
    /// </remarks>
    [Fact]
    public void Der_Startbildschirm_liest_dieselbe_Staffelung()
    {
        var tag = Heute.AddDays(-2);

        Assert.Equal(GermanFormat.Wann(tag, Heute), Dashboard.Wann(tag, Heute));
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private static TaskItemDto Zeile(string detail, DateOnly entstanden) => new()
    {
        Id = 1,
        Title = "Vorgang",
        Detail = detail,
        CreatedOn = entstanden,
        HasMail = false,
        State = TaskState.Open,
        Source = TaskSource.Manual,
        DaysOverdue = 0,
    };

    public void Dispose() => database.Dispose();
}
