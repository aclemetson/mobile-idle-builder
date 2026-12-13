using System;
using System.Collections.Generic;
using MobileIdleBuilder;
using MobileIdleBuilder.PveModule;
using Xunit;

// Redeem codes (#569): the shared rules as the server runs them, and the stored shapes round-tripping through
// PveStore's JSON. The client side of the same rules is tested in Unity (Assets/Scripts/Tests/RedeemCodeTests.cs).
public class RedeemCodesTests
{
    static readonly DateTime Now = new DateTime(2027, 1, 20, 12, 0, 0, DateTimeKind.Utc);

    static RedeemCodeDef Code(int maxUses = 0, long crystals = 50) =>
        new RedeemCodeDef { id = "DISCORD2026", rewardCrystals = crystals, maxUses = maxUses };

    [Fact]
    public void Take_OncePerAccount_EvenFromASecondDevice()
    {
        var def = Code();
        Assert.Equal(RedeemResult.Ok, RedeemCodeRules.Take(def, "playerA", Now));
        // The same account on another device is the same UGS player id.
        Assert.Equal(RedeemResult.AlreadyUsed, RedeemCodeRules.Take(def, "playerA", Now));
        Assert.Equal(1, def.uses);
        Assert.Equal(RedeemResult.Ok, RedeemCodeRules.Take(def, "playerB", Now));
        Assert.Equal(2, def.uses);
    }

    [Fact]
    public void Take_SingleUseCode_GoesToTheFirstAccountOnly()
    {
        var def = Code(maxUses: 1);
        Assert.Equal(RedeemResult.Ok, RedeemCodeRules.Take(def, "a", Now));
        Assert.Equal(RedeemResult.UsedUp, RedeemCodeRules.Take(def, "b", Now));
        Assert.Equal(new List<string> { "a" }, def.redeemedBy);
        // The holder asking again is told it already has it, not that it's used up.
        Assert.Equal(RedeemResult.AlreadyUsed, RedeemCodeRules.Take(def, "a", Now));
    }

    [Fact]
    public void Check_DatesDisabledAndRewards()
    {
        var def = Code();
        def.startsUtc = PveRules.Iso(Now.AddHours(1));
        Assert.Equal(RedeemResult.Expired, RedeemCodeRules.Check(def, Now));
        def.startsUtc = PveRules.Iso(Now.AddHours(-1));
        def.expiresUtc = PveRules.Iso(Now);
        Assert.Equal(RedeemResult.Expired, RedeemCodeRules.Check(def, Now));
        def.expiresUtc = PveRules.Iso(Now.AddSeconds(1));
        Assert.Equal(RedeemResult.Ok, RedeemCodeRules.Check(def, Now));
        def.disabled = true;
        Assert.Equal(RedeemResult.Expired, RedeemCodeRules.Check(def, Now));

        Assert.Equal(RedeemResult.Invalid, RedeemCodeRules.Check(null, Now));
        Assert.Equal(RedeemResult.Invalid, RedeemCodeRules.Check(Code(crystals: 0), Now));   // grants nothing
        var typo = Code();
        typo.cosmetics.Add("color_golld");
        Assert.Equal(RedeemResult.Invalid, RedeemCodeRules.Check(typo, Now));
        var cosmeticOnly = Code(crystals: 0);
        cosmeticOnly.cosmetics.Add("title_idle_physicist");
        Assert.Equal(RedeemResult.Ok, RedeemCodeRules.Check(cosmeticOnly, Now));
    }

    [Fact]
    public void Normalize_And_WellFormed()
    {
        Assert.Equal("DISCORD2026", RedeemCodeRules.Normalize(" discord-2026 "));
        Assert.Equal("AB12CD", RedeemCodeRules.Normalize("ab 12_cd"));
        Assert.True(RedeemCodeRules.IsWellFormed("DISCORD2026"));
        Assert.False(RedeemCodeRules.IsWellFormed("ABC"));
        Assert.False(RedeemCodeRules.IsWellFormed(new string('A', 25)));
        Assert.False(RedeemCodeRules.IsWellFormed("ÄBCD"));
        Assert.False(RedeemCodeRules.IsWellFormed("AB/CD"));   // also keeps Cloud Save keys safe
    }

    [Fact]
    public void RateLimit_CountsOnlyWrongCodes_InTheLastHour()
    {
        var h = new RedeemHistory();
        for (int i = 0; i < RedeemCodeRules.MaxFailures - 1; i++) RedeemCodeRules.AddFailure(h, Now.AddMinutes(-30));
        Assert.False(RedeemCodeRules.IsRateLimited(h, Now));
        RedeemCodeRules.AddFailure(h, Now);
        Assert.True(RedeemCodeRules.IsRateLimited(h, Now));
        Assert.False(RedeemCodeRules.IsRateLimited(h, Now.AddMinutes(31)), "old failures age out");
        RedeemCodeRules.AddFailure(h, Now.AddHours(2));
        Assert.Single(h.failuresUtc);   // pruned on write

        Assert.True(RedeemCodeRules.CountsAsFailure(RedeemResult.Invalid));
        Assert.False(RedeemCodeRules.CountsAsFailure(RedeemResult.Expired));
        Assert.False(RedeemCodeRules.CountsAsFailure(RedeemResult.UsedUp));
    }

