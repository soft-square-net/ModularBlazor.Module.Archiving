using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.Web.Lookups;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Lookups;

/// <summary>
/// What Archiving declares in its lookups (<c>archiving.records</c>, <c>archiving.snapshots</c>), that their expressions
/// read the right fields, and that they translate to SQL on a real (SQLite) database. The host's engine (search, paging,
/// keys, the permission check) is the platform's and is tested there.
/// </summary>
public sealed class ArchivingLookupsRegister : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Start = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private readonly Recorder _lookups = new();
    private readonly ArchivingDatabase _db = new();

    public ArchivingLookupsRegister() => new ArchivingLookups().Register(_lookups);

    public void Dispose() => _db.Dispose();

    private Definition Named(string name) => _lookups.Definitions.Single(d => d.Name == name);

    private static ArchiveRecord Record(int postId, string title, int version = 1)
    {
        var record = ArchiveRecord.Start(postId, $"p-{postId}", Start);
        record.Published(new ArchiveRecord.Live(postId, $"p-{postId}", version, title, "post.news", "press-1", "press-1-1", ["press-1-1"],
            "/org/news", $"/news/p-{postId}", ["ar"], Start, Start.AddMinutes(version)), Start.AddMinutes(postId));
        return record;
    }

    private static ArchiveRecord TakenDown(int postId, string title)
    {
        var record = Record(postId, title);
        record.Removed(new ArchiveRecord.Removal(postId, $"p-{postId}", 2, Takedown: true, "post.news", "press-1", "press-1-1", ["press-1-1"],
            "/org/news", null, ["ar"], Start.AddHours(1)), Start.AddHours(1));
        return record;
    }

    [Fact]
    public void DeclaresTheRecordsAndTheirSnapshots() =>
        _lookups.Definitions.Select(d => d.Name).ShouldBe([ArchivingLookups.Records, ArchivingLookups.Snapshots]);

    [Fact]
    public void EveryLookupNeedsTheModulesReadPermission()
    {
        // The archive keeps posts taken down for a legal reason: not for any signed-in user.
        _lookups.Definitions.ShouldAllBe(d => d.Permission == ArchivingPermissions.View);
        ArchivingPermissions.All.Select(p => p.Name).ShouldContain(ArchivingPermissions.View);
    }

    [Fact]
    public void RecordsAreSearchedOnEveryLanguagesHeadlineAndFilteredByOtherModulesLists()
    {
        var records = Named(ArchivingLookups.Records);
        records.Entity.ShouldBe(typeof(ArchiveRecord));
        records.SearchOn.ShouldBe(["Title", "Texts", "PublicId", "Permalink"]);
        records.Filters.ShouldBe([
            ("State", null), ("PostKind", "dynamicfields.post-kinds"), ("PressId", "content.presses"),
            ("PrimaryCategoryId", "content.categories"), ("LastPublishedAt", null)]);
        records.Columns.ShouldBe(["PostId", "PublicId", "State", "PrimaryCategoryId", "Permalink", "LastPublishedAt", "Snapshots"]);
        records.Parent.ShouldBeNull();
        records.Where.ShouldBeNull();
        records.OrderDescending.ShouldBeTrue();
        records.Label.ShouldBe("Archived posts");
    }

    [Fact]
    public void ARecordNoLongerLiveIsMarkedInEnglishAndArabic()
    {
        var records = Named(ArchivingLookups.Records);
        var live = Record(1, "افتتاح المدرسة");
        var gone = TakenDown(2, "مباراة القمة");

        records.Key!.Compile().DynamicInvoke(live).ShouldBe(live.Id);
        records.Text!.Compile().DynamicInvoke(live).ShouldBe("افتتاح المدرسة");
        records.Text!.Compile().DynamicInvoke(gone).ShouldBe("مباراة القمة" + ArchivingLookups.TakenDownEn);
        records.Cultures.Keys.ShouldBe(["ar"]);
        records.Cultures["ar"].Compile().DynamicInvoke(gone).ShouldBe("مباراة القمة (محذوف من النشر)");
        records.Cultures["ar"].Compile().DynamicInvoke(live).ShouldBe("افتتاح المدرسة");
    }

    [Fact]
    public void SnapshotsCascadeUnderARecord()
    {
        var snapshots = Named(ArchivingLookups.Snapshots);
        snapshots.Entity.ShouldBe(typeof(ArchiveSnapshot));
        snapshots.Parent.ShouldBe("RecordId");
        snapshots.SearchOn.ShouldBe(["Title", "Kind"]);
        snapshots.Filters.ShouldBe([("RecordId", "archiving.records"), ("Kind", null), ("At", null)]);
        // The user who made the change (By), the event and the body are never sent.
        snapshots.Columns.ShouldBe(["RecordId", "Number", "Kind", "At", "PostVersion", "BodyStatus"]);
        snapshots.OrderDescending.ShouldBeTrue();
        snapshots.Cultures.ShouldBeEmpty();
    }

    [Fact]
    public void FieldNamesArePropertiesOfTheEntity()
    {
        // The host checks these when the module is installed; a typo here fails the install, so check it in CI too.
        foreach (var d in _lookups.Definitions)
            foreach (var name in d.SearchOn.Concat(d.Columns).Concat(d.Filters.Select(f => f.Property)).Concat(d.Parent is null ? [] : [d.Parent]))
                d.Entity.GetProperty(name).ShouldNotBeNull($"{d.Name}: {name}");
    }

    [Fact]
    public async Task RecordTextsAndOrderRunInSql()
    {
        await using (var context = _db.For("acme"))
        {
            context.Records.Add(Record(1, "افتتاح المدرسة"));
            context.Records.Add(TakenDown(2, "مباراة القمة"));
            await context.SaveChangesAsync(Ct);
        }

        var records = Named(ArchivingLookups.Records);
        await using var read = _db.For("acme");
        var ordered = Apply(read.Records.AsNoTracking(), records.Order!, records.OrderDescending);
        var texts = await ordered.Select((Expression<Func<ArchiveRecord, string>>)records.Cultures["ar"]).ToListAsync(Ct);

        // The takedown changed last, so it comes first.
        texts.ShouldBe(["مباراة القمة (محذوف من النشر)", "افتتاح المدرسة"]);
        (await read.Records.AsNoTracking().Select((Expression<Func<ArchiveRecord, string>>)records.Text!).ToListAsync(Ct))
            .ShouldContain("مباراة القمة (taken down)");
    }

    [Fact]
    public async Task SnapshotsOfOneRecordNewestFirstInSql()
    {
        var record = Record(1, "افتتاح المدرسة");
        var other = Record(2, "مباراة القمة");
        await using (var context = _db.For("acme"))
        {
            context.Records.AddRange(record, other);
            context.Snapshots.Add(ArchiveSnapshot.Take(record, SnapshotKinds.Published, "الأول", "desk-1", Start, "{}"));
            record.Published(new ArchiveRecord.Live(1, "p-1", 2, "الثاني", "post.news", "press-1", "press-1-1", [], null, null, ["ar"], Start,
                Start.AddMinutes(5)), Start.AddMinutes(5));
            context.Snapshots.Add(ArchiveSnapshot.Take(record, SnapshotKinds.Republished, "الثاني", "desk-1", Start.AddMinutes(5), "{}"));
            context.Snapshots.Add(ArchiveSnapshot.Take(other, SnapshotKinds.Published, "غيره", "desk-1", Start, "{}"));
            await context.SaveChangesAsync(Ct);
        }

        var snapshots = Named(ArchivingLookups.Snapshots);
        await using var read = _db.For("acme");
        var titles = await Apply(read.Snapshots.AsNoTracking().Where(s => s.RecordId == record.Id), snapshots.Order!, snapshots.OrderDescending)
            .Select((Expression<Func<ArchiveSnapshot, string>>)snapshots.Text!).ToListAsync(Ct);

        titles.ShouldBe(["الثاني", "الأول"]);
    }

    private static IQueryable<T> Apply<T>(IQueryable<T> query, LambdaExpression order, bool descending)
    {
        var call = Expression.Call(typeof(Queryable), descending ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy),
            [typeof(T), order.ReturnType], query.Expression, Expression.Quote(order));
        return query.Provider.CreateQuery<T>(call);
    }

    public sealed class Definition(string name, Type entity)
    {
        public string Name { get; } = name;
        public Type Entity { get; } = entity;
        public LambdaExpression? Key { get; set; }
        public LambdaExpression? Text { get; set; }
        public Dictionary<string, LambdaExpression> Cultures { get; } = [];
        public LambdaExpression? Where { get; set; }
        public LambdaExpression? Order { get; set; }
        public bool OrderDescending { get; set; }
        public string[] SearchOn { get; set; } = [];
        public string? Parent { get; set; }
        public List<(string Property, string? ValueLookup)> Filters { get; } = [];
        public string[] Columns { get; set; } = [];
        public string? Permission { get; set; }
        public string? Label { get; set; }
    }

    /// <summary>Records the builder calls (the host's builder is internal to the platform).</summary>
    private sealed class Recorder : ILookupBuilder
    {
        public List<Definition> Definitions { get; } = [];

        public ILookupDefinitionBuilder<T> For<T>(string name) where T : class
        {
            var definition = new Definition(name, typeof(T));
            Definitions.Add(definition);
            return new Builder<T>(definition);
        }
    }

    private sealed class Builder<T>(Definition d) : ILookupDefinitionBuilder<T> where T : class
    {
        public ILookupDefinitionBuilder<T> Key<TKey>(Expression<Func<T, TKey>> key) { d.Key = key; return this; }
        public ILookupDefinitionBuilder<T> Text(Expression<Func<T, string>> text) { d.Text = text; return this; }
        public ILookupDefinitionBuilder<T> Text(string culture, Expression<Func<T, string>> text) { d.Cultures[culture] = text; return this; }
        public ILookupDefinitionBuilder<T> TextField(string property) => this;
        public ILookupDefinitionBuilder<T> Render(Func<LookupItem, string> render) => this;
        public ILookupDefinitionBuilder<T> SearchOn(params string[] properties) { d.SearchOn = properties; return this; }
        public ILookupDefinitionBuilder<T> Where(Expression<Func<T, bool>> predicate) { d.Where = predicate; return this; }
        public ILookupDefinitionBuilder<T> OrderBy<TValue>(Expression<Func<T, TValue>> order, bool descending = false) { d.Order = order; d.OrderDescending = descending; return this; }
        public ILookupDefinitionBuilder<T> ParentField(string property) { d.Parent = property; return this; }
        public ILookupDefinitionBuilder<T> Hierarchy(string parentProperty, string? leafProperty = null) => this;
        public ILookupDefinitionBuilder<T> FilterOn(string property, string? label = null, string? valueLookup = null) { d.Filters.Add((property, valueLookup)); return this; }
        public ILookupDefinitionBuilder<T> FieldLabel(string property, string culture, string label) => this;
        public ILookupDefinitionBuilder<T> ColumnDisplay(string property, string display) => this;
        public ILookupDefinitionBuilder<T> Columns(params string[] properties) { d.Columns = properties; return this; }
        public ILookupDefinitionBuilder<T> Permission(string permission) { d.Permission = permission; return this; }
        public ILookupDefinitionBuilder<T> Label(string label, string? description = null) { d.Label = label; return this; }
        public ILookupDefinitionBuilder<T> Source(Func<IServiceProvider, IQueryable<T>> source) => this;
    }
}
