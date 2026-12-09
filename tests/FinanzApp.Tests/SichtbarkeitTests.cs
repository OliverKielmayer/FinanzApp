using System.Globalization;
using System.Linq.Expressions;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Die Einordnung der Entitäten — und was geschieht, wenn jemand eine vergisst.
/// </summary>
/// <remarks>
/// <para>Vorher bekam jede neue Tabelle stillschweigend „der ganze Haushalt sieht sie“. Das war
/// keine Entscheidung, sondern eine Lücke im Verfahren: Wer eine Tabelle anlegte, musste gar
/// nichts über Sichtbarkeit denken. Diese Prüfungen halten fest, dass das jetzt auffällt.</para>
/// <para>Was hier <em>nicht</em> geprüft wird, ist das Ergebnis — welche Zeile wer sieht. Das
/// steht in <see cref="ZaehlpruefungTests"/> in Zahlen.</para>
/// </remarks>
public sealed class SichtbarkeitTests
{
    // ── Die vergessene Tabelle ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Eine nicht eingeordnete Entität fällt auf.
    /// </summary>
    /// <remarks>
    /// Beide Hälften stehen in derselben Prüfung: Die eingeordnete taucht nicht auf, die
    /// vergessene schon. Ohne die erste Hälfte spräche die Prüfung auch dann, wenn die Liste
    /// einfach alles zurückgäbe.
    /// </remarks>
    [Fact]
    public void Eine_nicht_eingeordnete_Entitaet_faellt_auf()
    {
        var s = new Sichtbarkeit();
        s.Haushaltsweit<Category>();

        Assert.Empty(s.NichtEingeordnet([typeof(Category)]));
        Assert.Equal([typeof(Vehicle)], s.NichtEingeordnet([typeof(Category), typeof(Vehicle)]));
    }

    /// <summary>
    /// Das Modell ordnet jede seiner Entitäten ein.
    /// </summary>
    /// <remarks>
    /// <para>Fehlt eine, scheitert schon der Modellbau. Gemessen am 07.12.2026, indem die Zeile
    /// für <c>Vehicle</c> entfernt wurde: 1.125 der 1.688 Prüfungen fielen — alle, die eine
    /// Datenbank aufbauen. Diese hier steht trotzdem eigens da, weil sie als einzige sagt,
    /// <em>welche</em> Entität fehlt; die anderen 1.124 melden nur, dass nichts mehr geht.</para>
    /// <para>Die untere Schranke sichert gegen die stillste Art des Versagens: eine Aufzählung,
    /// die nichts findet, meldet auch nichts Vergessenes.</para>
    /// </remarks>
    [Fact]
    public void Das_Modell_ordnet_jede_Entitaet_ein()
    {
        using var db = new TestDatabase();
        using var c = db.Context();

        var arten = c.Model.GetEntityTypes()
            .Select(t => t.ClrType)
            .Where(t => typeof(IHouseholdOwned).IsAssignableFrom(t))
            .Distinct()
            .ToList();

        Assert.True(arten.Count >= 40, $"Nur {arten.Count} Entitäten gefunden — zählt das noch?");
        Assert.Empty(c.Einordnung().NichtEingeordnet(arten));
    }

