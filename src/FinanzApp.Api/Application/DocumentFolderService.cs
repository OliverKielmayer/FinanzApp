using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>Ordner der Ablage: anlegen, umbenennen, verschieben, wegnehmen.</summary>
/// <remarks>
/// <para><b>Was er nicht tut.</b> Er fasst keine Datei an. Ein Ordner ist eine Sortierung in
/// der Anwendung, der Beleg bleibt auf der Platte liegen, wo er liegt — siehe
/// <see cref="DocumentFolder"/>. Wer das ändern will, muss es ausdrücklich bauen und dabei
/// beantworten, was bei einem halb gelungenen Lauf über sechshundert Belege geschieht.</para>
/// <para><b>Die Haushaltsgrenze steht im Modell.</b> Jede Abfrage hier läuft über den
/// Mandantenfilter des Kontextes; rohes SQL umginge ihn. Darum keine einzige Zeile SQL in
/// dieser Datei.</para>
/// </remarks>
public sealed class DocumentFolderService(FinanzAppDbContext db, IClock clock)
{
    /// <summary>Wie tief die Ablage gehen darf.</summary>
    /// <remarks>
    /// Vier Ebenen unter dem Bereich. Nicht, weil fünf schaden würden, sondern weil eine Ablage
    /// ohne Boden eine ist, in der man sich verläuft: Jede Ebene mehr ist ein Klick mehr auf
    /// dem Weg zu einem Blatt, und zurück ist es derselbe Weg. Wer tiefer schachteln will,
    /// sucht in Wahrheit nach einem Schlagwort.
    /// </remarks>
    public const int MaximaleTiefe = 4;

    /// <summary>Die längste erlaubte Beschriftung.</summary>
    public const int MaximaleNamenslaenge = 60;

