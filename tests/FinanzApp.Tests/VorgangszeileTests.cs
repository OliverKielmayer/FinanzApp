using System.Reflection;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Die Zeile eines Vorgangs ist an beiden Stellen dieselbe.
/// </summary>
/// <remarks>
/// <para>Über <see cref="TaskService"/>s <c>ToDto</c> stand von Anfang an die Zusage: <em>„Eine
/// Aufgabe als Zeile — an einer Stelle, damit zwei Wege dasselbe liefern.“</em> Die Liste hielt
/// sich nicht daran und zählte alle Felder ein zweites Mal auf.</para>
/// <para>Am 09.12.2026 kamen Takt und Abstand dazu. Beide standen im Anlegen und fehlten in der
/// Liste — ein wiederkehrender Vorgang sah dort aus wie jeder andere. Sechzehn Prüfungen waren
/// grün: Sie fragten nach der Frist, und die stand in beiden Aufzählungen.</para>
/// <para><b>Was diese Prüfung tut.</b> Sie vergleicht nicht zwei Felder, sondern alle — über
/// Reflexion. Ein Feld, das jemand in Zukunft nur an einer Stelle füllt, fällt auf, ohne dass
/// hier eine Zeile nachgetragen werden müsste.</para>
/// </remarks>
public sealed class VorgangszeileTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 7);

    /// <summary>
    /// Was das Anlegen zurückgibt, steht genauso in der Liste.
    /// </summary>
    /// <remarks>
    /// <para>Ausgenommen sind die beiden Felder, die allein die Liste kennt: der Betrag, den sie
    /// aus der Sache dahinter holt, und die Zahlungsvorschläge aus dem Abgleich. Beim Anlegen
    /// gibt es weder das eine noch das andere.</para>
    /// <para>Angelegt wird mit einem Wert in jedem Feld, das der Vertrag anbietet — ein Feld,
    /// das auf beiden Seiten leer bleibt, stimmt überein, ohne etwas zu zeigen.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Liste_zeigt_dieselbe_Zeile_wie_das_Anlegen()
    {
        TaskItemDto angelegt;

        using (var context = database.Context())
        {
            angelegt = await Vorgaenge(context).CreateAsync(new CreateTaskRequest
            {
                Title = "Heizung warten",
                Detail = "Brennerwartung durch den Kundendienst",
                DueOn = new DateOnly(2027, 3, 1),
                RepeatUnit = RecurrenceUnit.Year,
                RepeatEvery = 2,
            });
        }

        TaskItemDto inDerListe;

        using (var context = database.Context())
        {
            inDerListe = Assert.Single(
                (await Vorgaenge(context).GetListAsync(TaskState.Open)).Items);
        }

        foreach (var feld in Felder)
        {
            Assert.Equal(
                $"{feld.Name}={feld.GetValue(angelegt)}",
                $"{feld.Name}={feld.GetValue(inDerListe)}");
        }
    }

    /// <summary>
    /// Die Prüfung sieht genug Felder, um etwas zu bedeuten.
    /// </summary>
    /// <remarks>
    /// Liefe die Schleife über eine leere Menge — weil der Vertrag umgebaut wurde oder die
    /// Ausnahmeliste zu weit greift —, wäre sie still und grün. Die Zahl steht bewusst niedrig:
    /// Sie soll nicht bei jedem neuen Feld angefasst werden müssen, sondern verhindern, dass
    /// die Messung eines Tages ins Leere läuft.
    /// </remarks>
    [Fact]
    public void Die_Pruefung_vergleicht_mehr_als_eine_Handvoll_Felder()
        => Assert.True(Felder.Count >= 8, $"Nur {Felder.Count} Felder im Vergleich.");

    /// <summary>
    /// Takt und Abstand sind dabei.
    /// </summary>
    /// <remarks>
    /// Die Schleife oben nennt kein Feld beim Namen, und das ist ihre Stärke. Diese Zeile nennt
    /// die beiden, an denen es aufgefallen ist — damit beim nächsten Umbau nicht jemand die
    /// Wiederholung aus dem Vertrag nimmt und die Prüfung darüber weiter grün bleibt.
    /// </remarks>
    [Fact]
    public void Takt_und_Abstand_gehoeren_zur_Zeile()
    {
        Assert.Contains(Felder, f => f.Name == nameof(TaskItemDto.RepeatUnit));
        Assert.Contains(Felder, f => f.Name == nameof(TaskItemDto.RepeatEvery));
    }

    /// <summary>Was allein die Liste kennt — beim Anlegen gibt es das nicht.</summary>
    private static readonly string[] NurInDerListe =
    [
        nameof(TaskItemDto.Amount),
        nameof(TaskItemDto.PaymentSuggestions),
    ];

    private static IReadOnlyList<PropertyInfo> Felder =>
    [
        .. typeof(TaskItemDto)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => !NurInDerListe.Contains(p.Name))
            .OrderBy(p => p.Name),
    ];

    private TaskService Vorgaenge(FinanzAppDbContext context)
        => new(context, clock, new ObjectLabelService(context));

    public void Dispose() => database.Dispose();
}
