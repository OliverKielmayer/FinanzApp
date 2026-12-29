namespace FinanzApp.Client.Navigation;

/// <summary>Ein Screen der Anwendung mit seinen Kopfzeilen und seinem Platz in der Navigation.</summary>
/// <remarks>Lange Komposita im Titel tragen ein bedingtes Trennzeichen (\u00ad), damit sie
/// auf schmalen Geräten an der richtigen Stelle umbrechen statt mitten im Wort.</remarks>
/// <param name="Route">Pfad der Seite.</param>
/// <param name="Kicker">Kleine Zeile über dem Titel.</param>
/// <param name="Title">Titel im Kopf.</param>
/// <param name="TabLabel">Beschriftung in der Tab-Bar; <c>null</c>, wenn der Screen kein Tab ist.</param>
/// <param name="IsDetail">Detailscreens bekommen im Kopf einen Zurück-Schalter.</param>
/// <param name="RequiresWrite">Nur für Benutzer mit Schreibrecht sichtbar.</param>
/// <param name="IsAction">
/// Kein Ziel, sondern eine Aktion: die Tab-Zelle öffnet das Erfassen-Sheet, statt zu navigieren.
/// </param>
/// <param name="Group">
/// Gruppe in der Seitennavigation. <c>null</c> heißt: steht dort nicht.
/// </param>
/// <param name="DetailTitle">
/// Titel für Unterseiten mit Id (<c>/versicherungen/3</c>). Ohne Angabe gilt <paramref name="Title"/>.
/// </param>
/// <param name="IsHoldingClass">
/// Eine Klasse des Bestands: Der Bildschirm „Alle Objekte" muss in sie hineinführen.
/// </param>
public sealed record Screen(
    string Route,
    string Kicker,
    string Title,
    string? TabLabel = null,
    bool IsDetail = false,
    bool RequiresWrite = false,
    bool IsAction = false,
    NavGroup? Group = null,
    string? DetailTitle = null,
    bool IsHoldingClass = false);

/// <summary>
/// Die sieben Bereiche der Anwendung.
/// </summary>
/// <remarks>
/// <para>Bis zum Umbau zum Privaten Buero waren es vier: Alltag, Bestand, Analyse, System.
/// Das passte, solange die Anwendung Vermoegen und Haushalt verwaltete. Ein privates Buero
/// hat andere Faecher: Was hereinkommt, was abgelegt ist, was Geld ist, was abgesichert ist,
/// was man besitzt.</para>
/// <para>Die Reihenfolge hier ist zugleich die Reihenfolge in der Seitennavigation und im
/// Bereiche-Blatt.</para>
/// </remarks>
public enum NavGroup
{
    /// <summary>Was taeglich dran ist: Uebersicht, Vorgaenge, Kalender.</summary>
    Everyday = 0,

    /// <summary>Was hereinkommt — Kamera, Scanner, Mail, Import.</summary>
    Inbox = 1,

    /// <summary>Was abgelegt ist.</summary>
    Documents = 2,

    /// <summary>Was Geld ist: Konten, Depot, Vorsorge, Darlehen, Auswertungen.</summary>
    Finance = 3,

    /// <summary>Was abgesichert ist: Versicherungen und Gesundheit.</summary>
    Protection = 4,

    /// <summary>Was man besitzt: Haus, Fahrzeuge, Anschaffungen.</summary>
    Objects = 5,

    /// <summary>Was man einmal einstellt.</summary>
    System = 6,
}

