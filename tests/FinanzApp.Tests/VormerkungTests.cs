using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Client.Pages;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Eine gesetzte Erinnerung steht an der Vorgangszeile, bevor sie greift.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 21.12.2026 wurde an einem Vorgang an einem Vorgang eine Frist gesetzt
/// und dazu ein Vorlauf von einigen Wochen. Der Satz, der das bestätigt,
/// steht nur im geöffneten Fristfeld und verschwindet mit dem Speichern. Danach war an der
/// Zeile nichts mehr davon zu sehen — und das wäre monatelang so geblieben, bis der
/// Stichtag erreicht ist und <c>RemindsNow</c> das Wort „erinnert" anhängt. Wer vormerkt,
/// konnte nicht nachsehen, ob es angekommen war.</para>
/// <para><b>Was hier bewacht wird.</b> Dass die Vormerkung an der Zeile steht, dass sie
/// nicht neben „erinnert" steht (zweimal dasselbe an einer Zeile), dass ein erledigter
/// nichts mehr vormerkt, und dass der Stichtag <em>zurück</em>gerechnet wird. Ein
/// Vorzeichenfehler ergibt einen Tag nach der Frist — und sieht in der Zeile völlig
/// plausibel aus.</para>
/// <para><b>Warum gegen <see cref="Tasks.Describe"/> und zusätzlich über den Dienst.</b>
/// Eine Prüfung, die den Quelltext nach einem Wort durchsucht, findet es auch dann noch,
/// wenn es an der Stelle, auf die es ankommt, längst fehlt. Und zwei Wege zur selben Zeile
/// sind in dieser Anwendung schon auseinandergelaufen: Die letzte Prüfung geht deshalb
/// durch die Datenbank.</para>
/// </remarks>
public sealed class VormerkungTests : IDisposable
{
    private static readonly DateOnly Heute = new(2026, 12, 21);

    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 21);

    /// <summary>
    /// Der Fall vom 21.12.2026: Frist in sieben Wochen, vierzehn Tage Vorlauf.
    /// </summary>
    [Fact]
    public void Eine_gesetzte_Erinnerung_steht_an_der_Zeile()
    {
        var zeile = Tasks.Describe(Vorgemerkt(new DateOnly(2027, 6, 15), 21), Heute);

        Assert.Contains("erinnert ab 25.05.2027", zeile, StringComparison.Ordinal);
    }

    /// <summary>
    /// Zurück, nicht vor: Der Stichtag liegt vor der Frist.
    /// </summary>
    /// <remarks>
    /// Die Falle ist das Vorzeichen. <c>frist.AddDays(vorlauf)</c> ergibt den 06.07.2027 —
    /// ein Datum, das in der Zeile genauso glaubwürdig aussieht wie das richtige und erst
    /// auffällt, wenn die Erinnerung zwei Wochen zu spät kommt.
    /// </remarks>
    [Fact]
    public void Der_Stichtag_liegt_vor_der_Frist()
    {
        var frist = new DateOnly(2027, 6, 15);
        var stichtag = Tasks.Vormerkung(Vorgemerkt(frist, 21), Heute);

        Assert.NotNull(stichtag);
        Assert.True(stichtag < frist,
            $"Der Stichtag {stichtag:dd.MM.yyyy} liegt nicht vor der Frist {frist:dd.MM.yyyy}. "
            + "Vermutlich wird der Vorlauf addiert statt abgezogen.");
        Assert.Equal(21, frist.DayNumber - stichtag!.Value.DayNumber);
    }

    /// <summary>
    /// Ab dem Stichtag sagt die Zeile „erinnert" — und nur das.
    /// </summary>
    /// <remarks>
    /// Stünde beides da, läse die Zeile „erinnert · erinnert ab 21.12.2026". Dieselbe
    /// Auskunft zweimal, einmal davon im Futur, obwohl es soweit ist.
    /// </remarks>
    [Fact]
    public void Ab_dem_Stichtag_steht_die_Vormerkung_nicht_mehr_daneben()
    {
        var greift = Vorgemerkt(Heute.AddDays(21), 21);
        greift = greift with { RemindsNow = true };

        var zeile = Tasks.Describe(greift, Heute);

        Assert.Contains("erinnert", zeile, StringComparison.Ordinal);
        Assert.DoesNotContain("erinnert ab", zeile, StringComparison.Ordinal);
        Assert.Null(Tasks.Vormerkung(greift, Heute));
    }

    /// <summary>
    /// Ein erledigter merkt nichts mehr vor.
    /// </summary>
    /// <remarks>
    /// Dieselbe Begründung wie am Serverstück, das <c>RemindsNow</c> rechnet: Sonst stünde
    /// ein abgehakter Vorgang noch mit einem künftigen Termin da, und das Abhaken wäre
    /// folgenlos.
    /// </remarks>
    [Fact]
    public void Ein_erledigter_merkt_nichts_mehr_vor()
    {
        var fertig = Vorgemerkt(new DateOnly(2027, 6, 15), 21) with { State = TaskState.Done };

        Assert.Null(Tasks.Vormerkung(fertig, Heute));
        Assert.DoesNotContain("erinnert ab", Tasks.Describe(fertig, Heute), StringComparison.Ordinal);
    }

    /// <summary>
    /// Ohne Vorlauf steht nichts — eine Frist allein ist keine Erinnerung.
    /// </summary>
    [Fact]
    public void Eine_Frist_ohne_Vorlauf_merkt_nichts_vor()
    {
        var nurFrist = Vorgemerkt(new DateOnly(2027, 6, 15), null);

        Assert.Null(Tasks.Vormerkung(nurFrist, Heute));
        Assert.DoesNotContain("erinnert", Tasks.Describe(nurFrist, Heute), StringComparison.Ordinal);
    }

    /// <summary>
    /// Der ganze Weg: durch die Datenbank, durch den Dienst, bis in die Zeile.
    /// </summary>
    /// <remarks>
    /// Die vier Prüfungen darüber bauen die Zeile aus einem von Hand gefüllten Satz. Das
    /// zeigt nicht, dass der Vorlauf den Weg vom Datensatz bis dorthin überhaupt findet —
    /// und genau dort ist in dieser Anwendung schon einmal ein Feld ohne Leser
    /// zurückgeblieben.
    /// </remarks>
    [Fact]
    public async Task Der_Vorlauf_kommt_aus_der_Datenbank_bis_in_die_Zeile()
    {
        using (var context = database.Context())
        {
            context.TaskItems.Add(new TaskItem
            {
                HouseholdId = database.HouseholdId,
                Title = "Vorgemerkt",
                Source = TaskSource.Manual,
                State = TaskState.Open,
                DueOn = new DateOnly(2027, 6, 15),
                RemindDaysBefore = 21,
                CreatedAt = new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Unspecified),
            });

            await context.SaveChangesAsync();
        }

        using var lesen = database.Context();
        var liste = await new TaskService(lesen, clock, new ObjectLabelService(lesen)).GetListAsync();

        var vorgang = Assert.Single(liste.Items, i => i.Title == "Vorgemerkt");

        Assert.Equal(21, vorgang.RemindDaysBefore);
        Assert.Contains("erinnert ab 25.05.2027", Tasks.Describe(vorgang, Heute),
            StringComparison.Ordinal);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private static TaskItemDto Vorgemerkt(DateOnly frist, int? vorlauf) => new()
    {
        Id = 1,
        Title = "Vorgang",
        CreatedOn = new DateOnly(2026, 11, 21),
        HasMail = false,
        State = TaskState.Open,
        Source = TaskSource.Manual,
        DueOn = frist,
        RemindDaysBefore = vorlauf,
        DaysOverdue = 0,
    };

    public void Dispose() => database.Dispose();
}