    [Fact]
    public void History_KeepsOneRecordPerCode()
    {
        var h = new RedeemHistory();
        Assert.True(RedeemCodeRules.AddRecord(h, RedeemCodeRules.RecordFor(Code(), Now, serverPays: true)));
        Assert.False(RedeemCodeRules.AddRecord(h, RedeemCodeRules.RecordFor(Code(), Now, serverPays: false)));
        var r = RedeemCodeRules.Find(h, "DISCORD2026");
        Assert.True(r.serverPays);
        Assert.Equal(50, r.crystals);
    }

    [Fact]
    public void Forget_RemovesTheId_ButKeepsTheUseCounted()
    {
        var def = Code(maxUses: 1);
        RedeemCodeRules.Take(def, "gone", Now);
        Assert.True(RedeemCodeRules.Forget(def, "gone"));
        Assert.Empty(def.redeemedBy);
        Assert.Equal(1, def.uses);
        Assert.Equal(RedeemResult.UsedUp, RedeemCodeRules.Take(def, "other", Now));
        Assert.False(RedeemCodeRules.Forget(def, "gone"));
        Assert.False(RedeemCodeRules.Forget(null, "gone"));
    }

    [Fact]
    public void Campaign_RewardOncePerAccount_AcrossItsCodes()
    {
        var c = new RedeemCampaign { id = "join", rewardCrystals = 50 };
        Assert.Equal(RedeemResult.Ok, RedeemCodeRules.TakeCampaign(c, "player"));
        // The same game account with a code from a second Discord account.
        Assert.Equal(RedeemResult.RewardClaimed, RedeemCodeRules.TakeCampaign(c, "player"));
        Assert.Equal(RedeemResult.Ok, RedeemCodeRules.TakeCampaign(c, "other"));
        // Code refused after the campaign step: the slot is given back.
        Assert.True(RedeemCodeRules.ForgetCampaign(c, "other"));
        Assert.Equal(new List<string> { "player" }, c.redeemedBy);
        Assert.Equal(RedeemResult.Ok, RedeemCodeRules.TakeCampaign(null, "player"));   // no campaign key: the code decides
        Assert.False(RedeemCodeRules.ForgetCampaign(null, "player"));
    }

    [Fact]
    public void Campaign_RoundTripsEveryField_TheWorkerWrites()
    {
        // The server writes the whole key back after adding a redeemer: nothing the Worker stored may be lost.
        string worker = "{\"id\":\"join\",\"label\":\"Discord join\",\"rewardCrystals\":50,\"cosmetics\":[\"color_gold\"],"
                      + "\"roleId\":\"123\",\"claimEndsUtc\":\"2027-03-01T00:00:00.0000000Z\",\"codeExpiresUtc\":\"\",\"maxClaims\":500,"
                      + "\"disabled\":false,\"note\":\"n\",\"createdBy\":\"dev\",\"createdUtc\":\"2026-12-06T00:00:00.0000000Z\","
                      + "\"claims\":{\"111\":\"JOINABC\",\"222\":\"JOINDEF\"},\"redeemedBy\":[]}";
        var c = PveStore.Deserialize<RedeemCampaign>(worker);
        RedeemCodeRules.TakeCampaign(c, "p1");
        var back = PveStore.Deserialize<RedeemCampaign>(PveStore.Serialize(c));
        Assert.Equal("JOINDEF", back.claims["222"]);
        Assert.Equal(2, back.claims.Count);
        Assert.Equal("123", back.roleId);
        Assert.Equal(500, back.maxClaims);
        Assert.Equal("dev", back.createdBy);
        Assert.Equal(new List<string> { "p1" }, back.redeemedBy);

        var def = PveStore.Deserialize<RedeemCodeDef>(PveStore.Serialize(new RedeemCodeDef { id = "JOINABC", campaign = "join" }));
        Assert.Equal("join", def.campaign);
        Assert.Equal("join", RedeemCodeRules.RecordFor(def, Now, false).campaign);
    }

    [Fact]
    public void AccountProviders_GoogleAndAppleOnly()
    {
        Assert.True(RedeemCodeRules.IsAccountProvider(new[] { "google.com" }));
        Assert.True(RedeemCodeRules.IsAccountProvider(new[] { "Apple.com" }));
        Assert.False(RedeemCodeRules.IsAccountProvider(new string[0]));
        Assert.False(RedeemCodeRules.IsAccountProvider(new[] { "facebook.com" }));
        Assert.False(RedeemCodeRules.IsAccountProvider(null));
    }

    [Fact]
    public void LedgerOrderKey_PaysACodeOnce()
    {
        var l = new CrystalLedger();
        Assert.True(CrystalRules.RecordOrder(l, RedeemCodeRules.OrderKey("DISCORD2026")));
        Assert.False(CrystalRules.RecordOrder(l, RedeemCodeRules.OrderKey("DISCORD2026")));
    }

    [Fact]
    public void StoredShapes_RoundTrip()
    {
        var def = Code(maxUses: 100);
        def.cosmetics.Add("color_gold");
        RedeemCodeRules.Take(def, "p1", Now);
        var back = PveStore.Deserialize<RedeemCodeDef>(PveStore.Serialize(def));
        Assert.Equal(new List<string> { "p1" }, back.redeemedBy);
        Assert.Equal(1, back.uses);
        Assert.Equal("color_gold", back.cosmetics[0]);

        var resp = PveStore.Deserialize<RedeemCodeResponse>(PveStore.Serialize(new RedeemCodeResponse
        {
            result = RedeemResult.Ok, codeId = "X", rewardCrystals = 5, serverPaidCrystals = true,
        }));
        Assert.Equal(RedeemResult.Ok, resp.result);
        Assert.True(resp.serverPaidCrystals);
    }
}
