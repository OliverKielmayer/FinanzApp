using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Der Haushalt besitzt die Daten: Konten, Buchungen, Budgets, Depots, Darlehen. Benutzer melden
/// sich einzeln an und gehören genau einem Haushalt. Jede Abfrage filtert darauf.
/// </summary>
public class Household
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public DateTime CreatedAt { get; set; }

    public List<User> Users { get; set; } = [];
    public List<Invitation> Invitations { get; set; } = [];
}

public class User
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public Household? Household { get; set; }

    public required string Name { get; set; }

    /// <summary>Anmeldename. Klein geschrieben abgelegt, damit der Vergleich eindeutig bleibt.</summary>
    public required string Email { get; set; }

    /// <summary>Hash im Format von <c>PasswordHasher</c> (PBKDF2). Nie das Passwort selbst.</summary>
    public required string PasswordHash { get; set; }

    public HouseholdRole Role { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastSeenAt { get; set; }

    /// <summary>
    /// Ob die Anmeldung einen zweiten Faktor verlangt.
    /// </summary>
    /// <remarks>
    /// <b>Bis zum 09.12.2026 stand dieses Feld allein da.</b> Es wurde angezeigt — die
    /// Einstellungen schrieben „Zwei-Faktor-Anmeldung aktiv“ —, aber von keiner Stelle
    /// gesetzt und von der Anmeldung nie gelesen. Hätte es jemand in der Datenbank auf wahr
    /// gesetzt, hätte der Schirm einen Schutz behauptet, den die Anmeldung nicht kannte.
    /// Seitdem hängt es an <see cref="TwoFactorSecret"/> und wird bei jeder Anmeldung
    /// geprüft.
    /// </remarks>
    public bool TwoFactorEnabled { get; set; }

    /// <summary>
    /// Das gemeinsame Geheimnis mit der Authenticator-App, in Base32.
    /// </summary>
    /// <remarks>
    /// <para><b>Im Klartext, und das ist unvermeidlich.</b> Anders als ein Kennwort muss die
    /// Anwendung dieses Geheimnis zurückrechnen können, um den Code zu prüfen — ein Hash
    /// davon wäre wertlos. Wer die Datenbankdatei hat, hat damit auch den zweiten Faktor; der
    /// Schutz gilt gegen ein erratenes Kennwort aus der Ferne, nicht gegen jemanden, der schon
    /// an der Datei ist. Gegen den schützt die Verschlüsselung des Datenträgers, nicht diese
    /// Spalte.</para>
    /// <para>Steht hier etwas und <see cref="TwoFactorEnabled"/> ist falsch, dann läuft eine
    /// Einrichtung, die noch niemand bestätigt hat. Erst der erste richtige Code schaltet
    /// scharf — sonst sperrte sich aus, wer den QR-Code scannt und die App danach löscht.
    /// </para>
    /// </remarks>
    public string? TwoFactorSecret { get; set; }

    /// <summary>Seit wann der zweite Faktor scharf ist.</summary>
    public DateTime? TwoFactorEnabledAt { get; set; }

    /// <summary>Die Codes, die das Telefon einmalig ersetzen.</summary>
    public List<TwoFactorRecoveryCode> RecoveryCodes { get; set; } = [];

    /// <summary>Zeitpunkt, ab dem wieder ein Anmeldeversuch erlaubt ist.</summary>
    public DateTime? LockedUntil { get; set; }

    /// <summary>Fehlversuche seit der letzten erfolgreichen Anmeldung.</summary>
    public int FailedAttempts { get; set; }

    public List<UserSession> Sessions { get; set; } = [];
}

/// <summary>
/// Ein Code, der das Telefon einmalig ersetzt.
/// </summary>
/// <remarks>
/// <para><b>Ohne diese Codes wäre der zweite Faktor eine Falle.</b> Ein verlorenes Telefon
/// hieße sonst: ausgesperrt aus den eigenen Finanzdaten, und niemand kann aufmachen — es gibt
/// keinen Anbieter, bei dem man anruft. Zehn ausgedruckte Zeilen sind der ganze Rettungsweg.
/// </para>
/// <para><b>Gespeichert wird nur der Hash</b>, wie bei einem Kennwort: Wer die Datenbank liest,
/// soll die Codes nicht abschreiben können.</para>
/// </remarks>
public class TwoFactorRecoveryCode
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    /// <summary>
    /// SHA-256 des Codes, hexadezimal.
    /// </summary>
    /// <remarks>
    /// <b>Nicht PBKDF2 wie beim Kennwort, und das mit Absicht.</b> Die langsame Ableitung
    /// schützt ein Kennwort, das ein Mensch sich ausgedacht hat und das in jeder Wortliste
    /// steht. Dieser Code kommt aus dem Zufallsgenerator und trägt fünfzig Bit — dagegen
    /// hilft kein Wörterbuch, und zehn langsame Ableitungen bei jeder Anmeldung wären eine
    /// Sekunde Wartezeit ohne Gegenwert.
    /// </remarks>
    public required string CodeHash { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Wann er gebraucht wurde. Danach gilt er nie wieder.</summary>
    public DateTime? UsedAt { get; set; }
}

/// <summary>
/// Eine angemeldete Sitzung. Das Anmelde-Cookie trägt nur die Id — damit lässt sich eine Sitzung
/// serverseitig widerrufen, was „Angemeldet bleiben“ erst vertretbar macht.
/// </summary>
public class UserSession
{
    public Guid Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    /// <summary>Grobe Gerätekennung aus dem User-Agent, für die Sitzungsübersicht.</summary>
    public string? Device { get; set; }

    public bool IsActive(DateTime now) => RevokedAt is null && ExpiresAt > now;
}

/// <summary>Einladungscode, mit dem ein neuer Benutzer einem Haushalt beitritt.</summary>
public class Invitation
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public Household? Household { get; set; }

    /// <summary>Format <c>HH-XXXX-XXXX</c>, ohne leicht verwechselbare Zeichen.</summary>
    public required string Code { get; set; }

    /// <summary>Rolle, die der Beitretende bekommt.</summary>
    public HouseholdRole Role { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RedeemedAt { get; set; }
    public int? RedeemedByUserId { get; set; }

    public bool IsOpen(DateTime now) => RedeemedAt is null && ExpiresAt > now;
}

/// <summary>
/// Anforderung zum Zurücksetzen des Passworts. Abgelegt wird nur der Hash des Tokens — wer die
/// Datenbank liest, kann damit kein Passwort zurücksetzen.
/// </summary>
public class PasswordResetToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    public required string TokenHash { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}
