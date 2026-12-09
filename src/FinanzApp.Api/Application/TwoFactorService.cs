using System.Security.Cryptography;
using System.Text;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Einrichten, Prüfen und Abschalten des zweiten Faktors.
/// </summary>
/// <remarks>
/// <para><b>Der Weg hat drei Schritte, und das ist Absicht.</b> Anfangen legt ein Geheimnis an,
/// das noch nichts bewirkt; erst ein richtig eingetippter Code schaltet scharf. Wer den
/// QR-Code scannt und die App danach löscht, hat damit nichts verloren — ohne diesen
/// Zwischenschritt hätte er sich ausgesperrt, bevor er je einen Code gesehen hat.</para>
/// <para><b>Abgeschaltet wird nur mit Code.</b> Sonst genügte ein übernommenes Sitzungs-Cookie,
/// um den zweiten Faktor zu entfernen — und der Schutz wäre genau dann weg, wenn er gebraucht
/// wird.</para>
/// </remarks>
public sealed class TwoFactorService(FinanzAppDbContext db, IClock clock)
{
    /// <summary>Wie viele Wiederherstellungscodes beim Scharfschalten entstehen.</summary>
    public const int RecoveryCodeCount = 10;

    /// <summary>Der Name, unter dem der Eintrag in der App erscheint.</summary>
    private const string Issuer = "FinanzApp";

    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>
    /// Der Zeitpunkt, mit dem der Einmalcode rechnet.
    /// </summary>
    /// <remarks>
    /// <b>Ausdruecklich umgerechnet statt stillschweigend.</b> Der Einmalcode zaehlt
    /// Dreissig-Sekunden-Schritte seit 1970 in UTC; die Uhr der Anwendung liefert Ortszeit.
    /// Die Umwandlung geschieht in C# auch von allein — aber eine Uhr, deren Zeitangabe keine
    /// Zone nennt, wuerde dabei als Ortszeit gelesen, und in einem Pruefstand mit fester Zeit
    /// faellt das erst auf, wenn die Sommerzeit wechselt.
    /// </remarks>
    private DateTimeOffset Jetzt => new(
        clock.Now.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(clock.Now, DateTimeKind.Local)
            : clock.Now);

    /// <summary>
    /// Legt ein Geheimnis an und gibt zurück, was die App braucht.
    /// </summary>
    /// <remarks>
    /// Ein erneuter Aufruf wirft das alte Geheimnis weg und beginnt von vorn: Wer die
    /// Einrichtung abbricht und später wieder anfängt, soll nicht auf einen QR-Code treffen,
    /// den er vor Wochen halb gescannt hat.
    /// </remarks>
    public async Task<TwoFactorSetup?> BeginSetupAsync(int userId, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || user.TwoFactorEnabled)
        {
            return null;
        }

        var geheimnis = TimeBasedCode.NewSecret();

        user.TwoFactorSecret = geheimnis;
        await db.SaveChangesAsync(ct);

