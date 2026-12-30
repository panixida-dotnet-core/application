namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Take honors range offsets and from-end bounds")]
    [InlineData("sortingParameters = values.Take(1..2).First();", 0)]
    [InlineData("sortingParameters = values.Take(1..).First();", 0)]
    [InlineData("sortingParameters = values.Take(..2).Last();", 0)]
    [InlineData("sortingParameters = values.Take(..).First();", 1)]
    [InlineData("sortingParameters = values.Take(^2..^1).First();", 0)]
    [InlineData("sortingParameters = values.Take(1..^1).First();", 0)]
    [InlineData("sortingParameters = values.Take(^2..3).First();", 0)]
    [InlineData("sortingParameters = values.Take(1..1).FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = values.Take(2..1).FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = values.Take(start..2).First();", 1)]
    [InlineData("sortingParameters = values.Take(1..end).First();", 1)]
    [InlineData("sortingParameters = values.Take(range).First();", 1)]
    [InlineData("sortingParameters = values.Take(offset..2).First();", 1)]
    [InlineData("sortingParameters = values.Take((-start)..2).First();", 1)]
    [InlineData("var items = new[] { input }.Where(_ => flag).Concat(values); sortingParameters = items.Take(1..2).First();", 1)]
    [InlineData("var items = new[] { input }.Where(_ => flag).Concat(values); sortingParameters = items.Take(..1).First();", 1)]
    [InlineData("var cursor = values.Take(1..2).GetEnumerator(); cursor.MoveNext(); sortingParameters = cursor.Current;", 0)]
    [InlineData("values.Take(2..2).Select(x => { sortingParameters = other; return x; }).ToArray();", 0)]
    [InlineData("values.Take(1..2).Select(x => { sortingParameters = other; return x; }).ToArray();", 1)]
    public async Task Analyze_WhenSelectingARange_OnlyForwardsIncludedValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int start, int end, System.Index offset, System.Range range, bool flag)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var values = new[] { other, input, other };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "From-end ranges consider each possible length of a filtered source")]
    [InlineData("sortingParameters = values.Take(^1..).First();", 1)]
    [InlineData("sortingParameters = values.Take(^1..^0).First();", 1)]
    [InlineData("sortingParameters = values.Take(^2..^1).First();", 1)]
    [InlineData("sortingParameters = values.Take(^1..^1).FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = values.Take(^0..).FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = values.Take(..^1).FirstOrDefault(input);", 1)]
    [InlineData("sortingParameters = values.Take(^2..1).First();", 1)]
    [InlineData("sortingParameters = values.Take(1..^0).First();", 0)]
    [InlineData("sortingParameters = values.Take(1..^1).FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = values.Reverse().Take(^1..).First();", 1)]
    [InlineData("sortingParameters = values.Append(input).Take(^1..).First();", 0)]
    [InlineData("sortingParameters = values.Take(^1..0).FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = new[] { input }.Where(_ => flag).Append(input).Take(1..^0).FirstOrDefault(input);", 0)]
    public async Task Analyze_WhenSlicingOptionalElements_PreservesPossibleLastValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var values = new[] { other }.Concat(new[] { input }.Where(_ => flag));
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Tail operators retain only the requested positions")]
    [InlineData("sortingParameters = values.SkipLast(1).Last();", 1)]
    [InlineData("sortingParameters = values.TakeLast(1).First();", 0)]
    [InlineData("sortingParameters = values.TakeLast(2).First();", 1)]
    [InlineData("sortingParameters = values.SkipLast(0).Last();", 0)]
    [InlineData("sortingParameters = values.SkipLast(-1).Last();", 0)]
    [InlineData("sortingParameters = values.TakeLast(0).FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = values.SkipLast(2).FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = values.TakeLast(count).First();", 1)]
    [InlineData("sortingParameters = values.SkipLast(count).Last();", 1)]
    [InlineData("sortingParameters = values.Where(x => flag).SkipLast(1).LastOrDefault(input);", 1)]
    [InlineData("sortingParameters = new[] { other }.Concat(new[] { input }.Where(_ => flag)).TakeLast(1).First();", 1)]
    [InlineData("sortingParameters = values.Reverse().SkipLast(1).Last();", 0)]
    [InlineData("var cursor = values.TakeLast(1).GetEnumerator(); cursor.MoveNext(); sortingParameters = cursor.Current;", 0)]
    [InlineData("values.Select(x => { sortingParameters = other; return x; }).TakeLast(0).ToList();", 0)]
    public async Task Analyze_WhenUsingTailOperators_SelectsTheCorrectInput(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, int count)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var values = new[] { other, input };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
