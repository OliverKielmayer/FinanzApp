using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Eine Sache, die jemandem gehören und einzeln freigegeben werden kann.
/// </summary>
/// <remarks>
/// <para><b>Wofür sie da ist.</b> Acht Sachen tragen inzwischen Eigentümer und Freigabe —
/// Vertrag, Fahrzeug, Darlehen, Depot, Anschaffung, Arbeitsverhältnis, Arztrechnung und Beleg.
/// Ohne gemeinsame Sprache schriebe eine Bedienung für alle acht dieselben vier Handgriffe
/// achtmal nebeneinander, und beim neunten schriebe sie jemand ein neuntes Mal.</para>
/// <para><b>Der Beleg führt sie nur hinter vorgehaltener Hand.</b> Seine eigene Aufzählung
/// <c>DocumentSharing</c> kennt zwei Werte, nicht drei, und sie bleibt so: Sie steht in der
/// Datenbank. Darum setzt er <see cref="Sharing"/> ausdrücklich um — die Umrechnung steht bei
/// ihm und nicht beim Leser.</para>
/// <para><b><see cref="SharingMode.Named"/> wird beim Beleg zu <see cref="SharingMode.Private"/>.</b>
/// Das ist keine stille Umdeutung, sondern dieselbe Wirkung: In der Kaskade steht die
/// ausdrückliche Freigabe <em>vor</em> der Regel für „privat“. Wer gesetzt wird, steht in der
/// Freigabeliste — bei allen acht.</para>
/// </remarks>
public interface IGeteilteSache : IHouseholdOwned
{
    int Id { get; set; }

    /// <summary>Wem sie gehört — leer heißt „niemandem“.</summary>
    int? OwnerUserId { get; set; }

    /// <summary>Für wen sie grundsätzlich offensteht.</summary>
    SharingMode Sharing { get; set; }
}

/// <summary>
/// Was ein Benutzer in einem Fachmodul darf — die Stufe zwischen Rolle und Einzelfreigabe.
/// </summary>
/// <remarks>
/// <para><b>Ohne Eintrag gilt die Rolle.</b> Ein Eintrag überschreibt sie, nach oben wie nach
/// unten: Ein <c>ReadOnly</c> kann in einem Modul schreiben dürfen, ein <c>Member</c> von einem
/// ausgesperrt sein. Das ist der Zweck — sonst bliebe nur die grobe Rolle.</para>
/// <para><b>Wer es liest.</b> Seit Stufe 4 holt der Wächter es beim Speichern und gibt es als
/// Regel 6 in die Kaskade — ein Eintrag entscheidet damit über das <em>Ändern</em>. Der
/// Abfragefilter kennt es nicht: Was jemand <em>sieht</em>, hängt weiter an Haushalt, Eigentum
/// und Einzelfreigabe. Der Unterschied steht in
/// <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 7.6.</para>
/// <para><b>Wer es setzen darf.</b> Nur der Inhaber des Haushalts, geprüft im Speichern und
/// nicht erst am Endpunkt. Ein Modulrecht steht unter keiner Ressource, also greift der
/// Wächter nicht — die Schranke steht deshalb ausdrücklich daneben.</para>
/// <para><b>Wer es eingetragen hat, steht dabei.</b> Der Entwurf führt in Abschnitt 3.5 nur
/// Benutzer, Modul und Stufe. Die beiden Felder zur Herkunft kommen hinzu, weil ab hier jemand
/// Rechte vergibt — und das muss nachlesbar sein, bevor es benutzt wird. Sie jetzt mitzunehmen
/// kostet nichts; sie später nachzutragen hieße, für die ersten Einträge nie zu erfahren,
/// woher sie kamen.</para>
/// </remarks>
public class ModulePermission : IHouseholdOwned
{
    public int Id { get; set; }

    /// <summary>Der Haushalt — als blosse Kennung, wie bei jeder Fachentitaet.</summary>
    public int HouseholdId { get; set; }

    /// <summary>Wessen Recht. Ein Modulrecht gilt fuer einen Zugang, nicht fuer eine Person.</summary>
    public int UserId { get; set; }

    public User? User { get; set; }

    public AppModule Module { get; set; }

    public AccessLevel Level { get; set; }

    /// <summary>Wann es eingetragen wurde.</summary>
    public DateTime GrantedAt { get; set; }

    /// <summary>
    /// Wer es eingetragen hat.
    /// </summary>
    /// <remarks>
    /// Freiwillig, damit ein Eintrag aus einer Wanderung oder der Einrichtung keinen erfundenen
    /// Urheber bekommt. Was niemand eingetragen hat, soll auch niemanden nennen.
    /// </remarks>
    public int? GrantedByUserId { get; set; }
}
