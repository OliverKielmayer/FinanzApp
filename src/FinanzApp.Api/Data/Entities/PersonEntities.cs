namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Ein Mensch, über den der Haushalt Daten führt.
/// </summary>
/// <remarks>
/// <para><b>Ein Benutzer ist jemand, der sich anmeldet; eine Person ist jemand, über den Daten
/// geführt werden.</b> Meistens fällt beides zusammen — aber nicht immer: Ein Kind ist
/// mitversichert, taucht auf Arztrechnungen auf und hat keinen Zugang. Solange beides dasselbe
/// Feld war, ließ sich das nicht abbilden, ohne jemandem einen Zugang zu geben, den er nicht
/// haben soll.</para>
/// <para><b>Abgrenzung nach außen.</b> Diese Tabelle führt Menschen <em>des Haushalts</em> —
/// Mitglieder, Kinder, mitversicherte Angehörige. Versicherungsgesellschaften, Behandler und
/// Händler gehören <em>nicht</em> hierher. Sie jetzt mit hineinzunehmen wäre der erste Schritt
/// zu der Universaltabelle, vor der der Projektauftrag in Abschnitt 10 warnt. Ob sie eine eigene
/// Gegenpartei-Entität bekommen, ist eine spätere Entscheidung.</para>
/// <para><b>Noch ohne Abnehmer.</b> Stufe 1 der Umsetzung legt die Person an und ändert sonst
/// nichts — kein Vertrag, keine Rechnung zeigt bisher hierher. Das ist Absicht: Die Zuordnung
/// gehört zur Arbeit am jeweiligen Fachmodul, und Stufe 1 soll nachweislich nichts am Verhalten
/// ändern. Siehe <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 9.</para>
/// </remarks>
public class Person : IHouseholdOwned
{
    public int Id { get; set; }

    /// <summary>
    /// Der Haushalt — als blosse Kennung, ohne Navigation und ohne Fremdschluessel.
    /// </summary>
    /// <remarks>
    /// So haelt es jede Fachentitaet dieser Anwendung; eine echte Beziehung fuehren nur die
    /// Anmeldedaten. Der Wert kommt nicht von Hand, sondern aus <c>StampHousehold</c> beim
    /// Speichern, und gelesen wird ohnehin nur durch den Mandantenfilter. Hier als Einzige eine
    /// Beziehung zu ziehen, machte die Person zum Sonderfall — und Sonderfaelle sind das, worueber
    /// spaeter jemand stolpert.
    /// </remarks>
    public int HouseholdId { get; set; }

    /// <summary>Wie die Person in Listen erscheint.</summary>
    public required string DisplayName { get; set; }

    /// <summary>Vorname, sofern bekannt. Belege führen Namen selten einheitlich.</summary>
    public string? GivenName { get; set; }

    /// <summary>Nachname, sofern bekannt.</summary>
    public string? FamilyName { get; set; }

    /// <summary>
    /// Geburtsdatum, sofern bekannt — die private Krankenversicherung und manche Verträge
    /// brauchen es.
    /// </summary>
    public DateOnly? BirthDate { get; set; }

    /// <summary>
    /// Der Zugang dieser Person, sofern sie einen hat.
    /// </summary>
    /// <remarks>
    /// <para><b>Freiwillig, und das ist der Zweck der Trennung.</b> Eine Person ohne Zugang ist
    /// der Normalfall für mitversicherte Angehörige.</para>
    /// <para><b>Freigaben zeigen nie hierher, sondern immer auf den Benutzer.</b> Eine Freigabe
    /// ist eine Aussage über den Zugang zur Anwendung — wer keinen hat, kann keine bekommen.
    /// Fachliche Rollen (Versicherungsnehmer, Patient) zeigen umgekehrt auf die Person. Die
    /// beiden Begriffe hier zu vermischen wäre der Weg, auf dem jemand versehentlich Rechte
    /// bekommt, weil er auf einer Rechnung steht.</para>
    /// </remarks>
    public int? UserId { get; set; }

    public User? User { get; set; }

    public DateTime CreatedAt { get; set; }
}