    /// <summary>
    /// Jede Ressource mit einem Fachmodul fragt das Modulrecht auch beim Lesen.
    /// </summary>
    /// <remarks>
    /// <para><b>Seit 08.12.2026 nimmt ein Modulrecht „Nichts“ auch das Sehen.</b> Neun
    /// Ressourcen tragen die Bedingung; käme eine zehnte dazu und bekäme sie nicht, stünde ihre
    /// Zeile weiter für jeden da, und niemand bemerkte es. Dass ein Modul vergeben ist, sagt
    /// der Wächter — hier wird gefragt, ob der Lesefilter dasselbe weiß.</para>
    /// <para>Gefragt wird der Wortlaut der Bedingung und nicht ihr Ergebnis. Das ist eine grobe
    /// Probe, und sie soll grob sein: Sie bewacht nicht die Wirkung — das tun
    /// <c>RechtetafelTests.Ein_Modulrecht_Nichts_nimmt_auch_das_Sehen</c> und seine Gegenprobe
    /// — sondern dass niemand sie beim Anlegen einer neuen Ressource schlicht vergisst.</para>
    /// <para>Die untere Schranke sichert gegen die stillste Art des Versagens: Eine Aufzählung,
    /// die nichts findet, meldet auch nichts Vergessenes.</para>
    /// <para><b>Gefragt wird auch, welches Modul.</b> Beim Herauslösen der Versicherungen am
    /// 08.12.2026 wurde gemessen: Nennt der Filter ein anderes Modul als der Wächter, fiel
    /// keine einzige Prüfung. Zwei Listen sagten dasselbe, bis eine sich änderte — ein Recht
    /// hätte dann das Ändern an der einen Tür genommen und das Sehen an der anderen.</para>
    /// </remarks>
    [Fact]
    public void Jede_Ressource_mit_Modul_fragt_das_Modulrecht()
    {
        using var db = new TestDatabase();
        using var c = db.Context();
        var einordnung = c.Einordnung();

        var mitModul = c.Model.GetEntityTypes()
            .Select(t => t.ClrType)
            .Distinct()
            .Where(t => Zugriffswaechter.Modul(t) is not null)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(10, Zugriffswaechter.BelegteModule.Count);
        Assert.Equal(15, mitModul.Count);

        // Die Namen und nicht die Anzahl: Fällt die Prüfung, soll dastehen, welche es ist.
        var ohneBedingung = mitModul
            .Where(t => einordnung.Bedingung(t)?.ToString()
                .Contains(nameof(ModulePermission), StringComparison.Ordinal) != true)
            .Select(t => t.Name)
            .ToList();

        Assert.Empty(ohneBedingung);

        // Und dasselbe Modul wie der Wächter, nicht irgendeines. Diese Zusicherung steht
        // hinter der ersten: Wer die Bedingung ganz vergisst, steht in beiden Listen, und
        // „gar keine Bedingung“ ist die klarere Meldung.
        //
        // Gelesen wird der Ausdruck und nicht sein Wortlaut — im ToString() steht die
        // Aufzählung als Zahl.
        var falschesModul = mitModul
            .Where(t => GefragtesModul(einordnung.Bedingung(t)) != Zugriffswaechter.Modul(t))
            .Select(t => $"{t.Name}: Filter fragt "
                + $"{GefragtesModul(einordnung.Bedingung(t))?.ToString() ?? "keines"}, "
                + $"Wächter sagt {Zugriffswaechter.Modul(t)}")
            .ToList();

        Assert.Empty(falschesModul);
    }

    /// <summary>
    /// Dieselbe Sache zweimal einzuordnen geht nicht.
    /// </summary>
    /// <remarks>
    /// Zwei Einordnungen wären zwei Antworten auf dieselbe Frage, und die zweite gewönne
    /// stillschweigend — je nachdem, in welcher Zeile sie steht.
    /// </remarks>
    [Fact]
    public void Zwei_Einordnungen_derselben_Sache_gehen_nicht()
    {
        var s = new Sichtbarkeit();
        s.Haushaltsweit<Category>();

        var fehler = Assert.Throws<InvalidOperationException>(() => s.Ressource<Category>(k => true));
        Assert.Contains("Category", fehler.Message);
    }

    /// <summary>
    /// Eine Einordnung, die sich im Kreis dreht, fällt auf.
    /// </summary>
    /// <remarks>
    /// Ohne diese Schranke liefe das Auflösen der Bedingung bis zum Stapelüberlauf — und der
    /// sagt niemandem, welche Zeile gemeint war.
    /// </remarks>
    [Fact]
    public void Eine_Einordnung_im_Kreis_faellt_auf()
    {
        var s = new Sichtbarkeit();
        s.Abhaengig<DepotStatement, DepotStatement>(x => x);

        var fehler = Assert.Throws<InvalidOperationException>(
            () => s.Bedingung(typeof(DepotStatement)));
        Assert.Contains("Kreis", fehler.Message);
    }

    // ── Das Durchreichen der Bedingung ─────────────────────────────────────────────────────

    /// <summary>
    /// Die Bedingung der Eltern wandert durch den Verweis.
    /// </summary>
    /// <remarks>
    /// <para>Der Kern der Mechanik: Aus „das Konto gehört Nummer 7“ muss „das Konto <em>dieser
    /// Buchung</em> gehört Nummer 7“ werden. Geprüft wird nicht der Wortlaut des Ausdrucks,
    /// sondern sein Verhalten — er wird übersetzt und ausgeführt.</para>
    /// <para>Beide Ausgänge stehen in derselben Prüfung. Eine Bedingung, die immer wahr sagt,
    /// käme sonst durch.</para>
    /// </remarks>
    [Fact]
    public void Die_Bedingung_wandert_durch_den_Verweis()
    {
        var s = new Sichtbarkeit();
        s.Ressource<Account>(a => a.OwnerUserId == 7);
        s.Abhaengig<Transaction, Account>(t => t.Account!);

        var pruefen = Uebersetzen<Transaction>(s.Bedingung(typeof(Transaction)));

        Assert.True(pruefen(Buchung(Konto(7))));
        Assert.False(pruefen(Buchung(Konto(8))));
    }

