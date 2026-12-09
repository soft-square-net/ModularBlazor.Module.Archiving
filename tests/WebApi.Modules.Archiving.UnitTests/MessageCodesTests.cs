using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests;

/// <summary>The server's English refusals carry a code the screens translate (ar/en), with the numbers they mention.</summary>
public class MessageCodesTests
{
    [Fact]
    public void AKnownMessageGetsItsCode()
    {
        MessageCodes.Of(CentralMessages.NoAgreement)!.Code.ShouldBe("central.no-agreement");
        MessageCodes.Of(ConnectorMessages.NotReady)!.Code.ShouldBe("connector.not-ready");
        MessageCodes.Of(RetentionMessages.Held)!.Code.ShouldBe("retention.held");
    }

    [Fact]
    public void AJoinedListGetsTheCodeOfItsFirstKnownMessage()
    {
        var joined = "Something odd; " + CentralMessages.Denied + " " + ConnectorMessages.Denied;
        MessageCodes.Of(joined)!.Code.ShouldBe("central.denied");
    }

    [Fact]
    public void AMessageWithNumbersKeepsThemAsArguments()
    {
        var quota = MessageCodes.Of("The collection's quota is used up: 40 bytes left, the file is 500.")!;
        quota.Code.ShouldBe("deposit.quota-used");
        quota.Args.ShouldBe(["40", "500"]);

        var refused = MessageCodes.Of("Storage refused to make the collection's folder (403). Give the archive's service client storage.lifecycle.")!;
        refused.Code.ShouldBe("storage.refused");
        refused.Args.ShouldBe(["make the collection's folder", "403"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("An unknown thing happened.")]
    public void AnUnknownMessageHasNoCodeSoTheEnglishTextIsShown(string? text) => MessageCodes.Of(text).ShouldBeNull();

    [Fact]
    public void TheExplorerGetsArabicForTheRefusalsItShowsAndEnglishOtherwise()
    {
        MessageCodes.Localize(CentralMessages.NoAgreement, "ar-EG").ShouldContain("اتفاقية");
        MessageCodes.Localize(CentralMessages.NoAgreement, "en").ShouldBe(CentralMessages.NoAgreement);
        MessageCodes.Localize("Not open to this publication.", "ar").ShouldBe("Not open to this publication.");
    }

    [Fact]
    public void EveryCodeHasItsArabicTextInTheClientModule()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "Module.Archiving", "i18n", "ar.json"))) dir = Path.GetDirectoryName(dir);
        dir.ShouldNotBeNull();
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "src", "Module.Archiving", "i18n", "ar.json")));
        foreach (var code in MessageCodes.All)
            json.RootElement.TryGetProperty("msg." + code, out var text).ShouldBeTrue($"ar.json has no msg.{code}");
    }

    [Fact]
    public void ARecordThatKeepsAMessageExposesItsCode()
    {
        var outcome = new DepositOutcome("f", "a.jpg", 1, "Refused", CentralMessages.NoAgreement, null);
        outcome.MessageCode.ShouldBe("central.no-agreement");
        new DepositOutcome("f", "a.jpg", 1, "Sent", null, null).MessageCode.ShouldBeNull();
    }
}
