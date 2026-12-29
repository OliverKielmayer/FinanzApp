using FinanzApp.Client.Pages;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Was an einem erteilten Auftrag steht, bevor jemand die Zeile liest.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 29.12.2026 bekam das Konto eine Liste seiner erteilten
/// Aufträge — bis dahin stand ein Auftrag nach dem Absenden nirgends mehr. Am Schirm zeigte
/// sich sofort, dass die Bankmeldung alles erdrückte: vier Zeilen Fehlercode über einer Zeile
/// Inhalt, dreiundsechzig Prozent der Listenhöhe, und dreimal derselbe Text.</para>
/// <para><b>Was hier bewacht wird.</b> Dass gekürzt wird, dass an der Grenze einer
/// Teilmeldung gekürzt wird und nicht mitten im Wort, dass dabeisteht wie viel fehlt — und
/// dass der Zustand „Antwort blieb aus“ sagt, was zu tun ist. Er ist der einzige, bei dem ein
/// Mensch im Kontoauszug nachsehen muss; „unbekannt“ klänge nach einer Kleinigkeit.</para>
/// </remarks>
public sealed class AuftragszeileTests
{
    /// <summary>Eine Meldung, wie eine Bank sie schickt: mehrere Codes, mit „; “ verkettet.</summary>
    private const string Verkettet =
        "1000 Erste Meldung mit einigem Text, damit sie nicht zu kurz ist.; "
        + "2000 Zweite Meldung, ebenfalls mit Text und etwas laenger als die erste.; "
        + "3000 Dritte Meldung mit dem eigentlichen Grund.; "
        + "4000 Vierte Meldung, die meist nichts Neues sagt.";

    [Fact]
    public void Eine_kurze_Meldung_bleibt_ganz_stehen()
    {
        const string kurz = "5000 Einzelne Meldung ohne Trennzeichen.";

        Assert.Equal(kurz, Accounts.Gekuerzt(kurz));
    }

    [Fact]
    public void Eine_lange_Meldung_wird_gekuerzt()
    {
        var gekuerzt = Accounts.Gekuerzt(Verkettet);

        Assert.True(gekuerzt.Length < Verkettet.Length);
    }

    /// <summary>
    /// <b>Gekürzt wird an der Grenze einer Teilmeldung.</b>
    /// </summary>
    /// <remarks>
    /// Ein Schnitt nach N Zeichen trennt mitten im Wort und lässt einen halben Satz stehen,
    /// der etwas anderes behaupten kann als der ganze. Erkennbar daran, dass jede gezeigte
    /// Teilmeldung mit einem Punkt endet — so hat die Vorlage sie gebaut.
    /// </remarks>
    [Fact]
    public void Gekuerzt_wird_an_der_Grenze_und_nicht_im_Wort()
    {
        var gekuerzt = Accounts.Gekuerzt(Verkettet);
        var vorDemRest = gekuerzt.Split(" · ")[0];

        foreach (var teil in vorDemRest.Split("; "))
        {
            Assert.EndsWith(".", teil.Trim(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// <b>Es steht dabei, wie viel fehlt.</b>
    /// </summary>
    /// <remarks>
    /// Drei Punkte allein sagten nur, dass abgeschnitten wurde. Die Zahl sagt, wie viel noch
    /// kommt — und damit, ob sich das Nachsehen lohnt.
    /// </remarks>
    [Fact]
    public void Die_Zahl_der_weggelassenen_Meldungen_steht_dabei()
    {
        var gekuerzt = Accounts.Gekuerzt(Verkettet);

        var gezeigt = gekuerzt.Split(" · ")[0].Split("; ").Length;
        var fehlend = 4 - gezeigt;

        Assert.EndsWith($" · {fehlend} weitere", gekuerzt, StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>Eine einzelne lange Meldung bleibt stehen.</b>
    /// </summary>
    /// <remarks>
    /// <para>Sie ist dann der einzige Grund, der dasteht. Eine Zeile ganz ohne Grund wäre
    /// schlechter als eine zu lange — und „· 1 weitere“ an einer Meldung, die man ganz zeigen
    /// könnte, wäre eine Lücke, die es nicht gibt.</para>
    /// <para><b>Was diese Prüfung <em>nicht</em> leistet:</b> Die Bedingung
    /// <c>teile.Length &lt;= 1</c> fängt sie nicht. Gemessen am 29.12.2026 — nimmt man sie
    /// weg, bleibt die Prüfung grün, und zu Recht: Eine einzelne Meldung läuft auch durch den
    /// langen Weg unverändert hindurch. Die Bedingung spart Schritte, sie sichert nichts.</para>
    /// </remarks>
    [Fact]
    public void Eine_einzelne_lange_Meldung_wird_nicht_zerschnitten()
    {
        var lang = new string('x', Accounts.BankwortLimit + 50);

        Assert.Equal(lang, Accounts.Gekuerzt(lang));
    }

    /// <summary>
    /// <b>Passen alle Teilmeldungen, wird nichts angehängt.</b>
    /// </summary>
    [Fact]
    public void Was_ganz_passt_traegt_keinen_Zusatz()
    {
        const string zwei = "1000 Erste.; 2000 Zweite.";

        Assert.Equal(zwei, Accounts.Gekuerzt(zwei));
    }

    /// <summary>
    /// <b>Der Zustand ohne Antwort sagt, was zu tun ist.</b>
    /// </summary>
    /// <remarks>
    /// Er ist der einzige, bei dem die Anwendung nicht weiß, ob das Geld unterwegs ist.
    /// Nachsehen muss ein Mensch, im Kontoauszug — und das muss an der Zeile stehen, nicht
    /// in einer Dokumentation.
    /// </remarks>
    [Fact]
    public void Eine_ausgebliebene_Antwort_sagt_wo_nachzusehen_ist()
    {
        var wort = Accounts.AuftragsZustand(TransferState.Unknown);

        Assert.Contains("Kontoauszug", wort, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unbekannt", wort, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(TransferState.Prepared)]
    [InlineData(TransferState.Accepted)]
    [InlineData(TransferState.Rejected)]
    [InlineData(TransferState.Unknown)]
    public void Jeder_Zustand_hat_ein_deutsches_Wort(TransferState zustand)
    {
        var wort = Accounts.AuftragsZustand(zustand);

        Assert.False(string.IsNullOrWhiteSpace(wort));
        Assert.NotEqual(zustand.ToString(), wort);
    }
}
