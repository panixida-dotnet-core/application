namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Writes through an array alias change the corresponding element of the original allocation")]
    [InlineData("values[0] = SortingParameters.None;", 1)]
    [InlineData("alias[0] = SortingParameters.None;", 1)]
    [InlineData("alias[1] = SortingParameters.None;", 0)]
    [InlineData("alias[0] = SortingParameters.None; values[0] = sortingParameters;", 0)]
    [InlineData("alias[index] = SortingParameters.None;", 1)]
    [InlineData("alias[index] = sortingParameters;", 0)]
    [InlineData("if (index == 0) alias[0] = SortingParameters.None;", 1)]
    [InlineData("if (index == 0) alias = new[] { sortingParameters }; alias[0] = SortingParameters.None;", 1)]
    [InlineData("if (index == 0) values = new[] { sortingParameters };", 0)]
    [InlineData("if (index == 0) values = new[] { SortingParameters.None };", 1)]
    [InlineData("values = new SortingParameters[1]; values[0] = sortingParameters;", 0)]
    [InlineData("values = [sortingParameters];", 0)]
    [InlineData("ref var element = ref values[0]; element = SortingParameters.None;", 1)]
    [InlineData("ref var element = ref alias[0]; alias = [SortingParameters.None]; values[0] = element;", 0)]
    [InlineData("ref var element = ref alias[index]; values[0] = element;", 1)]
    [InlineData("var grid = new SortingParameters[1, 1]; grid[0, 0] = sortingParameters;", 0)]
    [InlineData("void Reset(SortingParameters[] input) => input[0] = SortingParameters.None; Reset(alias);", 1)]
    [InlineData("void Reset(ref SortingParameters input) => input = SortingParameters.None; Reset(ref alias[0]);", 1)]
    public async Task Analyze_WhenUpdatingAnArray_TracksStorageAcrossAliases(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    var values = new[] { sortingParameters, SortingParameters.None };
                    var alias = values;
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An array supplied by the caller has no known input provenance")]
    [InlineData("values[0] = SortingParameters.None;", 1)]
    [InlineData("values = [sortingParameters];", 0)]
    public async Task Analyze_WhenReadingAnExternalArray_RequiresKnownElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, SortingParameters[] values)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "LINQ operators select the actual element of a tracked array")]
    [InlineData("selected = values.First();", 0)]
    [InlineData("selected = new[] { sortingParameters }.Single();", 0)]
    [InlineData("selected = values.LastOrDefault()!;", 1)]
    [InlineData("selected = values.Skip(1).First();", 1)]
    [InlineData("selected = values.Reverse().Last();", 0)]
    [InlineData("selected = values.Select(x => x).First();", 0)]
    [InlineData("selected = values.Select(x => SortingParameters.None).First();", 1)]
    [InlineData("selected = values.First(x => true);", 0)]
    [InlineData("var query = values.Select(x => x); values[0] = SortingParameters.None; selected = query.First();", 1)]
    [InlineData("var alias = values; alias[1] = sortingParameters; selected = values.Last();", 0)]
    [InlineData("values = [sortingParameters]; selected = values.SingleOrDefault()!;", 0)]
    [InlineData("values = new SortingParameters[1]; values[0] = sortingParameters; selected = values.First();", 0)]
    [InlineData("using var e = values.AsEnumerable().GetEnumerator(); e.MoveNext(); selected = e.Current;", 0)]
    [InlineData("using var e = values.AsEnumerable().GetEnumerator(); selected = SortingParameters.None;", 1)]
    [InlineData("using var e = values.AsEnumerable().GetEnumerator(); e.MoveNext(); e.MoveNext(); selected = e.Current;", 1)]
    [InlineData("selected = values.AsEnumerable().Reverse().First();", 1)]
    public async Task Analyze_WhenConsumingAnArray_PreservesTheSelectedElement(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters, SortingParameters.None };
                    SortingParameters selected;
                    {{statement}}
                    return new PageQuery(paginationParameters, selected);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Direct array cursors read live slots while buffered cursors retain the initial ordering")]
    [InlineData("var e = ((System.Collections.Generic.IEnumerable<SortingParameters>)values).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = ((System.Collections.Generic.IEnumerable<SortingParameters>)values).GetEnumerator(); e.MoveNext(); values[1] = SortingParameters.None; e.MoveNext();", 1)]
    [InlineData("var e = values.AsEnumerable().GetEnumerator(); e.MoveNext(); values[1] = SortingParameters.None; e.MoveNext();", 1)]
    [InlineData("var e = values.Reverse().GetEnumerator(); e.MoveNext(); values[0] = SortingParameters.None; e.MoveNext();", 0)]
    [InlineData("var e = values.AsEnumerable().GetEnumerator(); e.MoveNext(); values[0] = SortingParameters.None;", 0)]
    public async Task Analyze_WhenAdvancingAcrossAWrite_ObservesOnlyLiveArrayChanges(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters, sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, e.Current);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Spread elements expand in order and enumerate tracked sources at construction")]
    [InlineData("SortingParameters[] copy = [.. values]; sortingParameters = copy[0];", 0)]
    [InlineData("SortingParameters[] copy = [SortingParameters.None, .. values, .. values]; sortingParameters = copy[2];", 0)]
    [InlineData("SortingParameters[] copy = [.. Source()];", 1)]
    [InlineData("SortingParameters[] copy = [.. Source()]; sortingParameters = copy[0];", 0)]
    [InlineData("SortingParameters[] copy = [.. Source()]; sortingParameters = copy[1];", 1)]
    [InlineData("SortingParameters[] copy = [.. Source().Take(1)];", 0)]
    [InlineData("SortingParameters[] copy = [.. values, .. Source(), sortingParameters]; sortingParameters = copy[3];", 1)]
    [InlineData("SortingParameters[] copy = [.. values]; values[0] = SortingParameters.None; sortingParameters = copy[0];", 0)]
    public async Task Analyze_WhenCopyingASequence_PreservesSpreadElementsAndEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters };
                    System.Collections.Generic.IEnumerable<SortingParameters> Source()
                    {
                        yield return sortingParameters;
                        sortingParameters = SortingParameters.None;
                        yield return sortingParameters;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A list indexer selects its stored slot and known dimensions supply default elements")]
    [InlineData("var list = new[] { SortingParameters.None }.ToList(); sortingParameters = list[0];", 1)]
    [InlineData("var list = new[] { sortingParameters }.ToList(); sortingParameters = list[0];", 0)]
    [InlineData("var list = new[] { sortingParameters }.ToList(); list[0] = SortingParameters.None; sortingParameters = list[0];", 1)]
    [InlineData("var list = new[] { sortingParameters }.ToList(); sortingParameters = list[index];", 1)]
    [InlineData("var values = new int[index];", 0)]
    [InlineData("_ = new int[1].Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("_ = new int[0].Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("_ = new int[2].Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    public async Task Analyze_WhenAccessingACollection_UsesRealSlotValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A write invalidates old literal values before evaluating filters")]
    [InlineData("_ = values.Concat(Reset()).First(value => value == 0);", 0)]
    [InlineData("values[0] = 1; _ = values.Concat(Reset()).First(value => value == 0);", 1)]
    [InlineData("values[index] = 1; _ = values.Concat(Reset()).First(value => value == 0);", 1)]
    [InlineData("if (index == 0) values[0] = 1; _ = values.Concat(Reset()).First(value => value == 0);", 1)]
    public async Task Analyze_WhenFilteringAnOverwrittenElement_DiscardsStaleConstants(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    System.Collections.Generic.IEnumerable<int> Reset() { sortingParameters = SortingParameters.None; yield return 0; }
                    var values = new[] { 0 };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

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

    [Theory(DisplayName = "Expanded spreads align scalar expressions with their actual slots")]
    [InlineData("_ = values.Take(2).Concat(Reset()).First(x => x == 0);", 1)]
    [InlineData("_ = values.Take(2).Concat(Reset()).First(x => x == 2);", 0)]
    [InlineData("_ = values.Concat(Reset()).First(x => x == 0);", 0)]
    [InlineData("var pair = new[] { 1, 2 }; int[] copy = [.. pair, 0]; _ = copy.Take(2).Concat(Reset()).First(x => x == 0);", 1)]
    [InlineData("int[] copy = [.. Array.Empty<int>(), 0]; _ = copy.Concat(Reset()).First(x => x == 0);", 0)]
    public async Task Analyze_WhenFilteringExpandedSpreads_UsesAlignedLiterals(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Reset() { sortingParameters = SortingParameters.None; yield return 0; }
                    int[] values = [.. new[] { 1, 2 }, 0];
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Repeated allocations in a selector belong to the individual callback invocation")]
    [InlineData("var wrapped = input.Select(value => new[] { value }).ToArray(); sortingParameters = wrapped[0][0];", 1)]
    [InlineData("var wrapped = input.Select(value => new[] { value }).ToArray(); sortingParameters = wrapped[1][0];", 0)]
    [InlineData("var wrapped = input.Reverse().Select(value => new[] { value }).ToList(); sortingParameters = wrapped[0][0];", 0)]
    [InlineData("var wrapped = input.Reverse().Select(value => new[] { value }).ToList(); sortingParameters = wrapped[1][0];", 1)]
    [InlineData("var wrapped = input.Select(value => new[] { value }).ToArray(); wrapped[0][0] = SortingParameters.None; sortingParameters = wrapped[1][0];", 0)]
    public async Task Analyze_WhenProjectingNestedArrays_KeepsEarlierAllocations(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var input = new[] { SortingParameters.None, sortingParameters };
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

    [Theory(DisplayName = "Array mutations update tracked storage through aliases and ranges")]
    [InlineData("Array.Fill(values, SortingParameters.None);", 1)]
    [InlineData("Array.Fill(alias, SortingParameters.None, 1, 1);", 0)]
    [InlineData("Array.Fill(alias, SortingParameters.None, 0, 1);", 1)]
    [InlineData("Array.Fill(alias, SortingParameters.None, offset, 1);", 1)]
    [InlineData("Array.Fill(alias, SortingParameters.None, 0, count);", 1)]
    [InlineData("Array.Clear(alias);", 1)]
    [InlineData("Array.Clear(alias, 1, 1);", 0)]
    [InlineData("Array.Clear(alias, 0, 1);", 1)]
    [InlineData("Array.Clear(alias); Array.Fill(values, sortingParameters);", 0)]
    [InlineData("Array.Reverse(alias);", 1)]
    [InlineData("Array.Reverse(alias, 0, 1);", 0)]
    [InlineData("Array.Copy(alias, 1, values, 0, 1);", 1)]
    [InlineData("Array.Copy(new[] { SortingParameters.None }, alias, 1);", 1)]
    [InlineData("Array.Copy(values, 0, values, 1, 1);", 0)]
    [InlineData("Array.Copy(values, offset, alias, 0, 1);", 1)]
    [InlineData("Array.Copy(values, 0, alias, offset, 1);", 1)]
    public async Task Analyze_WhenCallingArrayMutators_UpdatesElementOrigins(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int offset, int count)
                {
                    var values = new[] { sortingParameters, SortingParameters.None };
                    var alias = values;
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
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

    [Theory(DisplayName = "Indexed writes retain possible earlier and later positions after filtering")]
    [InlineData("var a = items.ToArray(); a[1] = input; sortingParameters = a[0];", 1)]
    [InlineData("var a = items.ToList(); a[1] = input; sortingParameters = a[0];", 1)]
    [InlineData("var a = items.ToArray(); a[1] = input; sortingParameters = a[1];", 0)]
    [InlineData("var a = items.ToArray(); a[0] = input; sortingParameters = a[1];", 1)]
    [InlineData("var a = items.ToList(); a[1] = input; sortingParameters = a.Last();", 0)]
    [InlineData("var a = items.ToList(); a[2] = input; sortingParameters = a[1];", 1)]
    [InlineData("var a = items.ToList(); a[0] = input; sortingParameters = a[0];", 0)]
    [InlineData("var a = items.ToArray(); a[4] = input; sortingParameters = a[0];", 1)]
    [InlineData("var a = items.ToArray(); Array.Fill(a, input, 1, 1); sortingParameters = a[0];", 1)]
    public async Task Analyze_WhenAssigningAfterAFilter_PreservesOptionalPositions(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    var items = new[] { input }.Where(_ => flag).Concat(new[] { SortingParameters.None, input });
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Reversing an array retains optional positions after filtering")]
    [InlineData("Array.Reverse(values); sortingParameters = values[0];", 1)]
    [InlineData("Array.Reverse(values); sortingParameters = values.Last();", 1)]
    [InlineData("var alias = values; Array.Reverse(alias); sortingParameters = values[0];", 1)]
    [InlineData("var alias = flag ? values : new[] { input }; Array.Reverse(alias); sortingParameters = values[0];", 1)]
    [InlineData("var good = new[] { input }.Concat(new[] { input }.Where(_ => flag)).ToArray(); Array.Reverse(good); sortingParameters = good[0];", 0)]
    [InlineData("var a = new[] { input }.Where(_ => flag).Append(other).Append(input).ToArray(); Array.Reverse(a); sortingParameters = a[0];", 0)]
    [InlineData("var a = new[] { input }.Where(_ => flag).Append(other).Append(input).ToArray(); Array.Reverse(a, 0, 2); sortingParameters = a[0];", 1)]
    [InlineData("var a = new[] { input }.Where(_ => flag).Append(other).ToArray(); Array.Copy(a, values, 1); sortingParameters = values[0];", 1)]
    public async Task Analyze_WhenReversingFilteredArrays_PreservesPossibleFirstAndLastValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var values = new[] { other }.Concat(new[] { input }.Where(_ => flag)).ToArray();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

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