/// <summary>
/// Kopfzeilen und Navigationsbeschriftungen an einer Stelle. Die Reihenfolge ist zugleich die
/// Reihenfolge in Tab-Bar und Seitennavigation.
/// </summary>
/// <remarks>
/// <para>Die Tab-Bar traegt sechs Zellen: Heute · Vorgaenge · Eingang · Finanzen · Objekte ·
/// Bereiche. Gemessen auf dem schmalsten gebraeuchlichen Telefon passen sechs, sobald das
/// waagerechte Polster einer Zelle von vier auf zwei Pixel geht; bei vier blieb „Vorgaenge"
/// um ein Pixel zu breit. Darum auch „Eingang" statt „Posteingang".</para>
/// <para><b>Die sechste Zelle ist kein Sammelbecken.</b> Hier stand einmal „Mehr", und es
/// wurde entfernt mit der Begruendung, ein Sammelbecken sei keine Ordnung, sondern ihr
/// Aufschub. Das galt einem Rest-Fach: Was keinen Platz fand, landete darin. „Bereiche" zeigt
/// dagegen <i>alle</i> Bereiche, auch die fuenf mit eigener Zelle — ein Inhaltsverzeichnis,
/// kein Rest. Und es ist die Stelle, an der ein neuer Bereich von selbst auftaucht, ohne dass
/// jemand die Leiste umbaut.</para>
/// <para>Wer keinen Platz in der Navigation hat, haengt stattdessen an der Sache, zu der er
/// gehoert: der Ladestrom an Arbeit &amp; Beruf, die Zeilen der Einstellungen an den
/// Einstellungen. Ein Weg, den man sich herleiten kann, statt einer Schublade, in der man
/// sucht.</para>
/// </remarks>
public static class ScreenCatalog
{
    public static IReadOnlyList<Screen> All { get; } =
    [
        // ── Die sechs Zellen der Tab-Bar, in dieser Reihenfolge ───────────────────────
        new("/", "Heute", "Übersicht", "Heute", Group: NavGroup.Everyday),
        new("/vorgaenge", "Offen", "Vorgänge", "Vorgänge", Group: NavGroup.Everyday),

        // Seit dem 15.12.2026 fuehrt die Zelle auf das Mailpostfach. Vorher stand hier der
        // Scaneingang, mit dem Vermerk „bis zur eigenen Posteingangs-Seite" — die gibt es
        // jetzt, und der Nutzer hat entschieden, dass die Zelle dorthin gehoert.
        //
        // Der Scaneingang steht weiter in dieser Gruppe und ist ueber die Seitennavigation,
        // das Bereiche-Blatt und einen Knopf auf dem Postfach erreichbar. Eine Ebene tiefer,
        // nicht weg: Dort liegt die taegliche Belegarbeit.
        //
        // „Postfach" hat acht Zeichen und liegt damit genau auf der Grenze, die
        // BereicheTests zieht. Nachgemessen am Telefonschirm, nicht abgeschaetzt.
        new("/postfach", "Mail", "Postfach", "Postfach", Group: NavGroup.Inbox),

        // „Finanzen" ist der Bereich, „Konten & Buchungen" sein meistbenutzter Bildschirm.
        new("/konten", "Finanzen", "Konten & Buchungen", "Finanzen", Group: NavGroup.Finance, IsHoldingClass: true),
        new("/bestand", "Bestand", "Alle Objekte", "Objekte", Group: NavGroup.Objects),

        // Kein Ziel, sondern ein Blatt mit allen Bereichen. Der Pfad beginnt bewusst nicht
        // mit „/", damit Resolve ihn nie trifft.
        new("#bereiche", "Alle Bereiche", "Bereiche", "Bereiche", IsAction: true),

        // ── Alltag ────────────────────────────────────────────────────────────────────
        // Dieselben Fristen wie unter „Vorgänge", nur nach Tagen gelegt — und dazu die
        // Termine mit Uhrzeit, die als Frist keinen Sinn ergäben.
        new("/kalender", "Termine", "Kalender", IsDetail: true, Group: NavGroup.Everyday),

        // ── Posteingang ───────────────────────────────────────────────────────────────
        new("/scannen", "Erfassen", "Beleg einlesen", IsDetail: true, RequiresWrite: true,
            Group: NavGroup.Inbox),

        // Der Scaneingang. Bis zum 15.12.2026 war er die Tab-Zelle; jetzt steht dort das
        // Postfach. Der Pfad heisst weiter „scaneingang": Ihn umzubenennen braeche jedes
        // Lesezeichen und jeden Verweis, und zu sehen bekommt ihn ohnehin niemand.
        new("/scaneingang", "Eingang", "Posteingang", IsDetail: true,
            Group: NavGroup.Inbox, DetailTitle: "Beleg prüfen"),

        // Die Verteiler, von denen Post kommt. Ohne Gruppe und darum nicht in der
        // Seitenleiste: Es ist ein Nebenweg des Postfachs, erreichbar als Chip dort, wo
        // die Mails stehen, aus denen er entsteht. Eine eigene Zelle neben „Postfach" und
        // „Posteingang" waere ein dritter Eingang fuer dieselbe Post.
        //
        // Im Katalog steht er trotzdem: Sonst traegt der Schirm den Kopf der Uebersicht,
        // und wer dort steht, weiss nicht mehr, wo er ist.
        new("/verteiler", "Verteiler", "Verteiler", IsDetail: true),
        // ── Dokumente ─────────────────────────────────────────────────────────────────
        // Die Suche in der Kopfzeile fuehrt ebenfalls hierher.
        new("/dokumente", "Ablage", "Dokumente", IsDetail: true,
            Group: NavGroup.Documents, DetailTitle: "Dokument"),

        // Die Nacharbeit an der Ablage: Belege, die ihr Objekt bei der Nummer nennen und an
        // keinem haengen.
        //
        // Ohne Gruppe, und das ist der Unterschied zu allen Zeilen darueber: Eine Gruppe
        // setzt den Schirm in die Seitennavigation, wo er dauerhaft staende -- auch wenn
        // nichts mehr nachzutragen ist. Ein Weg, der auf eine leere Liste fuehrt, sieht aus
        // wie ein Defekt. Er steht deshalb in der Ablage selbst, bei den Belegen ohne
        // Objekt, und nur dort.
        //
        // Derselbe Kicker wie die Ablage, weil es ihre Nacharbeit ist und kein eigener
        // Bereich. Schreibend: Wer nur lesen darf, kann hier nichts tun.
        new("/vorschlaege", "Ablage", "Vorschläge", RequiresWrite: true),

        // ── Finanzen ──────────────────────────────────────────────────────────────────
        // Traegt seit dem 13.12.2026 das, was vorher auf der Uebersicht stand: Kurve,
        // Bilanz, Vermoegenswerte, Monatskennzahlen, Budgets. Die Uebersicht fuehrt ueber
        // die Kachel "Gesamtvermoegen" hinein.
        new("/vermoegen", "Finanzen", "Vermögen", IsDetail: true, Group: NavGroup.Finance),
        new("/depot", "Investments", "Depot", IsDetail: true, Group: NavGroup.Finance, IsHoldingClass: true),
        new("/vorsorge", "Finanzen", "Vorsorge & Kapital", IsDetail: true,
            Group: NavGroup.Finance, IsHoldingClass: true),
        new("/darlehen", "Finanzierungen", "Darlehen", IsDetail: true,
            Group: NavGroup.Finance, IsHoldingClass: true),
        // Steht bei Finanzen und nicht im Posteingang: Der Auszug liefert Buchungen, keine
        // Belege zum Zuordnen. Er kommt zwar von außen herein wie Post, endet aber dort, wo
        // seine Zeilen landen.
        new("/import", "Import", "Import­vorschau", IsDetail: true, Group: NavGroup.Finance),

        new("/budgets", "Planung", "Budgets", IsDetail: true, Group: NavGroup.Finance),
        new("/liquiditaet", "Übersicht", "Liquidität", IsDetail: true,
            Group: NavGroup.Finance),
        new("/auswertungen", "Analyse", "Auswertungen", IsDetail: true,
            Group: NavGroup.Finance),
        new("/arbeit", "Beruf", "Arbeit & Beruf", IsDetail: true, Group: NavGroup.Finance, IsHoldingClass: true),

        // ── Absicherung ───────────────────────────────────────────────────────────────
        new("/absicherung", "Absicherung", "Versicherungen", IsDetail: true,
            Group: NavGroup.Protection, IsHoldingClass: true),
        new("/gesundheit", "Gesundheit", "Gesundheit & PKV", IsDetail: true,
            Group: NavGroup.Protection, DetailTitle: "PKV-Vorgang"),

        // ── Objekte ───────────────────────────────────────────────────────────────────
        new("/wohnen", "Wohnen", "Wohnen & Immobilien", IsDetail: true,
            Group: NavGroup.Objects, DetailTitle: "Immobilie", IsHoldingClass: true),
        new("/fahrzeuge", "Mobilität", "Fahrzeuge", IsDetail: true,
            Group: NavGroup.Objects, DetailTitle: "Fahrzeug", IsHoldingClass: true),
        new("/anschaffungen", "Anschaffungen", "Gekaufte Gegenstände", IsDetail: true,
            Group: NavGroup.Objects, DetailTitle: "Anschaffung", IsHoldingClass: true),

        // ── System ────────────────────────────────────────────────────────────────────
        new("/einstellungen", "System", "Einstellungen", IsDetail: true,
            Group: NavGroup.System),

        // ── Ohne eigenen Platz in der Navigation ──────────────────────────────────────
        // Sie haengen an der Sache, zu der sie gehoeren: der Ladestrom an Arbeit & Beruf,
        // die Zeilen der Einstellungen an den Einstellungen. Das ist der Unterschied zu
        // einem Sammelbecken — ein Weg, den man sich herleiten kann.
        new("/ladestrom", "Beruf", "Ladestrom", IsDetail: true),

        new("/einstellungen/bestand", "System", "Bestand nachziehen", IsDetail: true),
        new("/einstellungen/ki", "System", "KI-Anbindung", IsDetail: true),

        new("/kategorien", "Ordnung", "Kategorien", IsDetail: true),
        new("/dokumenttypen", "Ordnung", "Dokumenttypen", IsDetail: true),
        new("/kategorieregeln", "Ordnung", "Kategorieregeln", IsDetail: true),
        new("/benutzer", "Konto", "Benutzer & Anmeldung", IsDetail: true),

        // Beide standen bis zum 20.12.2026 nicht im Katalog. Resolve faellt dann auf den
        // ersten Eintrag zurueck -- und der ganze Sicherheitsschirm trug den Kopf der
        // Uebersicht: „Heute / Uebersicht", ueber der Zwei-Faktor-Anmeldung.
        new("/sicherheit", "Konto", "Sicherheit", IsDetail: true),
        new("/einlesen", "Erfassen", "Beleg einlesen", IsDetail: true, RequiresWrite: true),
        new("/nicht-gefunden", "Hinweis", "Nicht gefunden", IsDetail: true),
        new("/freigaben", "Konto", "Freigaben", IsDetail: true),
        new("/protokoll", "Konto", "Protokoll", IsDetail: true),

        new("/gesundheit/scannen", "Erfassen", "Beleg scannen", IsDetail: true, RequiresWrite: true),
        // Der einzige Titel im Haus mit einem Wort ueber fuenfzehn Zeichen — der
        // naechstlaengste hat elf. Auf einem 375 Punkte breiten Schirm bleiben neben
        // „Zurueck", „Suche" und dem Verbergen-Knopf 169 Punkte; das Wort braucht 172.
        // Es brach daraufhin nach dem vorletzten Buchstaben um, und auf der zweiten
        // Zeile stand ein einzelnes „t".
        //
        // Das \u00AD ist ein weicher Trennstrich: unsichtbar, solange das Wort passt,
        // und sonst die Stelle, an der getrennt wird — mit Bindestrich. Die Angabe
        // „hyphens: auto" steht im Blatt, aber dieser Browser traegt keine deutschen
        // Trennmuster: mit und ohne sie ist das Wort gleich hoch. Ein Trennstrich im
        // Wort wirkt dagegen ueberall.
        //
        // Nur hier, nicht im Browser-Reiter: dort bricht nichts. Die Suche der App geht
        // ueber Objekte, Dokumente und Buchungen, nicht ueber Schirmtitel — ein
        // zerschnittenes Wort kann ihr also nicht entgehen.
        new("/vorsorge/werte", "Vorsorge", "Vermögens\u00ADübersicht", IsDetail: true, RequiresWrite: true,
            DetailTitle: "Vermögens\u00ADübersicht"),
        new("/police", "Vertrag", "Vertrag", IsDetail: true, DetailTitle: "Vertrag"),
        new("/neu", "Neu", "Anlegen", IsDetail: true, RequiresWrite: true, DetailTitle: "Anlegen"),
        new("/bearbeiten", "Bearbeiten", "Bearbeiten", IsDetail: true, RequiresWrite: true,
            DetailTitle: "Bearbeiten"),
        new("/vertraege", "Wohnen", "Vertrag", IsDetail: true, DetailTitle: "Vertrag"),
        new("/rechnungen", "Wohnen", "Rechnung", IsDetail: true, DetailTitle: "Rechnung"),
        new("/liquiditaet/fluss", "Übersicht", "Wohin fließt es", IsDetail: true),
        new("/liquiditaet/sparen", "Übersicht", "Sparpotential", IsDetail: true),
    ];

