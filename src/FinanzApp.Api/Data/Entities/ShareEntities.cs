using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Eine Freigabe: Diese Person darf an diese eine Sache so weit heran.
/// </summary>
/// <remarks>
/// <para><b>Je Ressourcenart eine eigene Tabelle</b>, alle nach demselben Zuschnitt. Eine
/// gemeinsame Tabelle mit „Art und Kennung“ wäre kürzer und hätte keinen einzigen echten
/// Fremdschlüssel: Nichts hielte eine Freigabe davon ab, auf eine gelöschte Sache zu zeigen,
/// und nichts räumte sie mit auf.</para>
/// <para><b>Die Freigabe zeigt auf den Zugang, nicht auf die Person.</b> Sie ist eine Aussage
/// über <em>Zugang zur Anwendung</em>; wer keinen hat, kann keine bekommen. Fachliche Rollen —
/// Versicherungsnehmer, Patient, Halter — zeigen umgekehrt auf <see cref="Person"/>. Die beiden
/// Begriffe hier zu vermischen wäre derselbe Fehler wie eine Zugriffsstufe an
/// <see cref="PropertyShare"/>, wo sie Eigentumsanteile beschreibt.</para>
/// <para><b>Wer sie vergeben hat, steht dabei.</b> <c>GrantedByUserId</c> ist freiwillig, damit
/// ein Eintrag aus einer Wanderung keinen erfundenen Urheber bekommt.</para>
/// <para><b>Vorbelegt mit <see cref="AccessLevel.Read"/>.</b> Wer jemanden benennt, will ihn in
/// aller Regel mitlesen lassen; alles darüber soll man hinschreiben müssen. Anders als bei
/// <see cref="AccountShare"/>, wo <c>Write</c> steht — dort trägt die Vorbelegung nach, was ein
/// Benannter vor dem 08.12.2026 konnte.</para>
/// </remarks>
public abstract class Freigabe : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>Wer freigegeben bekommt — ein Zugang, keine Person.</summary>
    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>Wie weit der Benannte heran darf. <see cref="AccessLevel.None"/> entzieht.</summary>
    public AccessLevel Level { get; set; } = AccessLevel.Read;

    /// <summary>Wann sie vergeben wurde.</summary>
    public DateTime GrantedAt { get; set; }

    /// <summary>Wer sie vergeben hat — leer, wenn sie aus einer Wanderung stammt.</summary>
    public int? GrantedByUserId { get; set; }
}

/// <summary>Freigabe einer Versicherung.</summary>
public class PolicyShare : Freigabe
{
    public int PolicyId { get; set; }
    public Policy? Policy { get; set; }
}

/// <summary>Freigabe eines Fahrzeugs.</summary>
public class VehicleShare : Freigabe
{
    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
}

/// <summary>
/// Freigabe eines Belegs.
/// </summary>
/// <remarks>
/// <para><see cref="DocumentSharing"/> kennt nur „Haushalt“ und „nur ich“ und bleibt so. Es
/// braucht keinen dritten Wert: In der Kaskade steht die ausdrückliche Freigabe <em>vor</em> der
/// Regel für „privat“. Ein Beleg auf „nur ich“ mit einer Zeile hier ist genau einer Person
/// zusätzlich freigegeben — „privat“ heißt „niemand von allein“, nicht „niemand“.</para>
/// <para><b>Bis zum 08.12.2026 stimmte dieser Absatz nur zur Hälfte.</b> Der Wächter ließ den
/// Benannten heran, der Abfragefilter des Belegs fragte diese Liste aber gar nicht — er sah den
/// Beleg also nie. Das fiel erst auf, als der Freigabeschirm die Liste füllbar machte:
/// <c>FreigabeTests.Wer_an_einem_Beleg_benannt_ist_sieht_ihn</c> hält es seither fest.</para>
/// </remarks>
public class DocumentShare : Freigabe
{
    public int DocumentId { get; set; }
    public Document? Document { get; set; }
}

/// <summary>Freigabe eines Darlehens.</summary>
public class LoanShare : Freigabe
{
    public int LoanId { get; set; }
    public Loan? Loan { get; set; }
}

/// <summary>Freigabe eines Depots.</summary>
public class DepotShare : Freigabe
{
    public int DepotId { get; set; }
    public Depot? Depot { get; set; }
}

/// <summary>Freigabe einer Anschaffung.</summary>
public class PurchaseShare : Freigabe
{
    public int PurchaseId { get; set; }
    public Purchase? Purchase { get; set; }
}

/// <summary>Freigabe eines Arbeitsverhältnisses.</summary>
public class EmploymentShare : Freigabe
{
    public int EmploymentId { get; set; }
    public Employment? Employment { get; set; }
}

/// <summary>
/// Freigabe einer Arztrechnung.
/// </summary>
/// <remarks>
/// Ob Gesundheitsdaten eine eigene Stufe bekommen oder mit <see cref="SharingMode.Private"/>
/// auskommen, ist offen (Entwurf 7.1). Diese Tabelle nimmt die Entscheidung nicht vorweg: Sie
/// macht nur möglich, eine einzelne Rechnung jemandem zu zeigen, und ist bis zu einer
/// Entscheidung leer.
/// </remarks>
public class MedicalBillShare : Freigabe
{
    public int MedicalBillId { get; set; }
    public MedicalBill? MedicalBill { get; set; }
}