    /// <summary>Alle Ordner eines Bereichs — oder aller Bereiche, wenn keiner genannt ist.</summary>
    /// <remarks>
    /// Flach und nicht als Baum. Wer die Ebenen braucht, hat mit <see cref="DocumentFolderDto.ParentId"/>
    /// alles, um sie zu bilden; wer nur eine Liste will, muss keinen Baum zerlegen. Und eine
    /// flache Antwort lässt sich nicht halb laden.
    /// </remarks>
    public async Task<IReadOnlyList<DocumentFolderDto>> ListAsync(
        DocumentArea? area = null, CancellationToken ct = default)
    {
        var ordner = await db.DocumentFolders.AsNoTracking()
            .Where(f => area == null || f.Area == area)
            .OrderBy(f => f.Area).ThenBy(f => f.Name)
            .ToListAsync(ct);

        if (ordner.Count == 0) { return []; }

        var ids = ordner.Select(f => f.Id).ToList();

        // Eine Abfrage für alle Zählungen und nicht eine je Ordner. Bei einer Ablage mit
        // dreißig Ordnern wären das dreißig Abfragen für eine Liste, die als eine kommt.
        var belege = await db.Documents.AsNoTracking()
            .Where(d => d.FolderId != null && ids.Contains(d.FolderId.Value))
            .GroupBy(d => d.FolderId!.Value)
            .Select(g => new { Id = g.Key, Anzahl = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Anzahl, ct);

        var eltern = ordner.Where(f => f.ParentId is not null)
            .Select(f => f.ParentId!.Value).ToHashSet();

        return [.. ordner.Select(f => new DocumentFolderDto
        {
            Id = f.Id,
            Area = f.Area,
            ParentId = f.ParentId,
            Name = f.Name,
            DocumentCount = belege.GetValueOrDefault(f.Id),
            HasChildren = eltern.Contains(f.Id),
        })];
    }

    /// <summary>Legt einen Ordner an.</summary>
    public async Task<DocumentFolderDto> CreateAsync(
        CreateDocumentFolderRequest request, CancellationToken ct = default)
    {
        var name = Geglaettet(request.Name);
        var bereich = request.Area;
        var tiefe = 1;

        if (request.ParentId is { } oben)
        {
            var eltern = await db.DocumentFolders.FirstOrDefaultAsync(f => f.Id == oben, ct)
                ?? throw new RuleViolationException("Den Ordner darüber gibt es nicht.");

            // Der Bereich kommt vom Elternteil und nicht aus dem Antrag. Beide zu glauben
            // hiesse, sich für den Fall entscheiden zu müssen, dass sie sich widersprechen.
            if (eltern.Area != request.Area)
            {
                throw new RuleViolationException(
                    "Ein Ordner steht im selben Bereich wie der Ordner darüber.");
            }

            bereich = eltern.Area;
            tiefe = await TiefeAsync(eltern, ct) + 1;
        }

        if (tiefe > MaximaleTiefe)
        {
            throw new RuleViolationException(
                $"Tiefer als {MaximaleTiefe} Ebenen geht die Ablage nicht. "
                + "Was so tief liegt, findet niemand mehr durch Blättern.");
        }

        await FreiAsync(bereich, request.ParentId, name, ausser: null, ct);

        var neu = new DocumentFolder
        {
            Area = bereich,
            ParentId = request.ParentId,
            Name = name,
            CreatedAt = clock.Now,
        };

        db.DocumentFolders.Add(neu);
        await db.SaveChangesAsync(ct);

        return new DocumentFolderDto
        {
            Id = neu.Id,
            Area = neu.Area,
            ParentId = neu.ParentId,
            Name = neu.Name,
            DocumentCount = 0,
            HasChildren = false,
        };
    }

    /// <summary>Gibt dem Ordner einen anderen Namen.</summary>
    public async Task<bool> RenameAsync(int id, string name, CancellationToken ct = default)
    {
        var ordner = await db.DocumentFolders.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (ordner is null) { return false; }

        var neu = Geglaettet(name);
        await FreiAsync(ordner.Area, ordner.ParentId, neu, ausser: id, ct);

        ordner.Name = neu;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Hängt den Ordner woanders ein.</summary>
    public async Task<bool> MoveAsync(int id, int? parentId, CancellationToken ct = default)
    {
        var ordner = await db.DocumentFolders.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (ordner is null) { return false; }

        if (parentId == id)
        {
            throw new RuleViolationException("Ein Ordner kann nicht in sich selbst liegen.");
        }

        var tiefeOben = 0;

        if (parentId is { } oben)
        {
            var eltern = await db.DocumentFolders.FirstOrDefaultAsync(f => f.Id == oben, ct)
                ?? throw new RuleViolationException("Den Ordner darüber gibt es nicht.");

            if (eltern.Area != ordner.Area)
            {
                throw new RuleViolationException(
                    "Ein Ordner wechselt den Bereich nicht. Lege ihn dort neu an.");
            }

            // Der Ring. Ohne diese Probe haengt ein Ast an sich selbst: Er verschwindet aus
            // jeder Ansicht, die beim Bereich beginnt, und keine Abfrage meldet einen Fehler.
            if (await LiegtDarunterAsync(eltern, id, ct))
            {
                throw new RuleViolationException(
                    "Der Ordner darüber liegt selbst in diesem — dann hinge er an sich selbst.");
            }

            tiefeOben = await TiefeAsync(eltern, ct);
        }

        if (tiefeOben + 1 + await HoeheAsync(id, ct) > MaximaleTiefe)
        {
            throw new RuleViolationException(
                $"Dort hinein passt er nicht: Mit allem, was darin liegt, wäre die Ablage "
                + $"tiefer als {MaximaleTiefe} Ebenen.");
        }

        await FreiAsync(ordner.Area, parentId, ordner.Name, ausser: id, ct);

        ordner.ParentId = parentId;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Nimmt den Ordner weg — aber nur, wenn nichts mehr darin liegt.</summary>
    /// <remarks>
    /// <b>Abweisen und nicht mitnehmen.</b> Ein Ordner mit Belegen ließe sich leeren, indem
    /// man sie in den Bereich zurücklegt, und einer mit Unterordnern, indem man die eine Ebene
    /// hochzieht. Beides wäre eine Entscheidung, die der Löschende nicht getroffen hat: Er hat
    /// „weg mit dem Ordner" gemeint und bekäme „und auch mit der Ordnung darin".
    /// </remarks>
    public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
    {
        var ordner = await db.DocumentFolders.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (ordner is null) { return false; }

        var belege = await db.Documents.CountAsync(d => d.FolderId == id, ct);
        var kinder = await db.DocumentFolders.CountAsync(f => f.ParentId == id, ct);

        if (belege > 0 || kinder > 0)
        {
            throw new RuleViolationException(
                $"„{ordner.Name}“ ist nicht leer — "
                + Inhalt(belege, kinder)
                + ". Räume ihn erst aus.");
        }

        db.DocumentFolders.Remove(ordner);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Legt ein Dokument in einen Ordner — oder zurück in den Bereich.</summary>
    public async Task<bool> SetDocumentFolderAsync(
        int documentId, int? folderId, CancellationToken ct = default)
    {
        var beleg = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (beleg is null) { return false; }

        if (folderId is { } ziel)
        {
            var ordner = await db.DocumentFolders.FirstOrDefaultAsync(f => f.Id == ziel, ct)
                ?? throw new RuleViolationException("Den Ordner gibt es nicht.");

            // Der Ordner muss im Bereich des Belegs stehen. Sonst zeigte die Zeile einen Weg,
            // den kein Schirm geht: Wer den Bereich waehlt, sieht den Ordner nicht.
            if (ordner.Area != beleg.Area)
            {
                throw new RuleViolationException(
                    $"Der Beleg liegt im Bereich {DocumentAreaNames.Label(beleg.Area)}, "
                    + $"der Ordner in {DocumentAreaNames.Label(ordner.Area)}. "
                    + "Ändere erst den Bereich des Belegs.");
            }
        }

        beleg.FolderId = folderId;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Legt mehrere Belege in denselben Ordner — oder nimmt sie alle heraus.</summary>
    /// <remarks>
    /// <para>Derselbe Riegel wie am einzelnen Beleg: Ein Ordner gehört zu einem Bereich, und
    /// ein Beleg aus einem anderen fände sich darin nie wieder — wer den Bereich wählt, sieht
    /// den Ordner gar nicht. Beim Stapel wird deshalb <b>nicht</b> abgebrochen, sondern die
    /// Zeile übergangen und gezählt: Bei dreißig gewählten Belegen soll nicht einer aus einem
    /// fremden Bereich die anderen neunundzwanzig verhindern.</para>
    /// <para>Belege, die schon dort liegen, zählen als übergangen. Sie zu bewegen wäre ein
    /// Schreibvorgang ohne Wirkung, und in der Meldung eine Zahl, die etwas verspricht.</para>
    /// </remarks>
    public async Task<BatchDocumentResultDto> SetDocumentFolderBatchAsync(
        BatchFolderDocumentsRequest request, CancellationToken ct = default)
    {
        var ids = request.DocumentIds.Distinct().ToList();

        DocumentFolder? ordner = null;

        if (request.FolderId is { } ziel)
        {
            ordner = await db.DocumentFolders.FirstOrDefaultAsync(f => f.Id == ziel, ct)
                ?? throw new RuleViolationException("Den Ordner gibt es nicht.");
        }

        var belege = await db.Documents.Where(d => ids.Contains(d.Id)).ToListAsync(ct);

        var gelegt = 0;
        var fremd = 0;

        foreach (var beleg in belege)
        {
            if (ordner is not null && ordner.Area != beleg.Area)
            {
                fremd++;
                continue;
            }

            if (beleg.FolderId == request.FolderId)
            {
                continue;
            }

            beleg.FolderId = request.FolderId;
            gelegt++;
        }

        if (gelegt > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        var teile = new List<string>
        {
            ordner is null
                ? $"{gelegt} herausgenommen"
                : $"{gelegt} in {ordner.Name} gelegt",
        };

        // Der Grund steht nur da, wo er eintreten kann, und er nennt den Bereich: Ohne ihn
        // weiss niemand, wonach er die uebergangenen Zeilen durchsehen soll.
        if (fremd > 0)
        {
            teile.Add($"{fremd} aus einem anderen Bereich als "
                + $"{DocumentAreaNames.Label(ordner!.Area)}");
        }

        return new BatchDocumentResultDto
        {
            Changed = gelegt,
            Skipped = ids.Count - gelegt,
            Message = string.Join(" · ", teile),
        };
    }

    /// <summary>Was in einem Ordner liegt, in Worten.</summary>
    public static string Inhalt(int belege, int kinder)
    {
        var teile = new List<string>();

        if (belege > 0) { teile.Add(belege == 1 ? "ein Beleg" : $"{belege} Belege"); }
        if (kinder > 0) { teile.Add(kinder == 1 ? "ein Ordner" : $"{kinder} Ordner"); }

        return teile.Count == 0 ? "er ist leer" : $"darin {string.Join(" und ", teile)}";
    }

    /// <summary>Der Name ohne Leerraum an den Rändern und ohne verbotene Zeichen.</summary>
    /// <remarks>
    /// Kein Schrägstrich und kein Backslash: Ein Ordner heißt nicht „Wohnen/Strom", denn dann
    /// stünde in einer Zeile ein Weg, den es nicht gibt. Wer zwei Ebenen will, legt zwei
    /// Ordner an.
    /// </remarks>
    public static string Geglaettet(string name)
    {
        var sauber = (name ?? string.Empty).Trim();

        if (sauber.Length == 0)
        {
            throw new RuleViolationException("Ein Ordner braucht einen Namen.");
        }

        if (sauber.Contains('/') || sauber.Contains('\\'))
        {
            throw new RuleViolationException(
                "Ein Schrägstrich im Namen sieht nach zwei Ebenen aus und ist keine. "
                + "Lege zwei Ordner an.");
        }

        if (sauber.Length > MaximaleNamenslaenge)
        {
            throw new RuleViolationException(
                $"Der Name ist länger als {MaximaleNamenslaenge} Zeichen.");
        }

        return sauber;
    }

    /// <summary>Weist ab, wenn daneben schon einer so heißt.</summary>
    private async Task FreiAsync(
        DocumentArea area, int? parentId, string name, int? ausser, CancellationToken ct)
    {
        // Gross und klein sind dasselbe Fach. „Vertraege" neben „vertraege" waeren zwei
        // Schilder, die man beim Lesen nicht auseinanderhaelt.
        var belegt = await db.DocumentFolders
            .Where(f => f.Area == area && f.ParentId == parentId && f.Id != ausser)
            .Select(f => f.Name)
            .ToListAsync(ct);

        if (belegt.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new RuleViolationException($"Hier gibt es „{name}“ schon.");
        }
    }

    /// <summary>Auf welcher Ebene der Ordner steht — unmittelbar im Bereich ist eins.</summary>
    private async Task<int> TiefeAsync(DocumentFolder ordner, CancellationToken ct)
    {
        var tiefe = 1;
        var lauf = ordner;

        while (lauf.ParentId is { } oben)
        {
            tiefe++;

            // Eine Schranke gegen den Ring, den es nicht geben darf. Ohne sie liefe diese
            // Schleife endlos, falls doch einmal einer entsteht -- und eine Anwendung, die
            // haengt, sagt nicht, warum.
            if (tiefe > MaximaleTiefe + 1) { break; }

            lauf = await db.DocumentFolders.AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == oben, ct);

            if (lauf is null) { break; }
        }

        return tiefe;
    }

    /// <summary>Wie viele Ebenen unter dem Ordner noch hängen — er selbst zählt nicht.</summary>
    private async Task<int> HoeheAsync(int id, CancellationToken ct)
    {
        var alle = await db.DocumentFolders.AsNoTracking()
            .Select(f => new { f.Id, f.ParentId })
            .ToListAsync(ct);

        var hoehe = 0;
        var ebene = alle.Where(f => f.ParentId == id).Select(f => f.Id).ToList();

        while (ebene.Count > 0 && hoehe <= MaximaleTiefe)
        {
            hoehe++;
            ebene = [.. alle.Where(f => f.ParentId is { } p && ebene.Contains(p)).Select(f => f.Id)];
        }

        return hoehe;
    }

    /// <summary>Ob <paramref name="ordner"/> irgendwo unter <paramref name="id"/> hängt.</summary>
    private async Task<bool> LiegtDarunterAsync(
        DocumentFolder ordner, int id, CancellationToken ct)
    {
        var lauf = ordner;
        var schritte = 0;

        while (lauf?.ParentId is { } oben)
        {
            if (oben == id) { return true; }
            if (++schritte > MaximaleTiefe + 1) { break; }

            lauf = await db.DocumentFolders.AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == oben, ct);
        }

        return false;
    }
}
