using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Benutzer und Person sind zwei Dinge.
/// </summary>
/// <remarks>
/// <para>Ein Benutzer meldet sich an; eine Person ist jemand, über den der Haushalt Daten führt.
/// Solange beides dasselbe Feld war, ließ sich ein mitversichertes Kind nicht abbilden, ohne ihm
/// einen Zugang zu geben.</para>
/// <para>Was hier geprüft wird, ist deshalb nicht „die Tabelle existiert“, sondern die drei
/// Eigenschaften, wegen derer sie überhaupt angelegt wurde.</para>
/// </remarks>
public sealed class PersonTests : IDisposable
{
    private readonly TestDatabase db = new();

    /// <summary>
    /// Legt den eigenen Haushalt als Zeile an.
    /// </summary>
    /// <remarks>
    /// <see cref="TestDatabase"/> merkt sich nur die Kennung, es gibt die Zeile nicht an. Für
    /// eine Person reicht das — sie führt keinen Fremdschlüssel dorthin. Ein Benutzer führt
    /// einen, und ohne diese Zeile scheitert jeder Test, der einen anlegt.
    ///
    /// Die Zusicherung hält die Annahme fest, auf der die Haushaltsprüfung steht: Der erste
    /// angelegte Haushalt bekommt genau die Kennung, unter der die Tests lesen. Fiele das
    /// auseinander, prüfte der Fremdheitstest nichts mehr — er läse dann denselben Haushalt,
    /// in den er geschrieben hat.
    /// </remarks>
    public PersonTests()
        => Assert.Equal(db.HouseholdId, db.AddHousehold("Eigener Haushalt"));

    public void Dispose() => db.Dispose();

    // ── Der Grund für die Trennung ─────────────────────────────────────────────────────────

    /// <summary>
    /// Eine Person braucht keinen Zugang.
    /// </summary>
    /// <remarks>
    /// Der Normalfall für mitversicherte Angehörige. Wäre <c>UserId</c> pflichtig, ginge genau
    /// das nicht — und die ganze Trennung wäre sinnlos.
    /// </remarks>
    [Fact]
    public void Eine_Person_ohne_Zugang_ist_moeglich()
    {
        using (var schreiben = db.Context())
        {
            schreiben.People.Add(Kind("Mitversichertes Kind"));
            schreiben.SaveChanges();
        }

        using var lesen = db.Context();
        var person = lesen.People.Single();

        Assert.Null(person.UserId);
        Assert.Equal("Mitversichertes Kind", person.DisplayName);
    }

    /// <summary>
    /// Zwei Personen ohne Zugang stören einander nicht.
    /// </summary>
    /// <remarks>
    /// <para>Der Normalfall sind mehrere mitversicherte Angehörige, und keiner von ihnen hat
    /// einen Zugang. Auf <c>UserId</c> liegt ein eindeutiger Index — er darf diesen Fall nicht
    /// verhindern.</para>
    /// <para><b>Was dieser Test nicht zeigt.</b> Er wird <em>nicht</em> rot, wenn jemand die
    /// Bedingung <c>WHERE UserId IS NOT NULL</c> aus der Indexdefinition entfernt: SQLite hält
    /// zwei leere Werte ohnehin für verschieden. Nachgemessen am 07.12.2026 — ohne den Filter
    /// blieb dieser Test grün. Die Bedingung steht dort allein für einen Ablagewechsel, und das
    /// kann hier nichts prüfen.</para>
    /// <para><b>Was er zeigt.</b> Er wird rot, sobald jemand <c>UserId</c> pflichtig macht —
    /// gemessen, nicht gemeint: mit <c>IsRequired()</c> fielen vier der fünf Prüfungen dieser
    /// Klasse.</para>
    /// </remarks>
    [Fact]
    public void Zwei_Personen_ohne_Zugang_stoeren_einander_nicht()
    {
        using var schreiben = db.Context();
        schreiben.People.Add(Kind("Erstes Kind"));
        schreiben.People.Add(Kind("Zweites Kind"));

        schreiben.SaveChanges();

        Assert.Equal(2, schreiben.People.Count());
    }

