using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Application;

/// <summary>
/// Alles, was über den Zugriff auf eine einzelne Sache entscheidet.
/// </summary>
/// <remarks>
/// <para>Ein eigener Typ statt sechs Parameter hintereinander: Zwei Wahrheitswerte und zwei
/// Stufen in einer Reihe sind eine Falle — wer zwei davon vertauscht, bekommt keine Fehlermeldung,
/// sondern eine falsche Antwort. Hier steht an jedem Wert sein Name.</para>
/// <para>Woher die Werte kommen, entscheidet der Aufrufer. Diese Angabe weiß nichts von
/// Datenbank, Sitzung oder Entität — darum lässt sich die Kaskade prüfen, ohne etwas aufzubauen.</para>
/// </remarks>
public readonly record struct Zugriffslage
{
    /// <summary>Gehört der Benutzer überhaupt zu dem Haushalt, dem die Sache gehört?</summary>
    public required bool ImHaushalt { get; init; }

    /// <summary>
    /// Die Stufe aus einer Freigabe für genau diese Sache und diesen Benutzer — oder
    /// <c>null</c>, wenn es keine gibt.
    /// </summary>
    /// <remarks>
    /// Der Unterschied zwischen <c>null</c> und <see cref="AccessLevel.None"/> ist hier der
    /// ganze Witz: <c>null</c> heißt „nichts eingetragen, frag weiter“, <c>None</c> heißt
    /// „ausdrücklich nichts“ und beendet die Kaskade.
    /// </remarks>
    public AccessLevel? Freigabe { get; init; }

    /// <summary>Hat der Benutzer die Sache angelegt beziehungsweise gehört sie ihm?</summary>
    public bool IstEigentuemer { get; init; }

    /// <summary>Für wen die Sache grundsätzlich offensteht.</summary>
    public SharingMode Freigabestufe { get; init; }

    /// <summary>
    /// Die Stufe aus einem Modulrecht für das Modul dieser Sache — oder <c>null</c>, wenn der
    /// Benutzer keines hat.
    /// </summary>
    public AccessLevel? Modulrecht { get; init; }

    /// <summary>Die Rolle des Benutzers im Haushalt. Die letzte Auskunft, wenn sonst nichts greift.</summary>
    public required HouseholdRole Rolle { get; init; }
}

/// <summary>
/// Die eine Stelle, an der entschieden wird, was jemand mit einer Sache darf.
/// </summary>
/// <remarks>
/// <para>Die Reihenfolge ist <b>von speziell nach allgemein</b> zu lesen; die erste zutreffende
/// Regel gewinnt. Sie steht so in <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 4, und
/// der Projektauftrag verlangt in Abschnitt 5 ausdrücklich, dass sie aufgeschrieben ist.</para>
/// <para><b>Wer sie ruft.</b> Seit Stufe 4 der Wächter im Speichern, für jede Änderung an
/// einer Ressource. Beim <em>Lesen</em> ruft sie niemand — dort steht der Abfragefilter, und
/// der kennt weder Modulrecht noch Stufe. Was daraus folgt, steht in
/// <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 7.6.</para>
/// </remarks>
public static class Zugriff
{
    /// <summary>
    /// Welche Stufe sich aus der Lage ergibt.
    /// </summary>
    /// <remarks>
    /// <para>Drei Eigenschaften folgen daraus, und alle drei sind gewollt:</para>
    /// <para><b>Eine Freigabe schlägt alles.</b> Sie kann einem <c>Owner</c> eine Sache entziehen
    /// und einem <c>ReadOnly</c> Schreibrecht an genau einer geben. Das ist der Zweck der
    /// Ausnahme — ohne sie bliebe nur die grobe Rolle.</para>
    /// <para><b>Eigentum steht über dem Modulrecht, aber unter der Freigabe.</b> Wer etwas
    /// angelegt hat, verliert es nicht durch eine Modulbeschränkung — kann es aber ausdrücklich
    /// abgeben.</para>
    /// <para><b><see cref="SharingMode.Private"/> ist nicht absolut.</b> Regel 2 steht davor.
    /// Privat heißt „niemand automatisch“, nicht „niemand“. Dass Gesundheitsdaten damit
    /// freigebbar bleiben, ist am 07.12.2026 so entschieden worden — nachvollziehbar statt
    /// verhindert, und im Notfall kommt jemand heran. Die Gegenleistung ist das Protokoll:
    /// Es muss stehen, <em>bevor</em> die erste solche Freigabe vergeben wird.</para>
    /// </remarks>
    public static AccessLevel Aufloesen(Zugriffslage lage)
    {
        // 1 — Wer nicht zum Haushalt gehört, sieht nichts. Vor allem anderen, damit keine
        // Freigabe und kein Eigentumsvermerk aus einem fremden Haushalt je zum Zug kommt.
        if (!lage.ImHaushalt)
        {
            return AccessLevel.None;
        }

        // 2 — Eine Freigabe für genau diese Sache schlägt alles, auch None. Nur deshalb lässt
        // sich jemandem etwas entziehen, das er über seine Rolle sonst sähe.
        if (lage.Freigabe is { } freigabe)
        {
            return freigabe;
        }

        // 3 — Eigentum. Steht unter der Freigabe: Wer abgibt, hat abgegeben.
        if (lage.IstEigentuemer)
        {
            return AccessLevel.Manage;
        }

        // 4 — Privat und nicht der Eigentümer: nichts. Regel 2 hat vorher nicht gegriffen, es
        // gibt also keine ausdrückliche Freigabe.
        if (lage.Freigabestufe == SharingMode.Private)
        {
            return AccessLevel.None;
        }

        // 5 — Namentlich, aber nicht benannt: ebenfalls nichts. Getrennt von Regel 4 notiert,
        // weil der Grund ein anderer ist — hier fehlt der Name in der Liste, dort gibt es gar
        // keine. Wer das zusammenzieht, verliert die Unterscheidung beim nächsten Lesen.
        if (lage.Freigabestufe == SharingMode.Named)
        {
            return AccessLevel.None;
        }

        // 6 — Das Modulrecht, falls eines eingetragen ist.
        if (lage.Modulrecht is { } modulrecht)
        {
            return modulrecht;
        }

        // 7 — Sonst die Rolle.
        return AusDerRolle(lage.Rolle);
    }