    /// <summary>
    /// Die Klassen des Bestands — der Bildschirm „Alle Objekte" muss in jede hineinführen.
    /// </summary>
    /// <remarks>
    /// <para>Ein eigenes Merkmal und keine Navigationsgruppe. Bis zum Umbau zum Privaten Buero
    /// leitete sich diese Liste aus der Gruppe „Bestand" ab — die Gruppe tat damit zwei Dinge
    /// auf einmal: Sie ordnete die Seitennavigation <i>und</i> sagte, was eine Objektklasse
    /// ist. Als die Bereiche neu geschnitten wurden, verteilten sich die Klassen auf Finanzen,
    /// Absicherung und Objekte, und die Zusage haette still ihre Bedeutung verloren.</para>
    /// <para>Jetzt steht sie an der Sache selbst. Ein Bereich darf sich jederzeit aendern,
    /// ohne dass eine Pruefung dabei unbemerkt leer laeuft.</para>
    /// </remarks>
    public static IReadOnlyList<Screen> HoldingClasses { get; } =
        [.. All.Where(s => s.IsHoldingClass)];

    /// <summary>Die sechs Zellen der Tab-Bar.</summary>
    public static IReadOnlyList<Screen> Tabs { get; } = [.. All.Where(s => s.TabLabel is not null)];