    /// <summary>
    /// Über zwei Stufen wandert sie auch.
    /// </summary>
    /// <remarks>
    /// Eine Position steht auf einem Auszug, der Auszug gehört zu einem Depot. Die Bedingung des
    /// Depots muss bis zur Position durchschlagen — sonst wäre die Mechanik nur für den
    /// unmittelbaren Verweis gut und man müsste ab der zweiten Stufe doch wieder abschreiben.
    /// </remarks>
    [Fact]
    public void Ueber_zwei_Stufen_wandert_sie_auch()
    {
        var s = new Sichtbarkeit();
        s.Ressource<Depot>(d => d.Name == "Meines");
        s.Abhaengig<DepotStatement, Depot>(a => a.Depot!);
        s.Abhaengig<DepotStatementPosition, DepotStatement>(p => p.Statement!);

        var pruefen = Uebersetzen<DepotStatementPosition>(
            s.Bedingung(typeof(DepotStatementPosition)));

        Assert.True(pruefen(Position("Meines")));
        Assert.False(pruefen(Position("Fremdes")));
    }

    /// <summary>
    /// Erbt eine Sache von einer haushaltsweiten, bleibt sie offen.
    /// </summary>
    /// <remarks>
    /// Haushaltsweit heißt: keine zusätzliche Bedingung. Dann gibt es auch nichts einzusetzen,
    /// und das Kind bekommt ebenfalls keine. Eine Bedingung, die aus dem Nichts entstünde, wäre
    /// hier der Fehler.
    /// </remarks>
    [Fact]
    public void Erbt_eine_Sache_von_einer_haushaltsweiten_bleibt_sie_offen()
    {
        var s = new Sichtbarkeit();
        s.Haushaltsweit<Depot>();
        s.Abhaengig<DepotStatement, Depot>(a => a.Depot!);

        Assert.Null(s.Bedingung(typeof(DepotStatement)));
        Assert.NotNull(new Sichtbarkeit()
            .Ressource<Depot>(d => d.Name == "Meines")
            .Abhaengig<DepotStatement, Depot>(a => a.Depot!)
            .Bedingung(typeof(DepotStatement)));
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private static Func<T, bool> Uebersetzen<T>(LambdaExpression? bedingung)
        => Assert.IsAssignableFrom<Expression<Func<T, bool>>>(bedingung).Compile();

    /// <summary>
    /// Welches Fachmodul eine Bedingung abfragt — aus dem Ausdruck gelesen.
    /// </summary>
    /// <remarks>
    /// Nicht aus dem Wortlaut: <c>ToString()</c> schreibt die Aufzählung als Zahl, und ein
    /// Vergleich auf den Namen wäre immer rot. Gesucht wird der Vergleich
    /// <c>m.Module == …</c> selbst, mit abgezogenen Umwandlungen — der Übersetzer schiebt um
    /// eine Aufzählung gern ein <c>Convert</c> auf <c>int</c>.
    /// </remarks>
    private static AppModule? GefragtesModul(LambdaExpression? bedingung)
    {
        if (bedingung is null)
        {
            return null;
        }

        var sucher = new Modulsucher();
        sucher.Visit(bedingung);
        return sucher.Gefunden;
    }

    private sealed class Modulsucher : ExpressionVisitor
    {
        public AppModule? Gefunden { get; private set; }

        protected override Expression VisitBinary(BinaryExpression knoten)
        {
            if (knoten.NodeType == ExpressionType.Equal)
            {
                if (IstModulfeld(knoten.Left) && Wert(knoten.Right) is { } rechts)
                {
                    Gefunden ??= rechts;
                }
                else if (IstModulfeld(knoten.Right) && Wert(knoten.Left) is { } links)
                {
                    Gefunden ??= links;
                }
            }

            return base.VisitBinary(knoten);
        }

        private static bool IstModulfeld(Expression e)
            => Ohne(e) is MemberExpression m
               && m.Member.DeclaringType == typeof(ModulePermission)
               && m.Member.Name == nameof(ModulePermission.Module);

        private static AppModule? Wert(Expression e)
            => Ohne(e) is ConstantExpression { Value: { } wert }
                ? (AppModule)Convert.ToInt32(wert, CultureInfo.InvariantCulture)
                : null;

        /// <summary>Umwandlungen abziehen — <c>Convert(m.Module, Int32)</c> ist dasselbe Feld.</summary>
        private static Expression Ohne(Expression e)
            => e is UnaryExpression { NodeType: ExpressionType.Convert } u ? Ohne(u.Operand) : e;
    }

    private static Account Konto(int eigentuemer) => new()
    {
        Name = "Prüfkonto",
        ShortName = "Prüf",
        BankName = "Prüfbank",
        OwnerUserId = eigentuemer,
    };

    private static Transaction Buchung(Account konto) => new()
    {
        Payee = "Prüfempfänger",
        Account = konto,
    };

    private static DepotStatementPosition Position(string depot) => new()
    {
        SecurityName = "Prüfwert",
        Isin = "XX0000000000",
        Statement = new DepotStatement { Depot = new Depot { Name = depot } },
    };
}
