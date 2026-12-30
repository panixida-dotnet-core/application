namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "TakeWhile terminates the iterator and multicast predicates use the final return value")]
    [InlineData("_ = Values().TakeWhile(value => false).ToArray();", 0)]
    [InlineData("_ = Values().TakeWhile(value => true).ToArray();", 1)]
    [InlineData("_ = Values().TakeWhile(value => value == 0).ToArray();", 1)]
    [InlineData("var e = Values().TakeWhile(value => false).GetEnumerator(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("predicate += value => { sortingParameters = SortingParameters.None; return true; }; _ = Values().Any(predicate);", 1)]
    [InlineData("predicate += value => false; _ = Values().Any(predicate);", 1)]
    [InlineData("predicate += value => false; _ = Values().TakeWhile(predicate).ToArray();", 0)]
    [InlineData("predicate += value => false; var filtered = Values().TakeWhile(predicate); predicate = value => true; _ = filtered.ToList();", 0)]
    [InlineData("predicate += value => { sortingParameters = SortingParameters.None; return false; }; predicate += value => { sortingParameters = input; return true; }; _ = Values().Any(predicate);", 0)]
    [InlineData("Func<int, bool> Filter(SortingParameters sort) => value => { sortingParameters = sort; return true; }; _ = Values().Any(Filter(SortingParameters.None));", 1)]
    public async Task Analyze_WhenFilteringAnIterator_StopsAtTheFirstRejectedPrefix(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    var input = sortingParameters;
                    Func<int, bool> predicate = value => true;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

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

    [Theory(DisplayName = "A rejected prefix disposes the iterator, including a pending finally block")]
    [InlineData("_ = Values().TakeWhile(value => false).ToArray();", 1)]
    [InlineData("var e = Values().TakeWhile(value => false).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("_ = Values().Where(external).ToList();", 1)]
    [InlineData("_ = Values().Any(external);", 1)]
    public async Task Analyze_WhenEndingAPrefix_RunsCleanup(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<int, bool> external)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        try
                        {
                            yield return 0;
                        }
                        finally
                        {
                            sortingParameters = SortingParameters.None;
                        }
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "SkipWhile stops evaluating the predicate once an element passes")]
    [InlineData("_ = Values().SkipWhile(value => value == 0).First();", 1)]
    [InlineData("_ = Values().SkipWhile(value => false).First();", 0)]
    [InlineData("_ = Values().SkipWhile(value => { sortingParameters = saved; return false; }).ToList();", 1)]
    [InlineData("var e = Values().SkipWhile(value => { sortingParameters = saved; return false; }).GetEnumerator(); e.MoveNext(); e.MoveNext();", 1)]
    [InlineData("_ = Values().SkipWhile(value => value > 0).Last();", 1)]
    [InlineData("_ = Values().Reverse().SkipWhile(value => value == 1).First();", 1)]
    public async Task Analyze_WhenSkippingAPrefix_EvaluatesOnlyUntilTheFirstFalse(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    var saved = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Indexed predicates compare against the index at their own stage")]
    [InlineData("new[] { 1 }.Where((value, index) => index == 1)", 0)]
    [InlineData("new[] { 1 }.Where((value, index) => index == 0)", 1)]
    [InlineData("new[] { 1 }.Where((value, index) => value == 1)", 1)]
    [InlineData("new[] { 2, 2 }.Where((value, index) => index == 1)", 1)]
    [InlineData("new[] { 1, 2 }.Skip(1).Where((value, index) => index == 0)", 1)]
    [InlineData("new[] { 1 }.SkipWhile((value, index) => index == 0)", 0)]
    [InlineData("new[] { 1 }.TakeWhile((value, index) => index == 0)", 1)]
    [InlineData("new[] { 1 }.Where(value => flag == 0)", 1)]
    public async Task Analyze_WhenFilteringWithAnIndex_CountsElementsIndependently(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int flag)
                {
                    _ = {{statement}}.Select(value => { sortingParameters = SortingParameters.None; return value; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Repeated indexed cursor analysis reaches a stable join")]
    [InlineData("foreach (var value in values) { sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("var e = values.GetEnumerator(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var e = values.GetEnumerator(); while (e.MoveNext()) { sortingParameters = SortingParameters.None; }", 1)]
    public async Task Analyze_WhenReadingIndexedStages_TracksPositionsAcrossAdvances(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { 10, 11, 12 }.Where((value, index) => index != 1);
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

    [Theory(DisplayName = "Range and Repeat expose their bounds only when consumed")]
    [InlineData("Enumerable.Range(0, 1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("Enumerable.Range(0, 0).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("Enumerable.Range(count: 2, start: 3).Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).First();", 1)]
    [InlineData("Enumerable.Range(0, count).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("sortingParameters = SortingParameters.None; Enumerable.Range(0, count).Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("_ = Enumerable.Range(0, 1).Select(x => { sortingParameters = SortingParameters.None; return x; });", 0)]
    [InlineData("sortingParameters = Enumerable.Repeat(sortingParameters, 2).Last();", 0)]
    [InlineData("sortingParameters = Enumerable.Repeat(SortingParameters.None, 2).First();", 1)]
    [InlineData("sortingParameters = Enumerable.Repeat(sortingParameters, count).FirstOrDefault(SortingParameters.None);", 1)]
    [InlineData("Enumerable.Empty<int>().Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("sortingParameters = external.Current;", 1)]
    public async Task Analyze_WhenConsumingGenerators_ExecutesCallbacksAccordingToCount(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int count,
                    System.Collections.Generic.IEnumerator<SortingParameters> external)
                {
                    var saved = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An indexed selector does not substitute the source for the returned index")]
    [InlineData("(value, index) => index", 1)]
    [InlineData("(value, index) => value", 0)]
    public async Task Analyze_WhenProjectingTheIndex_KeepsElementAndIndexSeparate(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    _ = new[] { 42 }.Select({{statement}}).Where(x => x == 0)
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Optional ordering inputs also make key selector effects optional")]
    [InlineData("source.OrderBy(x => { sortingParameters = saved; return x; })", 1)]
    [InlineData("source.OrderBy(x => 0).ThenBy(x => { sortingParameters = saved; return x; })", 1)]
    [InlineData("source.Append(1).OrderBy(x => { sortingParameters = saved; return x; })", 0)]
    public async Task Analyze_WhenOrderingWithAnOptionalKey_MergesSkippedEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    var source = new[] { 0 }.Where(x => flag);
                    sortingParameters = SortingParameters.None;
                    _ = {{statement}}.ToArray();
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

    [Theory(DisplayName = "A nonconstant count can exceed a finite skipped prefix")]
    [InlineData("sortingParameters = generated.Skip(2).DefaultIfEmpty(input).First();", 1)]
    [InlineData("sortingParameters = generated.Skip(128).DefaultIfEmpty(input).First();", 1)]
    [InlineData("sortingParameters = generated.Skip(1).Skip(1).DefaultIfEmpty(input).First();", 1)]
    [InlineData("sortingParameters = generated.Take(2).Skip(2).DefaultIfEmpty(input).First();", 0)]
    [InlineData("sortingParameters = generated.Skip(int.MaxValue).DefaultIfEmpty(input).First();", 0)]
    [InlineData("sortingParameters = generated.Skip(0).DefaultIfEmpty(input).First();", 1)]
    [InlineData("sortingParameters = Enumerable.Repeat(input, count).Skip(2).DefaultIfEmpty(input).First();", 0)]
    [InlineData("Enumerable.Range(0,count).Skip(50).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("external.Skip(2).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("new int[count].Skip(2).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("Enumerable.Repeat(0,2).Skip(2).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Items() { yield return 1; } Items().Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("external.Select(x => x).Skip(2).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    public async Task Analyze_WhenSkippingGeneratedItems_KeepsPossibleTailValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int count, int[] external)
                {
                    var input = sortingParameters;
                    var generated = Enumerable.Repeat(SortingParameters.None, count);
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

    [Theory(DisplayName = "A bounded analysis prefix does not truncate a longer known sequence")]
    [InlineData("Enumerable.Repeat(other, 4097).Skip(4096).DefaultIfEmpty(input).First()", 1)]
    [InlineData("Enumerable.Repeat(input, 4097).Skip(4096).DefaultIfEmpty(other).First()", 0)]
    [InlineData("Enumerable.Repeat(other, 4097).Skip(4097).DefaultIfEmpty(input).First()", 0)]
    [InlineData("Enumerable.Repeat(other, int.MaxValue).Skip(int.MaxValue - 1).DefaultIfEmpty(input).First()", 1)]
    [InlineData("Enumerable.Repeat(input, 9000).Skip(1).DefaultIfEmpty(other).First()", 0)]
    [InlineData("Enumerable.Repeat(other, 4097).Skip(1).Skip(4096).DefaultIfEmpty(input).First()", 0)]
    [InlineData("Enumerable.Repeat(other, 4098).Skip(1).Skip(4096).DefaultIfEmpty(input).First()", 1)]
    public async Task Analyze_WhenSkippingBeyondTheStorageLimit_PreservesRemainingElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
