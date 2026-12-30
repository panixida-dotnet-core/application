namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Streaming operators after a buffer execute only for requested elements")]
    [InlineData("_ = pipeline.First();", 0)]
    [InlineData("_ = pipeline.Last();", 1)]
    [InlineData("_ = pipeline.Reverse().First();", 1)]
    [InlineData("_ = pipeline.Take(1).ToArray();", 0)]
    [InlineData("_ = pipeline.Where(value => true).Any();", 0)]
    [InlineData("_ = pipeline.TakeWhile(value => false).ToList();", 0)]
    [InlineData("var e = pipeline.GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = pipeline.GetEnumerator(); e.MoveNext(); e.MoveNext();", 1)]
    [InlineData("var e = pipeline.Take(1).GetEnumerator(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var e = pipeline.TakeWhile(value => false).GetEnumerator(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var e = pipeline.Where(value => false).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = pipeline.Skip(1).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("_ = Values().Reverse().Select(value => (SortingParameters)default!).First();", 0)]
    public async Task Analyze_WhenEnumeratingABuffer_DefersDownstreamEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Values()
                    {
                        yield return SortingParameters.None;
                        yield return sortingParameters;
                    }
                    var pipeline = Values().Reverse().Select(value => { sortingParameters = value; return value; });
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Conditional filters preserve the path that skips a downstream write")]
    [InlineData("values.Where(x => flag).Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("values.Where(x => true).Select(x => { sortingParameters = saved; return x; }).ToArray();", 0)]
    [InlineData("values.Where(x => flag).Select(x => { sortingParameters = saved; return x; }).ToList();", 1)]
    [InlineData("values.Where(x => { sortingParameters = saved; return flag; }).Select(x => x).ToArray();", 0)]
    [InlineData("values.Where(x => flag).Select(x => { sortingParameters = saved; return x; }).GetEnumerator().MoveNext();", 1)]
    [InlineData("values.Where(x => flag).Select(x => { sortingParameters = saved; return x; }).Any();", 1)]
    [InlineData("values.Where(x => flag).Select(x => { sortingParameters = saved; return x; }).ToArray(); sortingParameters = saved;", 0)]
    public async Task Analyze_WhenSkippingAnUncertainElement_MergesTheRejectedState(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var values = new[] { 0 };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Buffered sequences preserve optional downstream callback effects")]
    [InlineData("optional.Reverse().Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("optional.OrderBy(x => x).Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("optional.Order().Reverse().Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("optional.Reverse().Select(x => { sortingParameters = saved; return x; }).GetEnumerator().MoveNext();", 1)]
    [InlineData("optional.GroupBy(x => x).Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("optional.Concat(optional).GroupBy(x => x).Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("optional.Concat(new[] { 1 }).OrderBy(x => x).Select(x => { sortingParameters = saved; return x; }).ToArray();", 0)]
    public async Task Analyze_WhenReplayingFilteredInputs_KeepsTheSkippedPath(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var optional = new[] { 0 }.Where(_ => flag);
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Deferred operations on external inputs preserve empty and nonempty cases")]
    [InlineData("values.Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("sortingParameters = SortingParameters.None; values.Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("values.Take(0).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("values.Where(_ => false).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("values.Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("_ = values.Select(x => { sortingParameters = SortingParameters.None; return x; });", 0)]
    [InlineData("external.Select(x => { sortingParameters = SortingParameters.None; return x; }).FirstOrDefault();", 1)]
    [InlineData("_ = values.Any(x => { sortingParameters = SortingParameters.None; return true; });", 1)]
    [InlineData("_ = values.All(x => { sortingParameters = SortingParameters.None; return false; });", 1)]
    [InlineData("_ = values.FirstOrDefault(x => { sortingParameters = SortingParameters.None; return true; });", 1)]
    [InlineData("_ = values.Count(x => { sortingParameters = SortingParameters.None; return false; });", 1)]
    [InlineData("_ = values.Aggregate(0, (x, y) => { sortingParameters = SortingParameters.None; return x; });", 1)]
    [InlineData("_ = external.ToDictionary(x => { sortingParameters = SortingParameters.None; return x; });", 1)]
    [InlineData("_ = external.ToList().Any(x => { sortingParameters = SortingParameters.None; return true; });", 1)]
    [InlineData("sortingParameters = SortingParameters.None; _ = values.Any(x => { sortingParameters = saved; return true; });", 1)]
    [InlineData("_ = Array.Empty<int>().Any(x => { sortingParameters = SortingParameters.None; return true; });", 0)]
    [InlineData("new[] { 0 }.Skip(int.MaxValue).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("new[] { 0 }.Take(int.MaxValue).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("new[] { 0 }.Skip(-1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    public async Task Analyze_WhenConsumingAnUnknownSequence_ConsidersPossibleCallbacks(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int[] values, System.Collections.Generic.IEnumerable<int> external)
                {
                    var saved = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Parameterless Any can read a cheap count without invoking Select")]
    [InlineData("_ = values.Select(reset).Any();", 0)]
    [InlineData("_ = values.Select(reset).Select(reset).Any();", 0)]
    [InlineData("_ = values.ToList().Select(reset).Any();", 0)]
    [InlineData("_ = values.Select(reset).Any(x => true);", 1)]
    [InlineData("_ = values.Select(reset).Where(x => true).Any();", 1)]
    [InlineData("_ = values.Where(x => true).Select(reset).Any();", 1)]
    [InlineData("_ = values.Select((x,i) => { sortingParameters = SortingParameters.None; return x; }).Any();", 1)]
    [InlineData("sortingParameters = SortingParameters.None; _ = values.Select(x => { sortingParameters = input; return x; }).Any();", 1)]
    [InlineData("_ = external.Select(reset).Any();", 0)]
    [InlineData("_ = Enumerable.Range(0, 1).Select(reset).Any();", 0)]
    [InlineData("_ = Enumerable.Repeat(1,1).Select(reset).Any();", 0)]
    [InlineData("_ = sequence.Select(reset).Any();", 1)]
    [InlineData("_ = values.ToHashSet().Select(reset).Any();", 1)]
    [InlineData("_ = values.Select(reset).Any(x => false);", 1)]
    [InlineData("_ = generic.Select(reset).Any();", 1)]
    public async Task Analyze_WhenCheckingExistence_SkipsCountPreservingSelectorsOnCollections(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map<T>(PaginationParameters paginationParameters, SortingParameters sortingParameters, int[] external, System.Collections.Generic.IEnumerable<int> sequence, T generic)
                    where T : System.Collections.Generic.IEnumerable<int>
                {
                    var input = sortingParameters;
                    var values = new[] { 1 };
                    Func<int, int> reset = x => { sortingParameters = SortingParameters.None; return x; };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