    /// <summary>
    /// Die Bereiche der Seitennavigation, in ihrer Reihenfolge.
    /// </summary>
    public static IReadOnlyList<(NavGroup Group, string Label, IReadOnlyList<Screen> Screens)>
        NavGroups { get; } =
    [
        .. new[]
        {
            (NavGroup.Everyday, "Alltag"),
            (NavGroup.Inbox, "Posteingang"),
            (NavGroup.Documents, "Dokumente"),
            (NavGroup.Finance, "Finanzen"),
            (NavGroup.Protection, "Absicherung"),
            (NavGroup.Objects, "Objekte"),
            (NavGroup.System, "System"),
        }
        .Select(g => (g.Item1, g.Item2,
            (IReadOnlyList<Screen>)[.. All.Where(x => x.Group == g.Item1)])),
    ];

    private static readonly Screen Fallback = All[0];

    /// <summary>
    /// Findet den Screen zu einem Pfad. Detailseiten mit Id (<c>/versicherungen/3</c>) fallen auf
    /// ihren Bereich zurück, unbekannte Pfade auf das Dashboard.
    /// </summary>
    public static Screen Resolve(string relativePath)
    {
        var path = "/" + relativePath.Split('?')[0].Split('#')[0].Trim('/');

        var exact = All.FirstOrDefault(s => string.Equals(s.Route, path, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        // Detailseite eines Bereichs: den längsten passenden Präfix nehmen. Sie bekommt in jedem
        // Fall den Zurück-Schalter — auch wenn ihr Bereich selbst ein Tab ist.
        var prefix = All
            .Where(s => s.Route.Length > 1 && path.StartsWith(s.Route + "/", StringComparison.OrdinalIgnoreCase))
            .MaxBy(s => s.Route.Length);

        return prefix is null
            ? Fallback
            : prefix with { Title = prefix.DetailTitle ?? prefix.Title, IsDetail = true };
    }
}
