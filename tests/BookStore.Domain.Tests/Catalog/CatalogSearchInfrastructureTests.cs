using BookStore.Application.Abstractions.Queries;
using BookStore.Domain.Books;
using BookStore.Infrastructure.Caching;
using BookStore.Infrastructure.Persistence.Queries;
using FluentAssertions;

namespace BookStore.Domain.Tests.Catalog;

public class CatalogSearchInfrastructureTests
{
    private static CatalogSearchFilter Filter(int[]? categories = null, decimal? minPrice = null, int page = 1) =>
        new(null, [], categories, null, null, minPrice, null, null, null, false, false, null, CatalogSort.Newest, page, 24);

    [Fact]
    public void ArabicWord_IsFoundBehindItsParticles() =>
        FullTextTerm.For("حديث").Should().Contain("\"حديث*\"").And.Contain("\"الحديث*\"").And.Contain("\"والحديث*\"")
            .And.Contain("\"للحديث*\"");

    [Fact]
    public void LatinWord_IsAPlainPrefix() => FullTextTerm.For("hadis").Should().Be("\"hadis*\"");

    [Theory]
    [InlineData("a\" OR \"b")]
    [InlineData("")]
    public void AnythingButOneWord_IsRefused(string input)
    {
        var act = () => FullTextTerm.For(input);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void SameFilters_ShareOneCacheEntry()
    {
        CatalogCacheKeys.For(Filter([3, 1], 100m, page: 2)).Should().Be(CatalogCacheKeys.For(Filter([1, 3], 100.00m)));
        CatalogCacheKeys.For(Filter([])).Should().NotBe(CatalogCacheKeys.For(Filter()));
    }

    [Fact]
    public async Task ManyRequestsAtOnce_ComputeOnce()
    {
        using var cache = new CatalogCache();
        var runs = 0;
        var gate = new TaskCompletionSource();

        async Task<string> Compute()
        {
            Interlocked.Increment(ref runs);
            await gate.Task;
            return "result";
        }

        var requests = Enumerable.Range(0, 50)
            .Select(_ => cache.GetOrCreateAsync("k", TimeSpan.FromMinutes(1), Compute)).ToList();
        gate.SetResult();

        (await Task.WhenAll(requests)).Should().OnlyContain(r => r == "result");
        runs.Should().Be(1);
    }

    [Fact]
    public async Task VisitorLeaving_DoesntCancelTheOthers()
    {
        using var cache = new CatalogCache();
        using var leaving = new CancellationTokenSource();
        var gate = new TaskCompletionSource<string>();

        var first = cache.GetOrCreateAsync("k", TimeSpan.FromMinutes(1), () => gate.Task, leaving.Token);
        var second = cache.GetOrCreateAsync("k", TimeSpan.FromMinutes(1), () => gate.Task);
        await leaving.CancelAsync();
        gate.SetResult("result");

        await first.Invoking(t => t).Should().ThrowAsync<OperationCanceledException>();
        (await second).Should().Be("result");
    }

    [Fact]
    public async Task Failures_AreNotCached()
    {
        using var cache = new CatalogCache();
        var failing = () => cache.GetOrCreateAsync<string>(
            "k", TimeSpan.FromMinutes(1), () => throw new InvalidOperationException());

        await failing.Should().ThrowAsync<InvalidOperationException>();
        (await cache.GetOrCreateAsync("k", TimeSpan.FromMinutes(1), () => Task.FromResult("ok"))).Should().Be("ok");
    }

    [Fact]
    public async Task ResultComputedDuringAnEdit_IsNotServedAfterIt()
    {
        using var cache = new CatalogCache();
        var gate = new TaskCompletionSource<string>();

        var beforeEdit = cache.GetOrCreateAsync("k", TimeSpan.FromMinutes(1), () => gate.Task);
        cache.Clear();
        gate.SetResult("old price");
        await beforeEdit;

        (await cache.GetOrCreateAsync("k", TimeSpan.FromMinutes(1), () => Task.FromResult("new price")))
            .Should().Be("new price");
    }
}
