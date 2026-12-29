using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Mail;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Führt die Verteiler, von denen Post kommt: einer je Absender, mit dem Weg hinaus.
/// </summary>
/// <remarks>
/// <para><b>Die Entscheidung liegt hier, der Abruf anderswo.</b> Ob aus einer Mail ein
/// Vorgang wird, entscheidet <see cref="NachtragenAsync"/>; wer die Mail geholt hat, ist
/// dafür ohne Belang. Darum steht die Regel an einer Stelle und nicht einmal am Knopf und
/// einmal im Zeitplan.</para>
/// <para><b>Warum nichts automatisch abgemeldet wird.</b> Eine Abmeldung geht nach draußen
/// und ist nicht zurückzuholen. Ein Programm, das sie von sich aus abschickt, trifft
/// irgendwann den Verteiler, an dem die Änderung der Geschäftsbedingungen hing. Der Dienst
/// hält den Weg bereit; gedrückt wird er von einem Menschen.</para>
/// </remarks>
public sealed class NewsletterService(
    FinanzAppDbContext db,
    IHttpClientFactory netz,
    IClock clock,
    ILogger<NewsletterService> log)
{
    /// <summary>Der Name, unter dem der Ausgang zum Abmelden registriert ist.</summary>
    public const string Ausgang = "newsletter-abmeldung";

    /// <summary>Was RFC 8058 als Rumpf des Einklicks vorschreibt.</summary>
    private const string EinklickRumpf = "List-Unsubscribe=One-Click";

    /// <summary>
    /// Trägt eine eingetroffene Nachricht am Verteiler nach und sagt, ob ein Vorgang entstehen soll.
    /// </summary>
    /// <returns>
    /// <c>true</c>, wenn der Verteiler auf der Liste zum Behalten steht — dann geht die Mail
    /// ihren bisherigen Weg. <c>false</c>, wenn sie nur hier vermerkt wird.
    /// </returns>
    public async Task<bool> NachtragenAsync(
        string absender, string betreff, Abmeldeweg weg, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(weg);

        var schluessel = Schluessel(absender);

        if (schluessel.Length == 0)
        {
            // Ohne Adresse gibt es nichts wiederzuerkennen. Dann lieber den bisherigen Weg:
            // ein Vorgang, den jemand sieht, statt einer Mail, die lautlos verschwindet.
            return true;
        }

        var zeile = await db.Newsletters.FirstOrDefaultAsync(n => n.Sender == schluessel, ct);

        if (zeile is null)
        {
            zeile = new Newsletter
            {
                HouseholdId = db.CurrentHouseholdId,
                OwnerUserId = db.CurrentUserId,
                Sender = schluessel,
                Seen = 0,
            };

            db.Newsletters.Add(zeile);
        }

        zeile.SenderName = Gekuerzt(Anzeigename(absender)) ?? "";
        zeile.LastSubject = Gekuerzt(betreff) ?? "";
        zeile.LastSeenAt = clock.Now;
        zeile.Seen++;

        // Die Wege werden bei jedem Wiedersehen frisch uebernommen. Verteiler wechseln ihre
        // Abmeldeadresse, und eine veraltete waere ein Knopf, der ins Leere fuehrt.
        zeile.UnsubscribeUrl = Gekuerzt(weg.Url, 1000);
        zeile.UnsubscribeMail = Gekuerzt(weg.Mailto, 500);
        zeile.OneClick = weg.OneClick;

        await db.SaveChangesAsync(ct);

        return zeile.Keep;
    }

    /// <summary>Alle Verteiler, die zuletzt gesehenen zuerst.</summary>
    public async Task<IReadOnlyList<NewsletterDto>> ListAsync(CancellationToken ct = default)
        => await db.Newsletters.AsNoTracking()
            .OrderByDescending(n => n.LastSeenAt)
            .Select(n => ToDto(n))
            .ToListAsync(ct);

    /// <summary>Setzt oder nimmt die Entscheidung, Post von hier zu behalten.</summary>
    public async Task<NewsletterDto?> KeepAsync(int id, bool keep, CancellationToken ct = default)
    {
        var zeile = await db.Newsletters.FirstOrDefaultAsync(n => n.Id == id, ct);

        if (zeile is null)
        {
            return null;
        }

        zeile.Keep = keep;
        await db.SaveChangesAsync(ct);

        return ToDto(zeile);
    }

    /// <summary>
    /// Schickt die Abmeldung ab — nur dort, wo ein Druck sie wirklich erledigt.
    /// </summary>
    /// <remarks>
    /// Ohne <see cref="Newsletter.OneClick"/> geschieht hier nichts. Der Verteiler verlangt
    /// dann eine Seite im Browser, und ein Knopf, der an seiner Stelle etwas abschickt, wäre
    /// einer, der sicher nichts bewirkt. Die Adresse steht dafür in der Antwort.
    /// </remarks>
    public async Task<NewsletterUnsubscribeResultDto?> UnsubscribeAsync(
        int id, CancellationToken ct = default)
    {
        var zeile = await db.Newsletters.FirstOrDefaultAsync(n => n.Id == id, ct);

        if (zeile is null)
        {
            return null;
        }

        if (!zeile.OneClick || string.IsNullOrWhiteSpace(zeile.UnsubscribeUrl))
        {
            return new NewsletterUnsubscribeResultDto
            {
                Sent = false,
                Message = zeile.UnsubscribeUrl is { Length: > 0 }
                    ? "Dieser Verteiler verlangt einen Klick im Browser."
                    : zeile.UnsubscribeMail is { Length: > 0 }
                        ? "Dieser Verteiler nimmt die Abmeldung nur per Mail."
                        : "Dieser Verteiler nennt keinen Abmeldeweg.",
                Url = zeile.UnsubscribeUrl,
                Mailto = zeile.UnsubscribeMail,
            };
        }

        try
        {
            using var client = netz.CreateClient(Ausgang);
            using var rumpf = new StringContent(
                EinklickRumpf, System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");

            var antwort = await client.PostAsync(zeile.UnsubscribeUrl, rumpf, ct);

            if (!antwort.IsSuccessStatusCode)
            {
                return new NewsletterUnsubscribeResultDto
                {
                    Sent = false,
                    Message = $"Der Verteiler antwortete mit {(int)antwort.StatusCode}.",
                    Url = zeile.UnsubscribeUrl,
                };
            }

            // Abgeschickt, nicht bestaetigt. Ob der Verteiler sich daran haelt, zeigt erst,
            // dass keine Post mehr kommt -- darum bleibt die Zeile stehen.
            zeile.UnsubscribedAt = clock.Now;
            await db.SaveChangesAsync(ct);

            return new NewsletterUnsubscribeResultDto
            {
                Sent = true,
                Message = "Abmeldung abgeschickt.",
                Url = zeile.UnsubscribeUrl,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(ex, "Abmeldung bei einem Verteiler nicht abgeschickt.");

            return new NewsletterUnsubscribeResultDto
            {
                Sent = false,
                Message = "Der Verteiler war nicht erreichbar.",
                Url = zeile.UnsubscribeUrl,
            };
        }
    }

    /// <summary>Die Adresse, klein geschrieben, ohne Anzeigename und Klammern.</summary>
    /// <remarks>
    /// Der Absender kommt als <c>Name &lt;a@b.de&gt;</c> oder nackt. Beides muss auf
    /// denselben Schlüssel führen, sonst stünde derselbe Verteiler zweimal da.
    /// </remarks>
    private static string Schluessel(string? absender)
    {
        var text = (absender ?? "").Trim();
        var auf = text.LastIndexOf('<');
        var zu = text.LastIndexOf('>');

        if (auf >= 0 && zu > auf)
        {
            text = text[(auf + 1)..zu];
        }

        return text.Trim().ToLowerInvariant();
    }

    /// <summary>Der Name vor der Adresse, oder die Adresse selbst.</summary>
    private static string Anzeigename(string? absender)
    {
        var text = (absender ?? "").Trim();
        var auf = text.LastIndexOf('<');

        var name = auf > 0 ? text[..auf].Trim().Trim('"').Trim() : "";

        return name.Length > 0 ? name : Schluessel(absender);
    }

    /// <summary>Auf die Laenge bringen, die die Spalte hergibt.</summary>
    /// <remarks>
    /// Betreff und Absender kommen von fremden Servern und halten sich an keine Länge. Ohne
    /// das Kürzen scheitert das Speichern an der Spaltenbreite — und der Verteiler bliebe
    /// unvermerkt, mit einer Meldung, aus der niemand auf einen langen Betreff schliesst.
    /// </remarks>
    private static string? Gekuerzt(string? text, int laenge = 300)
        => text is null ? null : text.Length <= laenge ? text : text[..laenge];

    private static NewsletterDto ToDto(Newsletter n) => new()
    {
        Id = n.Id,
        Sender = n.Sender,
        SenderName = n.SenderName,
        LastSubject = n.LastSubject,
        LastSeenAt = n.LastSeenAt,
        Seen = n.Seen,
        Keep = n.Keep,
        OneClick = n.OneClick,
        HasUrl = n.UnsubscribeUrl is { Length: > 0 },
        HasMail = n.UnsubscribeMail is { Length: > 0 },
        UnsubscribedAt = n.UnsubscribedAt,
    };
}
