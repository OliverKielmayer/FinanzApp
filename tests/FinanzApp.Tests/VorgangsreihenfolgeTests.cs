using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// In welcher Reihenfolge die Vorgänge stehen — vor allem die ohne Frist.
/// </summary>
/// <remarks>
/// <para>Die Liste sortiert nach Zustand, Überfälligkeit, Erinnerung, Einstufung und Frist.
/// Danach hörte sie bis zum 15.12.2026 auf. Fast jeder offene Vorgang kommt aber erst dort an:
/// Er hat keine Frist, keine Einstufung und ist nicht überfällig. Für sie alle entschied damit
/// nichts mehr — <c>OrderBy</c> ist stabil, also blieben sie in der Ordnung stehen, in der die
/// Datenbank sie liefert.</para>
/// <para>Das ist keine Reihenfolge, sondern das Fehlen einer. Dass es nach Id und damit nach
/// Alter aussah, war ein Nebenprodukt von SQLite und keine Zusage — und es ging schief: Ein
/// frisch entstandener Vorgang stand als Letzter der ganzen Liste, wo ihn niemand sucht.</para>
/// <para><b>Warum die Prüfungen durch den echten Dienst gehen.</b> Eine Reihenfolge lässt sich
/// nicht an einem Quelltext ablesen. <c>ThenByDescending</c> im Code zu finden hieße nur, dass
/// die Zeile dasteht — nicht, dass sie wirkt. Zwei der Prüfungen legen deshalb die Vorgänge
/// absichtlich in einer anderen Ordnung an, als sie herauskommen sollen: Ohne echte Sortierung
/// liefert der Dienst die Einlegereihenfolge zurück, und sie werden rot.</para>
/// </remarks>
public sealed class VorgangsreihenfolgeTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 15);

    /// <summary>
    /// Der zuletzt entstandene Vorgang ohne Frist steht oben.
    /// </summary>
    /// <remarks>
    /// Die Einlegereihenfolge ist absichtlich eine andere als die erwartete: Der mittlere Tag
    /// kommt zuletzt in die Datenbank. Gibt der Dienst „Alt, Neu, Mitte“ zurück, hat er gar
    /// nicht sortiert, sondern durchgereicht.
    /// </remarks>
    [Fact]
    public async Task Der_neueste_Vorgang_ohne_Frist_steht_oben()
    {
        await AnlegenAsync("Alt", new DateTime(2026, 12, 1, 8, 0, 0));
        await AnlegenAsync("Neu", new DateTime(2026, 12, 10, 8, 0, 0));
        await AnlegenAsync("Mitte", new DateTime(2026, 12, 5, 8, 0, 0));

        Assert.Equal(["Neu", "Mitte", "Alt"], await TitelAsync());
    }

    /// <summary>
    /// Am selben Tag entscheidet, was später eingetragen wurde.
    /// </summary>
    /// <remarks>
    /// Der Tag allein reicht nicht: Ein Abgleich legt alles, was er findet, in derselben Minute
    /// an. Ohne die Id als zweiten Schlüssel bliebe innerhalb eines Tages wieder die Datenbank
    /// übrig — der Mangel wäre kleiner, nicht weg.
    /// </remarks>
    [Fact]
    public async Task Am_selben_Tag_entscheidet_die_spaetere_Eintragung()
    {
        await AnlegenAsync("Frueh", new DateTime(2026, 12, 9, 7, 0, 0));
        await AnlegenAsync("Spaet", new DateTime(2026, 12, 9, 22, 0, 0));

        Assert.Equal(["Spaet", "Frueh"], await TitelAsync());
    }

    /// <summary>
    /// Eine Frist schlägt das Alter.
    /// </summary>
    /// <remarks>
    /// Der neue Schlüssel steht hinter der Frist und darf sie nicht aushebeln. Ein fristloser
    /// Vorgang von heute bleibt unter einem, der einen Termin trägt — auch wenn der viel älter
    /// ist.
    /// </remarks>
    [Fact]
    public async Task Eine_Frist_schlaegt_das_Alter()
    {
        await AnlegenAsync("Mit Frist", new DateTime(2026, 11, 2, 8, 0, 0),
            faellig: new DateOnly(2027, 3, 1));
        await AnlegenAsync("Ohne Frist, von heute", new DateTime(2026, 12, 15, 8, 0, 0));

        Assert.Equal(["Mit Frist", "Ohne Frist, von heute"], await TitelAsync());
    }

    /// <summary>
    /// Was überfällig ist, bleibt ganz oben — auch wenn es das Älteste ist.
    /// </summary>
    /// <remarks>
    /// Die Prüfung sichert den Schlüssel ab, der weiter oben steht. Eine verpasste Frist macht
    /// nichts mehr besser, und daran ändert ein neuer Schlussschlüssel nichts.
    /// </remarks>
    [Fact]
    public async Task Ueberfaelliges_bleibt_ganz_oben()
    {
        await AnlegenAsync("Laengst faellig", new DateTime(2026, 10, 1, 8, 0, 0),
            faellig: new DateOnly(2026, 11, 30));
        await AnlegenAsync("Heute entstanden", new DateTime(2026, 12, 15, 8, 0, 0));

        Assert.Equal(["Laengst faellig", "Heute entstanden"], await TitelAsync());
    }

    /// <summary>
    /// Die Reihenfolge hängt nicht daran, in welcher Ordnung die Datenbank liefert.
    /// </summary>
    /// <remarks>
    /// <para>Das ist der Kern des Mangels, und die Prüfung ist so gebaut, dass sie ihn trifft:
    /// Ältestes zuerst in die Datenbank, Id und Entstehungstag steigen also gemeinsam. Erwartet
    /// wird genau die Umkehrung. Wer nicht sortiert, reicht die Einlegereihenfolge durch und
    /// liefert „A, B, C, D, E“ — gemessen, nicht vermutet: In einem ersten Entwurf stand der
    /// älteste Vorgang zuletzt, Einlege- und Sollreihenfolge fielen zusammen, und die Prüfung
    /// hätte selbst ohne jede Sortierung bestanden.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Reihenfolge_haengt_nicht_an_der_Einlegeordnung()
    {
        for (var i = 0; i < 5; i++)
        {
            await AnlegenAsync(
                ((char)('A' + i)).ToString(),
                new DateTime(2026, 12, 7 + i, 8, 0, 0));
        }

        Assert.Equal(["E", "D", "C", "B", "A"], await TitelAsync());
    }

    /// <summary>
    /// Der Tag an der Zeile und die Reihenfolge sagen dasselbe.
    /// </summary>
    /// <remarks>
    /// Seit dem 14.12.2026 trägt jede Zeile ihren Entstehungstag. Liefe die Liste nach einem
    /// anderen Schlüssel, stünde am Schirm eine Begründung, die nicht stimmt — und das wäre
    /// schlimmer als gar keine. Die Prüfung liest nicht den Quelltext, sondern vergleicht, was
    /// der Dienst ausgibt, mit sich selbst.
    /// </remarks>
    [Fact]
    public async Task Die_Tage_an_den_Zeilen_fallen_monoton()
    {
        await AnlegenAsync("Eins", new DateTime(2026, 12, 2, 8, 0, 0));
        await AnlegenAsync("Zwei", new DateTime(2026, 12, 12, 8, 0, 0));
        await AnlegenAsync("Drei", new DateTime(2026, 12, 7, 8, 0, 0));

        var tage = (await ListeAsync()).Items.Select(i => i.CreatedOn).ToList();

        Assert.Equal(tage.OrderByDescending(t => t).ToList(), tage);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein von Hand angelegter Vorgang ohne Ziel — die Form, die den Mangel trug.
    /// </summary>
    /// <remarks>
    /// Einzeln gespeichert und nicht in einem Zug, damit die Id in der Reihenfolge der Aufrufe
    /// steigt. Genau darauf beruhen die Prüfungen, die verkehrt herum einlegen.
    /// </remarks>
    private async Task AnlegenAsync(string titel, DateTime entstanden, DateOnly? faellig = null)
    {
        using var context = database.Context();

        context.TaskItems.Add(new TaskItem
        {
            HouseholdId = database.HouseholdId,
            Title = titel,
            TitleEdited = true,
            Source = TaskSource.Manual,
            State = TaskState.Open,
            DueOn = faellig,
            CreatedAt = entstanden,
        });

        await context.SaveChangesAsync();
    }

    private async Task<TaskListDto> ListeAsync()
    {
        var context = database.Context();

        return await new TaskService(context, clock, new ObjectLabelService(context))
            .GetListAsync();
    }

    private async Task<List<string>> TitelAsync() =>
        [.. (await ListeAsync()).Items.Select(i => i.Title)];

    public void Dispose() => database.Dispose();
}
