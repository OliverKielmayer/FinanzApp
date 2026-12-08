using System.Linq.Expressions;
using FinanzApp.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Data;

/// <summary>
/// Die Einordnung jeder Entität: Wer darf ihre Zeilen überhaupt sehen?
/// </summary>
/// <remarks>
/// <para><b>Warum es diese Klasse gibt.</b> Vorher stand die Antwort an zwei Orten: eine Schleife
/// hängte an alles den Haushaltsfilter, danach überschrieb eine zweite Methode vier Entitäten von
/// Hand. Wer eine neue Tabelle anlegte, bekam stillschweigend „der ganze Haushalt sieht sie“ —
/// ohne dass jemand das je entschieden hätte. Hier muss jede Entität genannt werden, sonst baut
/// das Modell nicht.
/// </para>
/// <para><b>Vier Einordnungen.</b> <see cref="Ressource{T}"/> trägt eine eigene Bedingung —
/// typischerweise „mir gehörend oder mir freigegeben“. <see cref="Abhaengig{T, TEltern}"/> erbt
/// die Bedingung einer anderen Entität über einen Verweis; die Bedingung wird dabei durch den
/// Verweis hindurch umgeschrieben, statt sie abzuschreiben.
/// <see cref="AbhaengigWennGesetzt{T, TEltern}"/> tut dasselbe für einen freiwilligen Verweis:
/// Zeilen ohne Eltern bleiben haushaltsweit sichtbar, statt zu verschwinden.
/// <see cref="Haushaltsweit{T}"/> sagt ausdrücklich: Das sieht jeder im Haushalt.
/// </para>
/// <para><b>Warum das Erben und nicht die Navigation.</b> EF zieht den Filter eines Verweisziels
/// nicht von allein über die Navigation. Darauf zu bauen wäre die Annahme, an der ein Leck
/// entsteht. Die abgeleitete Bedingung steht deshalb ausgeschrieben in der Abfrage — nur schreibt
/// sie jetzt der Übersetzer und nicht mehr ein Mensch.
/// </para>
/// </remarks>
internal sealed class Sichtbarkeit
{
    private readonly Dictionary<Type, LambdaExpression> eigene = [];
    private readonly Dictionary<Type, (Type Eltern, LambdaExpression Weg)> abgeleitete = [];
    private readonly Dictionary<Type, (Type Eltern, LambdaExpression Weg, LambdaExpression Schluessel)>
        bedingte = [];
    private readonly HashSet<Type> haushaltsweite = [];

    /// <summary>
    /// Eine Sache mit eigener Sichtbarkeitsregel.
    /// </summary>
    /// <param name="sichtbar">
    /// Die Bedingung <em>zusätzlich</em> zum Haushalt. Sie darf den Kontext einschließen, etwa
    /// für <c>CurrentUserId</c> — genau so, wie die handgeschriebenen Filter es vorher taten.
    /// </param>
    public Sichtbarkeit Ressource<T>(Expression<Func<T, bool>> sichtbar)
        where T : class, IHouseholdOwned
    {
        Nurmaleins(typeof(T));
        eigene[typeof(T)] = sichtbar;
        return this;
    }

    /// <summary>
    /// Eine Sache, die ihre Sichtbarkeit von einer anderen erbt.
    /// </summary>
    /// <param name="weg">
    /// Der Verweis auf die Eltern, etwa <c>t =&gt; t.Account!</c>. Mehr braucht es nicht: die
    /// Bedingung der Eltern wird durch diesen Verweis hindurch eingesetzt.
    /// </param>
    public Sichtbarkeit Abhaengig<T, TEltern>(Expression<Func<T, TEltern>> weg)
        where T : class, IHouseholdOwned
        where TEltern : class, IHouseholdOwned
    {
        Nurmaleins(typeof(T));
        abgeleitete[typeof(T)] = (typeof(TEltern), weg);
        return this;
    }

