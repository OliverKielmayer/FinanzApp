using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Client.Services;

/// <summary>
/// Schlägt vor, wohin eine Mail gehört.
/// </summary>
/// <remarks>
/// <para><b>Ein Vorschlag und keine Entscheidung.</b> Verschoben wird erst, wenn jemand
/// drückt. Ein automatisches Einsortieren wäre etwas anderes als das, worum gebeten wurde —
/// und eine falsch einsortierte Mail sucht man an der Stelle, an der sie nicht liegt.</para>
/// <para><b>Woher der Vorschlag kommt:</b> aus dem Absender und dem Betreff. Wer einen Ordner
/// „Vodafone“ führt und eine Mail von Vodafone bekommt, meint fast immer diesen Ordner. Was
/// keinen Treffer hat, fällt auf einen Ordner <c>Erledigt</c> zurück — denselben Namen, den
/// der Ordnerdienst für Abgearbeitetes verwendet.</para>
/// <para><b>Lieber keinen Vorschlag als einen schlechten.</b> Ein Vorschlag, der oft danebenliegt,
/// ist schlimmer als keiner: Er wird zur Gewohnheit, und dann drückt man ihn auch an dem Tag,
/// an dem er falsch ist. Darum die Mindestlänge und die Sperrliste unten.</para>
/// </remarks>
public static class Ordnervorschlag
{
    /// <summary>
    /// Wörter, die auf alles passen und darum auf nichts.
    /// </summary>
    /// <remarks>
    /// Rechtsformen und Postwörter. „Rechnung“ steht mit Absicht <em>nicht</em> hier: Wer
    /// einen Ordner „Rechnungen“ führt, meint ihn auch.
    /// </remarks>
    private static readonly HashSet<string> Gesperrt = new(StringComparer.Ordinal)
    {
        "gmbh", "mbh", "aktiengesellschaft", "kgaa", "ohg", "gbr", "ltd", "inc", "corp",
        "noreply", "no-reply", "donotreply", "mailer", "newsletter", "postmaster",
        "service", "kundenservice", "kundendienst", "support", "info", "kontakt",
        "mail", "email", "e-mail", "nachricht", "mitteilung", "information", "post",
        "ihre", "ihr", "unsere", "unser", "sehr", "geehrte", "geehrter", "guten",
        "deutschland", "germany", "online", "digital", "group", "team",
    };

    /// <summary>Wie ein Ordner für Abgearbeitetes heißen kann.</summary>
    /// <remarks>
    /// <c>Erledigt</c> steht vorn, weil der Ordnerdienst genau so ablegt — wer beide Wege
    /// nutzt, findet alles an einer Stelle. Die übrigen sind das, was Mailprogramme sonst
    /// anlegen.
    /// </remarks>
    private static readonly string[] Abgearbeitet = ["erledigt", "archiv", "archive", "done"];

    /// <summary>
    /// Der Ordner, der am besten passt — oder <c>null</c>, wenn keiner passt.
    /// </summary>
    /// <param name="from">Der Absender, wie er in der Zeile steht.</param>
    /// <param name="subject">Der Betreff.</param>
    /// <param name="ordner">Die Ordner, in die sich etwas legen lässt.</param>
    public static MailFolderDto? Waehlen(
        string? from, string? subject, IReadOnlyList<MailFolderDto> ordner)
    {
        if (ordner.Count == 0)
        {
            return null;
        }

        var woerter = Woerter(from).Concat(Woerter(subject)).ToList();

        // Der Absender zählt mehr als der Betreff. Ein Betreff enthält oft den Namen eines
        // Dritten („Ihre Bestellung bei …“); wer die Mail ablegt, denkt an den Absender.
        var ausAbsender = Woerter(from).ToHashSet(StringComparer.Ordinal);

        MailFolderDto? bester = null;
        var bestenfalls = 0;

        foreach (var kandidat in ordner)
        {
            var name = Schlicht(kandidat.Name);
            if (name.Length < 4)
            {
                continue;
            }

            foreach (var wort in woerter)
            {
                var rang = Rang(name, wort, ausAbsender.Contains(wort));

                if (rang > bestenfalls)
                {
                    bestenfalls = rang;
                    bester = kandidat;
                }
            }
        }

        return bester ?? ordner.FirstOrDefault(
            o => Abgearbeitet.Contains(Schlicht(o.Name), StringComparer.Ordinal));
    }

