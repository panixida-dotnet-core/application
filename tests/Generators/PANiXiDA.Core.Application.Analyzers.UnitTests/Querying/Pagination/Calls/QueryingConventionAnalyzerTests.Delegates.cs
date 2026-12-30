namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Alternative callbacks have independent effects and return origins")]
    [InlineData("Func<SortingParameters, SortingParameters> select = flag ? v => v : v => SortingParameters.None; sortingParameters = values.Select(select).First();", 1)]
    [InlineData("Func<SortingParameters, SortingParameters> select = flag ? v => SortingParameters.None : v => v; sortingParameters = values.Select(select).First();", 1)]
    [InlineData("Func<SortingParameters, SortingParameters> select = flag ? v => v : v => saved; sortingParameters = values.Select(select).First();", 0)]
    [InlineData("Func<SortingParameters, bool> p = flag ? v => { sortingParameters = SortingParameters.None; return true; } : v => { sortingParameters = saved; return true; }; _ = values.Any(p);", 1)]
    [InlineData("Func<SortingParameters, bool> p = flag ? v => true : v => false; p += v => { sortingParameters = SortingParameters.None; return true; }; _ = values.Any(p);", 1)]
    public async Task Analyze_WhenChoosingADelegate_MergesBranchesAfterInvocation(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var values = new[] { sortingParameters };
                    var saved = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Multicast delegates execute in order and remove the last matching invocation list")]
    [InlineData("callback += () => sortingParameters = SortingParameters.None; callback();", 1)]
    [InlineData("callback += Reset; callback -= Reset; callback();", 0)]
    [InlineData("callback += Reset; callback += Restore; callback();", 0)]
    [InlineData("callback += Restore; callback += Reset; callback();", 1)]
    [InlineData("callback += Reset; callback += Reset; callback -= Reset; callback();", 1)]
    [InlineData("callback += Reset; callback += Restore; callback += Reset; callback -= Reset; callback();", 0)]
    [InlineData("callback += Reset; callback -= Restore; callback();", 1)]
    [InlineData("callback += Reset; callback -= callback; callback?.Invoke();", 0)]
    [InlineData("callback = callback + Reset; callback();", 1)]
    [InlineData("callback = callback + Reset; callback = callback - Reset; callback();", 0)]
    [InlineData("Action pair = (Action)Restore + Reset; callback += pair; callback -= pair; callback();", 0)]
    [InlineData("callback = null; callback += Reset; callback();", 1)]
    [InlineData("callback = null; callback -= Reset; callback?.Invoke();", 0)]
    [InlineData("callback += Reset; callback += unknown; callback();", 1)]
    [InlineData("for (int i = 0; i < 2; i++) callback += Reset; callback -= Reset; callback();", 1)]
    [InlineData("for (int i = 0; i < 3; i++) callback += Reset; callback();", 1)]
    public async Task Analyze_WhenCombiningDelegates_TracksTheInvocationList(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Action unknown)
                {
                    var original = sortingParameters;
                    void Reset() => sortingParameters = SortingParameters.None;
                    void Restore() => sortingParameters = original;
                    Action callback = () => { };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Enumerator names alone never bypass ordinary local function execution")]
    [InlineData("GetEnumerator")]
    [InlineData("GetAsyncEnumerator")]
    public async Task Analyze_WhenLocalFunctionsShareEnumeratorNames_TracksTheirWrites(string method)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerator<int> {{method}}()
                    {
                        sortingParameters = SortingParameters.None;
                        return Enumerable.Empty<int>().GetEnumerator();
                    }
                    _ = {{method}}();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe([Forwarding]);
    }

    [Theory(DisplayName = "Constructed generic callbacks execute the indexed local definition")]
    [InlineData("_ = new[] { 0 }.Select(Project<int>).ToArray();", 1)]
    [InlineData("_ = new[] { 0 }.Select(Identity<int>).ToArray();", 0)]
    [InlineData("_ = new[] { 1 }.OrderBy(Project<int>).First();", 1)]
    [InlineData("sortingParameters = new[] { sortingParameters }.Select(Identity<SortingParameters>).First();", 0)]
    [InlineData("sortingParameters = new[] { SortingParameters.None }.Select(Identity<SortingParameters>).First();", 1)]
    public async Task Analyze_WhenBindingGenericMethodGroups_AnalyzesTheDeclaredBody(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    T Project<T>(T value) { sortingParameters = SortingParameters.None; return value; }
                    T Identity<T>(T value) => value;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Callbacks passed to an indexer capture their arguments without method assumptions")]
    [InlineData("_ = registry[() => new PageQuery(paginationParameters, sortingParameters)];", 0)]
    [InlineData("var copy = SortingParameters.None; _ = registry[() => new PageQuery(paginationParameters, copy)];", 1)]
    public async Task Analyze_WhenCapturingAnIndexerArgument_HandlesPropertyParameters(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Registry
            {
                public PageQuery this[Func<PageQuery> factory] => factory();
            }
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Registry registry)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
