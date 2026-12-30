namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Separate calls to a local allocator produce distinct arrays")]
    [InlineData("sortingParameters = changed[0];", 1)]
    [InlineData("sortingParameters = original[0];", 0)]
    [InlineData("original[0] = SortingParameters.None; changed[0] = sortingParameters; sortingParameters = original[0];", 1)]
    [InlineData("var first = WrapAgain(SortingParameters.None); _ = WrapAgain(sortingParameters); sortingParameters = first[0];", 1)]
    [InlineData("var first = WrapAgain(sortingParameters); _ = WrapAgain(SortingParameters.None); sortingParameters = first[0];", 0)]
    public async Task Analyze_WhenReturningAnAllocation_DistinguishesCallingContexts(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    SortingParameters[] Wrap(SortingParameters value) => new[] { value };
                    SortingParameters[] WrapAgain(SortingParameters value) => Wrap(value);
                    var changed = Wrap(SortingParameters.None);
                    var original = Wrap(sortingParameters);
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An escaped buffered iterator retains the storage from the creating call")]
    [InlineData("var e = Open(sortingParameters); e.MoveNext(); sortingParameters = e.Current;", 0)]
    [InlineData("var e = Open(SortingParameters.None); e.MoveNext(); sortingParameters = e.Current;", 1)]
    public async Task Analyze_WhenReturningACursor_ReadsItsOriginalBuffer(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerator<SortingParameters> Open(SortingParameters first)
                    {
                        var started = new[] { first, sortingParameters }.Reverse().GetEnumerator();
                        started.MoveNext();
                        return started;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An unknown array length permits both empty and nonempty enumeration")]
    [InlineData("array.Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("array.Select(x => { sortingParameters = SortingParameters.None; return x; }).Skip(1).ToArray();", 1)]
    [InlineData("array.Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("sortingParameters = SortingParameters.None; array.Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("new int[0].Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("new int[1].Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    public async Task Analyze_WhenConsumingARuntimeSizedArray_MergesPossibleLengths(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int length)
                {
                    var saved = sortingParameters;
                    var array = new int[length];
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Repeated materialization in a loop converges without losing the stable prefix")]
    [InlineData("values = values.Append(sortingParameters).ToArray();", 0)]
    [InlineData("values = values.Append(SortingParameters.None).ToArray();", 0)]
    [InlineData("values = values.Prepend(SortingParameters.None).ToArray();", 1)]
    [InlineData("values = [.. values, sortingParameters];", 0)]
    [InlineData("values = values.Concat(values).ToArray();", 0)]
    public async Task Analyze_WhenGrowingASequenceInALoop_SummarizesTheTail(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters };
                    for (var i = 0; i < 3; i++)
                    {
                        {{statement}}
                    }
                    sortingParameters = values[0];
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Multidimensional cells retain separate argument origins")]
    [InlineData("grid[0, 0] = input; sortingParameters = grid[0, 0];", 0)]
    [InlineData("grid[0, 0] = other; sortingParameters = grid[0, 0];", 1)]
    [InlineData("grid[0, 2] = input; grid[1, 0] = other; sortingParameters = grid[0, 2];", 0)]
    [InlineData("grid[0, 2] = other; grid[1, 0] = input; sortingParameters = grid[0, 2];", 1)]
    [InlineData("grid[1, 1] = input; var alias = grid; alias[1, 1] = other; sortingParameters = grid[1, 1];", 1)]
    [InlineData("var cube = new SortingParameters[2, 2, 2]; cube[1, 1, 1] = input; sortingParameters = cube[1, 1, 1];", 0)]
    [InlineData("grid = new[,] { { other, input }, { input, other } }; sortingParameters = grid[0, 1];", 0)]
    [InlineData("grid = new[,] { { other, input }, { input, other } }; sortingParameters = grid[1, 1];", 1)]
    [InlineData("grid[0, 0] = input; grid[0, column] = other; sortingParameters = grid[0, 0];", 1)]
    [InlineData("grid = new SortingParameters[1, column]; grid[0, 0] = input; sortingParameters = grid[0, 0];", 1)]
    [InlineData("grid[1, 1] = input; ref var alias = ref grid[1, 1]; alias = other; sortingParameters = grid[1, 1];", 1)]
    [InlineData("grid[0, 0] = input; grid[column, 0] = other; sortingParameters = grid[0, 0];", 1)]
    public async Task Analyze_WhenUsingRectangularArrays_RespectsEveryCoordinate(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int column)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var grid = new SortingParameters[2, 3];
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