    /// <summary>
    /// Wie gut ein Wort zu einem Ordnernamen passt. <c>0</c> heißt: gar nicht.
    /// </summary>
    /// <remarks>
    /// Die Stufen bewusst grob. Eine feinere Rechnung — Abstandsmaße, Teilwörter — gewänne
    /// Treffer, die keiner nachvollziehen kann; ein Vorschlag, den man sich nicht erklären
    /// kann, wird nicht geprüft, sondern geglaubt.
    /// </remarks>
    private static int Rang(string ordner, string wort, bool ausAbsender)
    {
        var gewicht = ausAbsender ? 1 : 0;

        // Gleich: „Vodafone“ und Ordner „Vodafone“.
        if (ordner == wort)
        {
            return 5 + gewicht;
        }

        // Der Ordner steckt im Wort oder umgekehrt — „Versicherung“ zu „Versicherungen“.
        // Nur in dieser Richtung ab vier Zeichen, sonst fände „AOK“ jeden Ordner mit „ok“.
        if (wort.Length >= 4 && ordner.Contains(wort, StringComparison.Ordinal))
        {
            return 3 + gewicht;
        }

        if (wort.Contains(ordner, StringComparison.Ordinal))
        {
            return 2 + gewicht;
        }

        return 0;
    }

    /// <summary>
    /// Die brauchbaren Wörter eines Textes.
    /// </summary>
    /// <remarks>
    /// Aus einer Adresse kommt auch der Namensteil der Domäne: <c>rechnung@vodafone.de</c>
    /// liefert <c>vodafone</c>. Die Endung fällt weg — nach ihr ist noch nie ein Ordner
    /// benannt worden.
    /// </remarks>
    private static IEnumerable<string> Woerter(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            yield break;
        }

        var rest = text;

        // Adressen zuerst und einzeln: Aus „rechnung@beispielstrom.example“ sollen
        // „rechnung“ und „beispielstrom“ werden — aber nicht „example“. Nach einer
        // Domaenenendung ist noch nie ein Ordner benannt worden, und als genauer Treffer
        // bekaeme sie den hoechsten Rang: Ein Ordner „Example“ saugte jede Mail an.
        foreach (Match adresse in Regex.Matches(
                     text, @"(?<ort>[\w.+-]+)@(?<raum>[\w-]+(?:\.[\w-]+)+)"))
        {
            rest = rest.Replace(adresse.Value, " ", StringComparison.Ordinal);

            var teile = adresse.Groups["raum"].Value.Split('.');

            foreach (var stueck in teile.Take(teile.Length - 1).Append(adresse.Groups["ort"].Value))
            {
                if (Brauchbar(Schlicht(stueck)) is { } wort)
                {
                    yield return wort;
                }
            }
        }

        foreach (var roh in Schlicht(rest).Split(
                     [' ', '.', ',', ';', ':', '-', '_', '/', '\\', '"', '\'',
                      '(', ')', '[', ']', '<', '>', '@', '!', '?', '|', '+', '*', '#', '&'],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            if (Brauchbar(roh) is { } wort)
            {
                yield return wort;
            }
        }
    }

    /// <summary>Ein Wort, wenn es taugt — sonst <c>null</c>.</summary>
    /// <remarks>
    /// Zu kurz trifft zu viel; Zahlen sind Rechnungsnummern und keine Ordnernamen. An einer
    /// Stelle, damit die Adresse nach derselben Regel gesiebt wird wie der uebrige Text —
    /// zwei Sieben nebeneinander laufen auseinander.
    /// </remarks>
    private static string? Brauchbar(string wort)
        => wort.Length >= 4 && !wort.All(char.IsAsciiDigit) && !Gesperrt.Contains(wort)
            ? wort
            : null;

    /// <summary>
    /// Kleingeschrieben und ohne Umlautpunkte.
    /// </summary>
    /// <remarks>
    /// Ein Ordner heißt „Gebäude“, der Betreff schreibt „Gebaeude“ — oder umgekehrt. Ohne
    /// das Einebnen wäre das für einen Vergleich zweierlei. Zerlegt und die Zeichen ohne
    /// eigene Breite weggelassen: Das macht aus „ä“ ein „a“ und aus „ß“ nichts, weshalb „ß“
    /// gesondert ersetzt wird.
    /// </remarks>
    private static string Schlicht(string text)
    {
        // Deutsche Umschrift zuerst, und erst danach zerlegen. Umgekehrt machte die
        // Zerlegung aus „ä“ ein nacktes „a“, und „Gebäude“ und „Gebaeude“ waeren fuer einen
        // Vergleich zweierlei — still, und ausgerechnet bei deutschen Ordnernamen.
        var umgeschrieben = text.ToLowerInvariant()
            .Replace("ä", "ae", StringComparison.Ordinal)
            .Replace("ö", "oe", StringComparison.Ordinal)
            .Replace("ü", "ue", StringComparison.Ordinal)
            .Replace("ß", "ss", StringComparison.Ordinal);

        // Danach die uebrigen Zeichen mit eigenem Haekchen: „é“ wird „e“.
        var zerlegt = umgeschrieben.Normalize(NormalizationForm.FormD);

        var bau = new StringBuilder(zerlegt.Length);
        foreach (var zeichen in zerlegt)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(zeichen) != UnicodeCategory.NonSpacingMark)
            {
                bau.Append(zeichen);
            }
        }

        return bau.ToString();
    }
}
