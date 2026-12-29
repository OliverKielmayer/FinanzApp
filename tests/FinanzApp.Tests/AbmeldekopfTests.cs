using FinanzApp.Mail;
using MimeKit;

namespace FinanzApp.Tests;

/// <summary>
/// Der Kopf, an dem sich Massenmail erkennen lässt.
/// </summary>
/// <remarks>
/// <para>Jede Mail ohne Anhang wurde ein Vorgang — gebaut, als das Postfach noch von Hand
/// abgerufen wurde, und falsch, seit der Zeitplan es täglich tut: Weihnachtsgrüsse,
/// Anmeldecodes und Gewinnspiele stehen seither in derselben Liste wie eine
/// Kündigungsfrist.</para>
/// <para><b>Warum der Kopf und kein Wortfilter.</b> Eine Liste verdächtiger Wörter träfe
/// irgendwann die Beitragsrechnung, die eine Gutschrift ankündigt. Der Kopf steht nur dort,
/// wo ein Verteiler dahinter liegt.</para>
/// </remarks>
public sealed class AbmeldekopfTests
{
    /// <summary>Baut eine Nachricht mit genau den Köpfen, um die es geht.</summary>
    private static MimeMessage Nachricht(string? liste = null, string? post = null)
    {
        var m = new MimeMessage();
        m.From.Add(new MailboxAddress("Musterfunk GmbH", "post@musterfunk.example"));
        m.To.Add(new MailboxAddress("Max Mustermann", "max@example.org"));
        m.Subject = "Unser Rundbrief";
        m.Body = new TextPart("plain") { Text = "Guten Tag." };

        if (liste is not null) { m.Headers.Add("List-Unsubscribe", liste); }
        if (post is not null) { m.Headers.Add("List-Unsubscribe-Post", post); }

        return m;
    }

    /// <summary>Der Mindestfang: Ohne den Kopf ist es keine Massenmail.</summary>
    /// <remarks>
    /// Ohne diese Prüfung bliebe unbemerkt, wenn der Leser irgendwann für jede Nachricht
    /// einen Weg zurückgäbe — dann entstünde nie wieder ein Vorgang aus einer Mail, und
    /// alle anderen Prüfungen hier blieben trotzdem grün.
    /// </remarks>
    [Fact]
    public void Ohne_Kopf_ist_es_kein_Verteiler()
        => Assert.Null(NewsletterKopf.Lesen(Nachricht()));

    /// <summary>Die übliche Form: beide Wege, in spitzen Klammern, durch Komma getrennt.</summary>
    [Fact]
    public void Beide_Wege_werden_gelesen()
    {
        var weg = NewsletterKopf.Lesen(Nachricht(
            "<mailto:raus@musterfunk.example>, <https://musterfunk.example/raus?k=7>"));

        Assert.NotNull(weg);
        Assert.Equal("https://musterfunk.example/raus?k=7", weg.Url);
        Assert.Equal("mailto:raus@musterfunk.example", weg.Mailto);
        Assert.True(weg.Gangbar);
    }

    /// <summary>Die Reihenfolge im Kopf ist frei — RFC 2369 schreibt keine vor.</summary>
    [Fact]
    public void Die_Reihenfolge_im_Kopf_ist_gleichgueltig()
    {
        var weg = NewsletterKopf.Lesen(Nachricht(
            "<https://musterfunk.example/raus>, <mailto:raus@musterfunk.example>"));

        Assert.NotNull(weg);
        Assert.Equal("https://musterfunk.example/raus", weg.Url);
        Assert.Equal("mailto:raus@musterfunk.example", weg.Mailto);
    }

    /// <summary>Nur eine Mailadresse ist auch ein Weg — nur kein Einklick.</summary>
    [Fact]
    public void Eine_Mailadresse_allein_genuegt()
    {
        var weg = NewsletterKopf.Lesen(Nachricht("<mailto:raus@musterfunk.example>"));

        Assert.NotNull(weg);
        Assert.True(weg.Gangbar);
        Assert.Null(weg.Url);
        Assert.False(weg.OneClick);
    }

    /// <summary>Mit dem zweiten Kopf genügt ein Druck (RFC 8058).</summary>
    [Fact]
    public void Der_zweite_Kopf_macht_den_Einklick()
    {
        var weg = NewsletterKopf.Lesen(
            Nachricht("<https://musterfunk.example/raus>", "List-Unsubscribe=One-Click"));

        Assert.NotNull(weg);
        Assert.True(weg.OneClick);
    }

    /// <summary>
    /// Ohne den zweiten Kopf ist es kein Einklick, auch wenn eine Adresse dasteht.
    /// </summary>
    /// <remarks>
    /// Das ist der Unterschied zwischen einem Knopf, der abmeldet, und einem, der eine Seite
    /// im Browser verlangt. Verwechselt man beides, meldet die App „abgeschickt“, während
    /// beim Verteiler nichts angekommen ist.
    /// </remarks>
    [Fact]
    public void Ohne_den_zweiten_Kopf_kein_Einklick()
    {
        var weg = NewsletterKopf.Lesen(Nachricht("<https://musterfunk.example/raus>"));

        Assert.NotNull(weg);
        Assert.False(weg.OneClick);
    }

    /// <summary>
    /// Der Einklick braucht eine Netzadresse — eine Mailadresse allein trägt ihn nicht.
    /// </summary>
    /// <remarks>
    /// RFC 8058 lässt den POST auf die URL gehen. Stünde hier nur ein <c>mailto:</c> und
    /// die App meldete „ein Druck genügt“, wäre das eine Zusage, die kein Knopf einlöst.
    /// </remarks>
    [Fact]
    public void Einklick_ohne_Netzadresse_zaehlt_nicht()
    {
        var weg = NewsletterKopf.Lesen(
            Nachricht("<mailto:raus@musterfunk.example>", "List-Unsubscribe=One-Click"));

        Assert.NotNull(weg);
        Assert.False(weg.OneClick);
    }

    /// <summary>Ein Protokoll, das niemand gehen kann, ist kein Weg.</summary>
    /// <remarks>
    /// Stünde es trotzdem in der Zeile, hinge daran ein Knopf, der sicher nichts tut.
    /// </remarks>
    [Fact]
    public void Ein_fremdes_Protokoll_ist_kein_Weg()
        => Assert.Null(NewsletterKopf.Lesen(Nachricht("<ftp://musterfunk.example/raus>")));

    /// <summary>Ein leerer Kopf ist wie keiner.</summary>
    [Fact]
    public void Ein_leerer_Kopf_zaehlt_nicht()
        => Assert.Null(NewsletterKopf.Lesen(Nachricht("   ")));

    /// <summary>Eine offene Klammer bricht nicht ab, sie endet nur.</summary>
    /// <remarks>
    /// Fremde Server schreiben Fehlerhaftes. Eine Ausnahme hier hielte den ganzen Abruf an,
    /// und die Mail bliebe mit ihr liegen.
    /// </remarks>
    [Fact]
    public void Eine_offene_Klammer_wirft_nicht()
    {
        var weg = NewsletterKopf.Lesen(Nachricht(
            "<https://musterfunk.example/raus>, <mailto:kaputt"));

        Assert.NotNull(weg);
        Assert.Equal("https://musterfunk.example/raus", weg.Url);
        Assert.Null(weg.Mailto);
    }
}