        return new TwoFactorSetup(
            geheimnis,
            TimeBasedCode.Readable(geheimnis),
            TimeBasedCode.Uri(geheimnis, Issuer, user.Email));
    }

    /// <summary>
    /// Schaltet scharf, wenn der Code stimmt — und gibt die Wiederherstellungscodes zurück.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Codes werden hier einmal im Klartext zurückgegeben und nie wieder.</b> In
    /// der Datenbank steht nur ihr Hash. Wer sie nicht aufschreibt, bekommt sie nicht noch
    /// einmal — neu erzeugen geht, aber dann gelten die alten nicht mehr.</para>
    /// <para>Ältere Codes aus einer früheren Einrichtung fallen weg. Zwei Sätze gültiger
    /// Rettungsschlüssel nebeneinander wären einer zu viel, und niemand wüsste, welcher Zettel
    /// noch zählt.</para>
    /// </remarks>
    public async Task<IReadOnlyList<string>?> ConfirmSetupAsync(
        int userId, string code, CancellationToken ct = default)
    {
        var user = await db.Users
            .Include(u => u.RecoveryCodes)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null
            || user.TwoFactorEnabled
            || user.TwoFactorSecret is not { Length: > 0 } geheimnis
            || !TimeBasedCode.Verify(geheimnis, code, Jetzt))
        {
            return null;
        }

        user.TwoFactorEnabled = true;
        user.TwoFactorEnabledAt = clock.Now;

        db.TwoFactorRecoveryCodes.RemoveRange(user.RecoveryCodes);

        var klartext = new List<string>(RecoveryCodeCount);

        for (var i = 0; i < RecoveryCodeCount; i++)
        {
            var neu = NewRecoveryCode();
            klartext.Add(neu);

            db.TwoFactorRecoveryCodes.Add(new TwoFactorRecoveryCode
            {
                UserId = user.Id,
                CodeHash = HashOf(neu),
                CreatedAt = clock.Now,
            });
        }

        await db.SaveChangesAsync(ct);
        return klartext;
    }

    /// <summary>
    /// Ob dieser Code den zweiten Faktor erfüllt — als Einmalcode oder als Rettungsschlüssel.
    /// </summary>
    /// <remarks>
    /// <para>Ein gebrauchter Rettungsschlüssel wird sofort entwertet. Ohne das wäre ein
    /// einziger abgelesener Zettel ein Dauerschlüssel.</para>
    /// <para>Der Einmalcode zuerst: Er ist der Normalfall, und ein Zahlendreher darin soll
    /// nicht zufällig einen Rettungsschlüssel treffen.</para>
    /// </remarks>
    public async Task<bool> VerifyAsync(int userId, string? code, CancellationToken ct = default)
    {
        var user = await db.Users
            .Include(u => u.RecoveryCodes)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is not { TwoFactorEnabled: true } || code is not { Length: > 0 })
        {
            return false;
        }

        if (TimeBasedCode.Verify(user.TwoFactorSecret, code, Jetzt))
        {
            return true;
        }

        var gesucht = HashOf(code);

        var treffer = user.RecoveryCodes.FirstOrDefault(
            r => r.UsedAt is null
                 && CryptographicOperations.FixedTimeEquals(
                     Encoding.ASCII.GetBytes(r.CodeHash), Encoding.ASCII.GetBytes(gesucht)));

        if (treffer is null)
        {
            return false;
        }

        treffer.UsedAt = clock.Now;
        await db.SaveChangesAsync(ct);

        return true;
    }

    /// <summary>
    /// Schaltet den zweiten Faktor ab — nur gegen einen gültigen Code.
    /// </summary>
    public async Task<bool> DisableAsync(int userId, string code, CancellationToken ct = default)
    {
        if (!await VerifyAsync(userId, code, ct))
        {
            return false;
        }

        var user = await db.Users
            .Include(u => u.RecoveryCodes)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
        {
            return false;
        }

        user.TwoFactorEnabled = false;
        user.TwoFactorSecret = null;
        user.TwoFactorEnabledAt = null;

        // Mit dem Geheimnis gehen die Rettungsschlüssel. Blieben sie stehen, öffneten sie beim
        // nächsten Einschalten eine Tür, von der niemand mehr weiß.
        db.TwoFactorRecoveryCodes.RemoveRange(user.RecoveryCodes);

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Wie viele Rettungsschlüssel noch ungebraucht sind.</summary>
    public Task<int> RemainingCodesAsync(int userId, CancellationToken ct = default)
        => db.TwoFactorRecoveryCodes
            .CountAsync(r => r.UserId == userId && r.UsedAt == null, ct);

    /// <summary>
    /// Ein Rettungsschlüssel: zehn Zeichen aus einem Alphabet ohne Verwechslungen.
    /// </summary>
    /// <remarks>
    /// Ohne I, O, 0 und 1 — der Code wird ausgedruckt und abgetippt, oft Monate später und
    /// unter Druck. Zehn Zeichen aus zweiunddreißig sind fünfzig Bit; dagegen hilft kein
    /// Raten.
    /// </remarks>
    private static string NewRecoveryCode()
    {
        var zeichen = new char[10];

        for (var i = 0; i < zeichen.Length; i++)
        {
            zeichen[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
        }

        // In zwei Gruppen, wie man es von solchen Zetteln kennt.
        return new string(zeichen[..5]) + "-" + new string(zeichen[5..]);
    }

    private static string HashOf(string code)
    {
        var sauber = code.Replace(" ", string.Empty).Replace("-", string.Empty).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sauber)));
    }
}

/// <summary>Was die Authenticator-App zum Einrichten braucht.</summary>
/// <param name="Secret">Das Geheimnis in Base32.</param>
/// <param name="Readable">Dasselbe in Vierergruppen, zum Abtippen.</param>
/// <param name="Uri">Die Adresse für den QR-Code.</param>
public sealed record TwoFactorSetup(string Secret, string Readable, string Uri);