    /// <summary>
    /// Ein Zugang gehört zu höchstens einer Person.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zum Test darüber: Wo ein Benutzer steht, greift die Eindeutigkeit sehr
    /// wohl. Zwei Personen auf denselben Zugang zeigen zu lassen, hieße, dass eine Freigabe
    /// nicht mehr eindeutig einem Menschen zuzuordnen ist.
    /// </remarks>
    [Fact]
    public void Ein_Zugang_gehoert_zu_hoechstens_einer_Person()
    {
        var benutzer = BenutzerAnlegen("doppelt@example.invalid");

        using var schreiben = db.Context();
        schreiben.People.Add(Kind("Erster Eintrag", benutzer));
        schreiben.People.Add(Kind("Zweiter Eintrag", benutzer));

        Assert.Throws<DbUpdateException>(() => schreiben.SaveChanges());
    }

    // ── Die Trennung der Haushalte ─────────────────────────────────────────────────────────

    /// <summary>
    /// Eine Person des Nachbarhaushalts bleibt unsichtbar.
    /// </summary>
    /// <remarks>
    /// Die Person trägt <see cref="IHouseholdOwned"/> und bekommt den Mandantenfilter dadurch
    /// über die Schleife im Kontext — ohne dass jemand ihn eigens setzen musste. Geprüft wird,
    /// dass das auch wirklich so ist und nicht bloß so gemeint war.
    /// </remarks>
    [Fact]
    public void Eine_Person_eines_fremden_Haushalts_bleibt_unsichtbar()
    {
        var fremder = db.AddHousehold("Nachbarhaushalt");

        using (var schreiben = db.Context(fremder))
        {
            schreiben.People.Add(new Person
            {
                HouseholdId = fremder,
                DisplayName = "Fremde Person",
                CreatedAt = new DateTime(2026, 1, 1),
            });
            schreiben.SaveChanges();
        }

        using var lesen = db.Context();
        Assert.Empty(lesen.People);

        // Gegenprobe: Im eigenen Haushalt ist sie da. Sonst prüfte der Test nur, dass die
        // Tabelle leer ist.
        using var nebenan = db.Context(fremder);
        Assert.Single(nebenan.People);
    }

    // ── Was beim Löschen geschieht ─────────────────────────────────────────────────────────

    /// <summary>
    /// Wird der Zugang gelöscht, bleibt die Person.
    /// </summary>
    /// <remarks>
    /// <para>Der Grund für <c>DeleteBehavior.SetNull</c>. Wer seinen Zugang verliert — oder nie
    /// einen hatte —, hört nicht auf, der Mensch zu sein, dem die Arztrechnungen gehören. Mit
    /// <c>Cascade</c> nähme das Löschen eines Zugangs die halbe Krankengeschichte mit.</para>
    /// <para>Eichung: Mit <c>Cascade</c> an dieser Beziehung wird der Test rot, weil die Person
    /// dann verschwunden ist.</para>
    /// </remarks>
    [Fact]
    public void Wird_der_Zugang_geloescht_bleibt_die_Person()
    {
        var benutzer = BenutzerAnlegen("geht@example.invalid");

        using (var schreiben = db.Context())
        {
            schreiben.People.Add(Kind("Bleibt bestehen", benutzer));
            schreiben.SaveChanges();
        }

        using (var loeschen = db.Context())
        {
            loeschen.Users.Remove(loeschen.Users.Single(u => u.Id == benutzer));
            loeschen.SaveChanges();
        }

        using var lesen = db.Context();
        var person = lesen.People.Single();

        Assert.Equal("Bleibt bestehen", person.DisplayName);
        Assert.Null(person.UserId);
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private Person Kind(string name, int? benutzer = null) => new()
    {
        HouseholdId = db.HouseholdId,
        DisplayName = name,
        UserId = benutzer,
        CreatedAt = new DateTime(2026, 1, 1),
    };

    private int BenutzerAnlegen(string email)
    {
        using var context = db.Context();
        var benutzer = new User
        {
            HouseholdId = db.HouseholdId,
            Name = "Prüfzugang",
            Email = email,
            PasswordHash = "nicht geprüft",
            Role = HouseholdRole.Member,
            CreatedAt = new DateTime(2026, 1, 1),
        };

        context.Users.Add(benutzer);
        context.SaveChanges();
        return benutzer.Id;
    }
}