    /// <summary>
    /// Eine Sache, die ihre Sichtbarkeit von einer anderen erbt — sofern sie an einer hängt.
    /// </summary>
    /// <remarks>
    /// <para>Für einen <em>freiwilligen</em> Verweis. Ein Lohnzettel gehört zu einem
    /// Arbeitsverhältnis, muss es aber nicht: Steht dort nichts, hängt die Zeile an nichts, und
    /// dann gilt für sie der Haushalt.</para>
    /// <para>Mit <see cref="Abhaengig{T, TEltern}"/> wäre eine solche Zeile unsichtbar, sobald
    /// der Verweis leer ist — die eingesetzte Bedingung läse dann über <c>null</c>. Das wäre
    /// kein Schutz, sondern ein Verschwinden.</para>
    /// </remarks>
    /// <param name="weg">Der Verweis auf die Eltern, etwa <c>p =&gt; p.Employment!</c>.</param>
    /// <param name="schluessel">
    /// Der Fremdschlüssel dazu, etwa <c>p =&gt; p.EmploymentId</c>. Gefragt wird er und nicht die
    /// Navigation: Ein Vergleich auf dem Schlüssel lädt nichts nach.
    /// </param>
    public Sichtbarkeit AbhaengigWennGesetzt<T, TEltern>(
        Expression<Func<T, TEltern>> weg, Expression<Func<T, int?>> schluessel)
        where T : class, IHouseholdOwned
        where TEltern : class, IHouseholdOwned
    {
        Nurmaleins(typeof(T));
        bedingte[typeof(T)] = (typeof(TEltern), weg, schluessel);
        return this;
    }

    /// <summary>
    /// Eine Sache, die jeder im Haushalt sieht — ausdrücklich und nicht aus Versehen.
    /// </summary>
    public Sichtbarkeit Haushaltsweit<T>()
        where T : class, IHouseholdOwned
    {
        Nurmaleins(typeof(T));
        haushaltsweite.Add(typeof(T));
        return this;
    }

    /// <summary>
    /// Welche der übergebenen Entitäten niemand eingeordnet hat.
    /// </summary>
    /// <remarks>
    /// Der eigentliche Zweck der Klasse. Was hier auftaucht, baut das Modell nicht mehr — und
    /// fällt damit beim ersten Start auf und nicht erst, wenn jemand fremde Daten sieht.
    /// </remarks>
    public IReadOnlyList<Type> NichtEingeordnet(IEnumerable<Type> entitaeten)
        => [.. entitaeten.Where(t => !Kennt(t)).OrderBy(t => t.Name, StringComparer.Ordinal)];

    /// <summary>
    /// Setzt den Abfragefilter an jede Entität, die <see cref="IHouseholdOwned"/> trägt.
    /// </summary>
    /// <param name="haushalt">
    /// Der Ausdruck für den aktuellen Haushalt — eine Eigenschaft am Kontext, damit EF ihn je
    /// Abfrage einsetzt und nicht beim Modellbau festbrennt.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// Sobald auch nur eine Entität des Modells keine Einordnung hat. Absicht: Der stumme
    /// Standard „alle sehen alles“ ist genau das Leck, das diese Klasse verhindern soll.
    /// </exception>
    public void Anwenden(ModelBuilder b, Expression haushalt)
    {
        List<Type> offen = [];

        foreach (var entityType in b.Model.GetEntityTypes()
                     .Where(t => typeof(IHouseholdOwned).IsAssignableFrom(t.ClrType)))
        {
            var art = entityType.ClrType;
            if (!Kennt(art))
            {
                offen.Add(art);
                continue;
            }

            var e = Expression.Parameter(art, "e");
            Expression bedingung = Expression.Equal(
                Expression.Property(e, nameof(IHouseholdOwned.HouseholdId)), haushalt);

            if (Bedingung(art) is { } zusatz)
            {
                bedingung = Expression.AndAlso(
                    bedingung, Ersetzen(zusatz.Body, zusatz.Parameters[0], e));
            }

            entityType.SetQueryFilter(Expression.Lambda(bedingung, e));
        }

        if (offen.Count > 0)
        {
            throw new InvalidOperationException(
                "Nicht eingeordnet: "
                + string.Join(", ", offen.Select(t => t.Name).Order(StringComparer.Ordinal))
                + ". Jede Entität mit IHouseholdOwned braucht in FinanzAppDbContext.Einordnung "
                + "eine Zeile — Ressource, Abhaengig oder ausdrücklich Haushaltsweit.");
        }
    }