    /// <summary>
    /// Was eine Rolle für sich allein erlaubt — die letzte Stufe der Kaskade.
    /// </summary>
    /// <remarks>
    /// Eigens herausgezogen, weil die Rechtetafel dasselbe wissen muss: Neben „kein Eintrag"
    /// soll dort stehen, was dann gilt. Stünde die Zuordnung zweimal da, zeigte die Tafel
    /// irgendwann etwas anderes an, als der Wächter tut.
    /// </remarks>
    public static AccessLevel AusDerRolle(HouseholdRole rolle) => rolle switch
    {
        HouseholdRole.Owner => AccessLevel.Manage,
        HouseholdRole.Member => AccessLevel.Write,
        HouseholdRole.ReadOnly => AccessLevel.Read,

        // Eine Rolle, die es noch nicht gab, darf nichts. Zeigt die Anwendung dann zu wenig,
        // fällt es auf; zeigte sie zu viel, fiele es niemandem auf.
        _ => AccessLevel.None,
    };

    /// <summary>
    /// Die Zugriffsdimension eines Kontos.
    /// </summary>
    /// <remarks>
    /// <c>Shared</c> heißt <em>Gemeinschaftskonto</em> und ist eine fachliche Aussage über das
    /// Einzahlungssoll, keine über den Zugriff; im Zugriff verhält es sich wie
    /// <see cref="SharingMode.Named"/> — genau so steht es seit jeher im Abfragefilter. Ob die
    /// beiden Begriffe auseinandergezogen werden, ist Abschnitt 7.3 des Entwurfs und noch offen.
    /// </remarks>
    public static SharingMode Modus(AccountSharing sharing) => sharing switch
    {
        AccountSharing.Household => SharingMode.Household,
        AccountSharing.Private => SharingMode.Private,
        AccountSharing.Named => SharingMode.Named,
        AccountSharing.Shared => SharingMode.Named,

        // Ein Wert, den es noch nicht gab, gilt als privat. Ein neuer Freigabewert, der
        // versehentlich alles öffnete, wäre der teurere Fehler.
        _ => SharingMode.Private,
    };

    /// <summary>
    /// Die Zugriffsdimension eines Belegs.
    /// </summary>
    /// <remarks>
    /// <para>Belege führen zwei Werte, nicht drei, und das bleibt so: <c>Named</c> hätte
    /// keine eigene Wirkung. In der Kaskade steht die ausdrückliche Freigabe <em>vor</em> der
    /// Regel für „privat“ — ein Beleg auf „“ mit einer Zeile in der Freigabeliste ist
    /// genau einer Person zusätzlich freigegeben.</para>
    /// <para>Dieselbe Umrechnung steht ein zweites Mal an <c>Document</c> selbst, für das
    /// Ändern, und ein drittes Mal ausgeschrieben im <c>FreigabeService</c>, weil eine
    /// Projektion, die nur im Speicher läuft, sich nicht weiter filtern ließe. Dass alle drei
    /// dasselbe sagen, hält eine Prüfung fest.</para>
    /// </remarks>
    public static SharingMode Modus(DocumentSharing sharing) => sharing switch
    {
        DocumentSharing.Household => SharingMode.Household,
        DocumentSharing.Private => SharingMode.Private,
        _ => SharingMode.Private,
    };
}
