using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Central;

/// <summary>The Central archive's rules: licence defaults, quota, deposit shape, who sees what, term mapping.</summary>
public sealed class CentralRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static ArchiveAsset.Manifest Manifest(string? licence = "Own", long size = 10, string hash = Hash) =>
        new("photo.jpg", "image/jpeg", size, hash, licence, "Credit", [new("ar", "عنوان", "وصف"), new("en", "Title", null)], ["k"], ["t"], ["/ar/p"],
            "ar", "org/news", "press-1", "publish");

    private static Collection NewCollection(string tenant = "acme", long? quota = 100, ArchiveVisibility visibility = ArchiveVisibility.Organization) =>
        Collection.Open(tenant, "Acme", visibility, quota, Now);

    private static ArchiveAsset Asset(Collection c, ArchiveVisibility visibility, bool originalsOpen = true, string[]? allowed = null, bool stored = true)
    {
        var asset = ArchiveAsset.Deposit(c, "f1", 1, Manifest(), visibility, allowed, originalsOpen, "u1", Now);
        if (stored) asset.Stored(Guid.NewGuid(), Now);
        return asset;
    }

    [Theory]
    [InlineData("Own", ArchiveVisibility.Organization, true)]
    [InlineData("CcBy", ArchiveVisibility.Organization, true)]
    [InlineData("PublicDomain", ArchiveVisibility.Organization, true)]
    [InlineData("Agency", ArchiveVisibility.Organization, false)]
    [InlineData("Purchased", ArchiveVisibility.Owner, false)]
    [InlineData(null, ArchiveVisibility.Owner, false)]
    public void Licence_defaults(string? licence, ArchiveVisibility visibility, bool originals)
    {
        LicenceDefaults.For(licence).ShouldBe((visibility, originals));
    }

    [Fact]
    public void Narrower_takes_the_smaller_visibility()
    {
        LicenceDefaults.Narrower(ArchiveVisibility.Organization, ArchiveVisibility.Publications).ShouldBe(ArchiveVisibility.Publications);
        LicenceDefaults.Narrower(ArchiveVisibility.Owner, ArchiveVisibility.Organization).ShouldBe(ArchiveVisibility.Owner);
    }

    [Fact]
    public void Quota_is_reserved_and_released()
    {
        var c = NewCollection(quota: 100);
        c.Reserve(60, Now).ShouldBeTrue();
        c.Reserve(60, Now).ShouldBeFalse();
        c.UsedBytes.ShouldBe(60);
        c.Remaining.ShouldBe(40);
        c.Reserve(40, Now).ShouldBeTrue();
        c.Release(40, Now);
        c.UsedBytes.ShouldBe(60);
        c.Assets.ShouldBe(1);
    }

    [Fact]
    public void No_quota_means_no_limit()
    {
        var c = NewCollection(quota: null);
        c.Reserve(long.MaxValue / 2, Now).ShouldBeTrue();
        c.Remaining.ShouldBeNull();
    }

    [Fact]
    public void Frozen_collection_takes_no_deposit_until_the_agreement_is_back()
    {
        var c = NewCollection();
        c.Freeze(Now);
        Should.Throw<DomainException>(() => c.Reserve(1, Now));
        c.Agree(ArchiveVisibility.Organization, 100, Now);
        c.Reserve(1, Now).ShouldBeTrue();
    }

    [Fact]
    public void Deposit_validates_the_manifest()
    {
        var c = NewCollection();
        Should.Throw<DomainException>(() => ArchiveAsset.Deposit(c, "f", 1, Manifest(hash: "xyz"), ArchiveVisibility.Owner, null, false, "u", Now));
        Should.Throw<DomainException>(() => ArchiveAsset.Deposit(c, "f", 0, Manifest(), ArchiveVisibility.Owner, null, false, "u", Now));
        Should.Throw<DomainException>(() => ArchiveAsset.Deposit(c, "", 1, Manifest(), ArchiveVisibility.Owner, null, false, "u", Now));
    }

    [Fact]
    public void Deposit_keeps_texts_per_language_and_owner_only_never_opens_originals()
    {
        var c = NewCollection();
        var asset = ArchiveAsset.Deposit(c, "f1", 1, Manifest(), ArchiveVisibility.Owner, null, true, "u1", Now);
        asset.Titles()["ar"].ShouldBe("عنوان");
        asset.Titles()["en"].ShouldBe("Title");
        asset.OriginalsOpen.ShouldBeFalse();
        asset.State.ShouldBe(AssetState.Importing);
        asset.SearchKey.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void Owner_sees_its_own_files_in_every_state_but_only_with_a_read_link()
    {
        var c = NewCollection();
        var importing = Asset(c, ArchiveVisibility.Owner, stored: false);
        AssetAccess.CanSee(importing, "acme", hasReadLink: true).ShouldBeTrue();
        AssetAccess.CanSee(importing, "acme", hasReadLink: false).ShouldBeFalse();
    }

    [Fact]
    public void Others_see_organization_wide_stored_files_only()
    {
        var c = NewCollection();
        AssetAccess.CanSee(Asset(c, ArchiveVisibility.Organization), "other", true).ShouldBeTrue();
        AssetAccess.CanSee(Asset(c, ArchiveVisibility.Organization, stored: false), "other", true).ShouldBeFalse();
        AssetAccess.CanSee(Asset(c, ArchiveVisibility.Owner), "other", true).ShouldBeFalse();
        var withdrawn = Asset(c, ArchiveVisibility.Organization);
        withdrawn.Withdraw("takedown", Now);
        AssetAccess.CanSee(withdrawn, "other", true).ShouldBeFalse();
        AssetAccess.CanSee(withdrawn, "acme", true).ShouldBeTrue();
    }

    [Fact]
    public void Publications_visibility_names_the_tenants()
    {
        var c = NewCollection();
        var asset = Asset(c, ArchiveVisibility.Publications, allowed: ["friend"]);
        AssetAccess.CanSee(asset, "friend", true).ShouldBeTrue();
        AssetAccess.CanSee(asset, "stranger", true).ShouldBeFalse();
    }

    [Fact]
    public void Originals_need_open_originals_for_others()
    {
        var c = NewCollection();
        AssetAccess.CanDownload(Asset(c, ArchiveVisibility.Organization, originalsOpen: true), "other", true).ShouldBeTrue();
        AssetAccess.CanDownload(Asset(c, ArchiveVisibility.Organization, originalsOpen: false), "other", true).ShouldBeFalse();
        AssetAccess.CanDownload(Asset(c, ArchiveVisibility.Organization, originalsOpen: false), "acme", true).ShouldBeTrue();
    }

    [Fact]
    public void Visibility_can_be_narrowed_not_widened()
    {
        var c = NewCollection();
        var asset = Asset(c, ArchiveVisibility.Publications, allowed: ["a", "b"]);
        Should.Throw<DomainException>(() => asset.Narrow(ArchiveVisibility.Organization, null, Now));
        asset.Narrow(ArchiveVisibility.Owner, null, Now);
        asset.Visibility.ShouldBe(ArchiveVisibility.Owner);
    }

    [Fact]
    public void Failed_import_does_not_override_a_stored_file()
    {
        var asset = Asset(NewCollection(), ArchiveVisibility.Organization);
        asset.Failed("late", Now);
        asset.State.ShouldBe(AssetState.Stored);
    }

    [Fact]
    public void Failed_deposit_can_be_retried()
    {
        var asset = Asset(NewCollection(), ArchiveVisibility.Organization, stored: false);
        asset.Failed("boom", Now);
        asset.State.ShouldBe(AssetState.Failed);
        asset.Retry(Now);
        asset.State.ShouldBe(AssetState.Importing);
    }

    [Fact]
    public void Term_mapping_learns_same_as_and_needs_curation_when_new()
    {
        var m = TermMapping.Create(new(MappingKinds.Keyword, "القاهرة", "ar", ["https://www.wikidata.org/wiki/Q85/"]), "acme", Now);
        m.NeedsCuration.ShouldBeTrue();
        m.ArchiveKey.ShouldStartWith("k-");
        m.SameAsList.Count.ShouldBe(1);
        m.Learn(["https://www.wikidata.org/wiki/Q85"], "acme").ShouldBeFalse(); // same URL once normalized
        m.Learn(["https://en.wikipedia.org/wiki/Cairo"], "acme").ShouldBeTrue();
        m.SameAsList.Count.ShouldBe(2);
        TermMapping.NameKeyOf("القاهرة").ShouldBe(m.NameKey);
    }
}