    /// <summary>
    /// Die zusätzliche Bedingung einer Entität, oder <c>null</c>, wenn der ganze Haushalt sie sieht.
    /// </summary>
    public LambdaExpression? Bedingung(Type art) => Bedingung(art, []);

    /// <summary>
    /// Woran eine Zeilenart hängt — oder <c>null</c>, wenn sie an nichts hängt.
    /// </summary>
    /// <remarks>
    /// Für den Abgleich mit dem Wächter: Beide sagen, an welcher Sache eine Zeile hängt, und
    /// beide können sich ändern. Ob ein Verweis pflichtig ist oder freiwillig, spielt dafür
    /// keine Rolle — gefragt ist die Sache, nicht die Art des Verweises.
    /// </remarks>
    public Type? Eltern(Type art)
        => abgeleitete.TryGetValue(art, out var fest) ? fest.Eltern
            : bedingte.TryGetValue(art, out var wahlweise) ? wahlweise.Eltern
            : null;

    private LambdaExpression? Bedingung(Type art, HashSet<Type> unterwegs)
    {
        if (eigene.TryGetValue(art, out var eigen))
        {
            return eigen;
        }

        if (haushaltsweite.Contains(art))
        {
            return null;
        }

        if (bedingte.TryGetValue(art, out var wahlweise))
        {
            if (!unterwegs.Add(art))
            {
                throw new InvalidOperationException(
                    $"Die Einordnung von {art.Name} verweist im Kreis auf sich selbst.");
            }

            if (Bedingung(wahlweise.Eltern, unterwegs) is not { } daher)
            {
                return null;
            }

            // "Kein Verweis gesetzt ODER die Eltern sind sichtbar." Der leere Verweis muss vorn
            // stehen: Ohne ihn verschwaende jede Zeile, die an nichts haengt.
            var e = wahlweise.Weg.Parameters[0];

            return Expression.Lambda(
                Expression.OrElse(
                    Expression.Equal(
                        Ersetzen(wahlweise.Schluessel.Body, wahlweise.Schluessel.Parameters[0], e),
                        Expression.Constant(null, typeof(int?))),
                    Ersetzen(daher.Body, daher.Parameters[0], wahlweise.Weg.Body)),
                e);
        }

        if (!abgeleitete.TryGetValue(art, out var eltern))
        {
            throw new InvalidOperationException($"{art.Name} ist nicht eingeordnet.");
        }

        if (!unterwegs.Add(art))
        {
            throw new InvalidOperationException(
                $"Die Einordnung von {art.Name} verweist im Kreis auf sich selbst.");
        }

        // Sind die Eltern haushaltsweit sichtbar, ist es das Kind auch — es gibt dann nichts
        // einzusetzen. Sonst wird die Bedingung der Eltern durch den Verweis hindurch
        // umgeschrieben: Aus "a.OwnerUserId == ..." wird "t.Account.OwnerUserId == ...".
        if (Bedingung(eltern.Eltern, unterwegs) is not { } oben)
        {
            return null;
        }

        return Expression.Lambda(
            Ersetzen(oben.Body, oben.Parameters[0], eltern.Weg.Body),
            eltern.Weg.Parameters[0]);
    }

    private bool Kennt(Type art)
        => eigene.ContainsKey(art) || abgeleitete.ContainsKey(art)
        || bedingte.ContainsKey(art) || haushaltsweite.Contains(art);

    private void Nurmaleins(Type art)
    {
        if (Kennt(art))
        {
            throw new InvalidOperationException(
                $"{art.Name} ist bereits eingeordnet. Zwei Einordnungen wären zwei Antworten "
                + "auf dieselbe Frage, und die zweite gewönne stillschweigend.");
        }
    }

    private static Expression Ersetzen(Expression worin, ParameterExpression suchen, Expression dafuer)
        => new Ersetzer(suchen, dafuer).Visit(worin);

    private sealed class Ersetzer(ParameterExpression suchen, Expression dafuer) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
            => node == suchen ? dafuer : base.VisitParameter(node);
    }
}
