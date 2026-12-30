namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Only the exhausted operand stops when a limit precedes Concat")]
    [InlineData("First().Take(1).Concat(Next()).ToArray()", 1)]
    [InlineData("First().Take(1).Concat(Next()).First()", 0)]
    [InlineData("First().TakeWhile(x => false).Concat(Next()).First()", 1)]
    [InlineData("First().Concat(Next()).Take(1).ToArray()", 0)]
    [InlineData("First().Concat(Next()).TakeWhile(value => false).ToList()", 0)]
    [InlineData("First().Take(1).Concat(Next()).Reverse().First()", 1)]
    [InlineData("First().Take(1).Concat(Next()).Concat(Next()).Skip(1).First()", 1)]
    [InlineData("new[] { 0, 1 }.Take(1).Concat(Next()).ToList()", 1)]
    [InlineData("new[] { 0, 1 }.Concat(Next()).Take(1).ToList()", 0)]
    public async Task Analyze_WhenBoundingASequence_StopsAtTheOwningOperator(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> First()
                    {
                        yield return 0;
                    }
                    System.Collections.Generic.IEnumerable<int> Next()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Empty selections use the explicit default argument, including after filtering")]
    [InlineData("Empty().FirstOrDefault(sortingParameters)", 0)]
    [InlineData("Empty().LastOrDefault(sortingParameters)", 0)]
    [InlineData("Empty().SingleOrDefault(sortingParameters)", 0)]
    [InlineData("Empty().FirstOrDefault(SortingParameters.None)", 1)]
    [InlineData("values.FirstOrDefault(sortingParameters)", 1)]
    [InlineData("values.LastOrDefault(sortingParameters)", 1)]
    [InlineData("values.SingleOrDefault(sortingParameters)", 1)]
    [InlineData("values.Where(v => false).FirstOrDefault(sortingParameters)", 0)]
    [InlineData("values.SingleOrDefault(v => false, sortingParameters)", 0)]
    [InlineData("Empty().Concat(new[] { sortingParameters }).LastOrDefault(SortingParameters.None)", 0)]
    [InlineData("new[] { sortingParameters }.ToArray().First()", 0)]
    [InlineData("new[] { sortingParameters }.ToList().First()", 0)]
    public async Task Analyze_WhenSelectingWithAFallback_UsesTheDefaultOnlyForEmptyResults(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Empty() { yield break; }
                    var values = new[] { SortingParameters.None };
                    var sort = {{statement}};
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Nested sequences are consumed lazily and downstream operators receive the inner values")]
    [InlineData("_ = Outer().SelectMany(x => Inner(x)).ToArray();", 1)]
    [InlineData("_ = Outer().SelectMany(Inner).First();", 0)]
    [InlineData("_ = Outer().SelectMany(Inner).Last();", 1)]
    [InlineData("_ = Outer().SelectMany(x => Inner(x)).Take(1).ToArray();", 0)]
    [InlineData("_ = Outer().SelectMany(x => Inner(x).Skip(1)).First();", 1)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x)).First();", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x)).Reverse().First();", 1)]
    [InlineData("sortingParameters = Outer().SelectMany(x => new[] { sortingParameters }).Single();", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => new[] { SortingParameters.None }).Single();", 1)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x)).ToArray()[0];", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x)).ToArray()[1];", 1)]
    [InlineData("_ = Outer().SelectMany(x => Inner(x));", 0)]
    [InlineData("_ = Outer().SelectMany(x => Inner(x).Concat(Inner(x))).Last();", 1)]
    [InlineData("System.Collections.Generic.IEnumerable<SortingParameters> Repeat() { while (true) yield return sortingParameters; } sortingParameters = Repeat().Skip(1).First();", 0)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Repeat() { while (true) yield return 0; } _ = Repeat().Take(3).ToList();", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x), (x, y) => y).First();", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x), (x, y) => SortingParameters.None).First();", 1)]
    [InlineData("var pending = Outer(); pending = Outer().SelectMany(x => pending); _ = pending.ToArray();", 0)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Loop() { for (int i = 0; i < 3; i++) yield return i; } _ = Loop().ToList();", 0)]
    public async Task Analyze_WhenFlatteningIterators_ComposesTheInnerStream(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Outer() { yield return 0; }
                    System.Collections.Generic.IEnumerable<SortingParameters> Inner(int number)
                    {
                        yield return sortingParameters;
                        sortingParameters = SortingParameters.None;
                        yield return SortingParameters.None;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An outer limit is shared by all sources of a concatenated cursor")]
    [InlineData("A().Concat(B()).Take(1)", 0)]
    [InlineData("A().Concat(B()).Take(2)", 1)]
    [InlineData("A().Take(1).Concat(B())", 1)]
    [InlineData("A().Concat(B())", 1)]
    [InlineData("new[] { 0 }.Concat(B()).Take(1)", 0)]
    [InlineData("A().Concat(B()).Take(1).Where(x => false)", 0)]
    [InlineData("A().Concat(B()).Skip(1)", 1)]
    public async Task Analyze_WhenAdvancingConcatenatedSources_RespectsSharedLimits(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> A() { yield return 0; }
                    System.Collections.Generic.IEnumerable<int> B() { sortingParameters = SortingParameters.None; yield return 1; }
                    var e = {{statement}}.GetEnumerator();
                    e.MoveNext();
                    e.MoveNext();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Distinct honors the comparison policy before the next consumer")]
    [InlineData("Values().Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).First()", 1)]
    [InlineData("Values().Distinct(StringComparer.Ordinal).Skip(1).First()", 0)]
    [InlineData("Values().Distinct(external).Skip(1).First()", 1)]
    [InlineData("Values().Distinct(null).Skip(1).First()", 0)]
    [InlineData("Values().Distinct(System.Collections.Generic.EqualityComparer<string>.Default).ToList()", 1)]
    [InlineData("new[] { 0, 0 }.Distinct(System.Collections.Generic.EqualityComparer<int>.Default).ToList()", 0)]
    public async Task Analyze_WhenSupplyingAComparer_TracksKnownAndPossibleDuplicates(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.IEqualityComparer<string> external)
                {
                    System.Collections.Generic.IEnumerable<string> Values()
                    {
                        yield return "a";
                        yield return "A";
                        sortingParameters = SortingParameters.None;
                        yield return "b";
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "ThenBy buffers key selectors and preserves the primary ordering")]
    [InlineData("_ = values.OrderBy(value => 0).ThenBy(value => { sortingParameters = value; return 0; }).First();", 0)]
    [InlineData("_ = values.OrderBy(value => 0).ThenByDescending(value => { sortingParameters = value; return 0; }).First();", 0)]
    [InlineData("_ = numbers.OrderBy(x => 0).ThenBy(x => x).Select(x => { sortingParameters = values[x]; return x; }).First();", 1)]
    [InlineData("_ = numbers.OrderBy(x => x).ThenByDescending(x => x).First();", 0)]
    [InlineData("var e = values.OrderBy(value => 0).ThenBy(value => { sortingParameters = value; return 0; }).GetEnumerator(); e.MoveNext();", 0)]
    public async Task Analyze_WhenSortingOnSeveralKeys_EvaluatesEachOrderingLevel(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { SortingParameters.None, sortingParameters };
                    var numbers = new[] { 1, 0 };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Explicit SelectMany cursors publish inner elements one at a time")]
    [InlineData("var e = query.GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = query.GetEnumerator(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var e = query.GetEnumerator(); e.MoveNext(); e.MoveNext(); sortingParameters = e.Current;", 0)]
    [InlineData("using var e = query.GetEnumerator(); e.MoveNext(); sortingParameters = e.Current;", 1)]
    [InlineData("var e = query.Where(x => false).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = query.TakeWhile(x => false).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = query.Skip(1).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = Outer().SelectMany(x => Inner().Concat(Inner())).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = query.Take(1).GetEnumerator(); e.MoveNext(); e.MoveNext();", 1)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Repeat() { while (true) yield return 0; } var e = Outer().SelectMany(x => Repeat()).Where(x => false).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = Outer().SelectMany(x => Inner(), (x, y) => y).GetEnumerator(); e.MoveNext(); sortingParameters = e.Current;", 1)]
    [InlineData("var e = Outer().SelectMany(x => new[] { sortingParameters }).GetEnumerator(); e.MoveNext(); sortingParameters = e.Current;", 0)]
    [InlineData("var e = query.GetEnumerator(); e.MoveNext(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var pending = Outer(); pending = Outer().SelectMany(x => pending); var e = pending.GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Repeat() { while (true) yield return 0; } var e = Repeat().SelectMany(x => Enumerable.Empty<int>()).GetEnumerator(); e.MoveNext();", 0)]
    public async Task Analyze_WhenAdvancingANestedSequence_ResumesItsInnerCursor(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Outer() { yield return 0; }
                    System.Collections.Generic.IEnumerable<SortingParameters> Inner()
                    {
                        var saved = sortingParameters;
                        sortingParameters = SortingParameters.None;
                        yield return sortingParameters;
                        sortingParameters = saved;
                        yield return saved;
                    }
                    var query = Outer().SelectMany(x => Inner());
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Runtime counts retain both prefix effects and possible later elements")]
    [InlineData("Values().Skip(count).First()", 1)]
    [InlineData("Values().Take(count).ToList()", 1)]
    [InlineData("Values().Take(count).FirstOrDefault()", 0)]
    [InlineData("Values().Take(1).ToList()", 0)]
    [InlineData("Values().Skip(1).First()", 1)]
    [InlineData("Values().ToList()", 0)]
    public async Task Analyze_WhenBoundingASequenceAtRuntime_MergesPossibleStops(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int count)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                        sortingParameters = saved;
                        yield return 2;
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Type filters reject incompatible elements before selecting a paging value")]
    [InlineData("sortingParameters = values.OfType<SortingParameters>().First();", 0)]
    [InlineData("sortingParameters = new object[] { \"ignored\", SortingParameters.None, sortingParameters }.OfType<SortingParameters>().First();", 1)]
    [InlineData("sortingParameters = (SortingParameters)values.Skip(2).OfType<object>().First();", 0)]
    [InlineData("_ = values.OfType<IComparable>().ToList();", 0)]
    [InlineData("_ = values.Select(selector).OfType<string>().ToList();", 0)]
    [InlineData("_ = new object[] { new object() }.OfType<string>().ToList();", 0)]
    [InlineData("_ = new object[] { (long)1 }.OfType<long>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 1)]
    [InlineData("_ = new object[] { (long)1 }.OfType<int>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 0)]
    [InlineData("_ = new object[] { (long)new Number() }.OfType<long>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 1)]
    [InlineData("_ = new object[] { (long)new Number() }.OfType<Number>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 0)]
    [InlineData("_ = new object[] { (object)(string)\"abc\" }.OfType<string>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 1)]
    public async Task Analyze_WhenFilteringByType_SelectsOnlyCompatibleValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public readonly struct Number
            {
                public static implicit operator long(Number value) => 1;
            }

            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<object, object> selector)
                {
                    var values = new object[] { null!, "ignored", sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Exhausting Take on a nested cursor unwinds both enumerators")]
    [InlineData("e.Dispose();", 1)]
    [InlineData("e.MoveNext();", 1)]
    [InlineData("e.MoveNext(); e.Dispose();", 1)]
    [InlineData("_ = e.Current;", 0)]
    public async Task Analyze_WhenDisposingAfterTheLastInnerValue_RunsPendingCleanup(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Outer() { yield return 0; }
                    System.Collections.Generic.IEnumerable<int> Inner()
                    {
                        try { yield return 0; }
                        finally { sortingParameters = SortingParameters.None; }
                    }
                    var e = Outer().SelectMany(x => Inner()).Take(1).GetEnumerator();
                    e.MoveNext();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Known comparer direction changes ordering before a short-circuiting downstream callback")]
    [InlineData("OrderBy(x => x, reverse)", 0)]
    [InlineData("OrderByDescending(x => x, reverse)", 1)]
    [InlineData("OrderBy(x => 0).ThenBy(x => x, reverse)", 0)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Default)", 1)]
    [InlineData("OrderBy(x => x, null)", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => a.CompareTo(b)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => 0))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => a.CompareTo(a)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => b.CompareTo(b)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => b.CompareTo(0)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => (0).CompareTo(a)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => a.CompareTo(1)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => a.GetHashCode()))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create(CompareInts))", 1)]
    [InlineData("OrderBy(x => x, comparer)", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create(compare))", 1)]
    public async Task Analyze_WhenSupplyingAnOrderComparer_PreservesItsDirection(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                private static int CompareInts(int left, int right) => left.CompareTo(right);
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.IComparer<int> comparer, Comparison<int> compare)
                {
                    var values = new[] { 0, 1 };
                    var reverse = System.Collections.Generic.Comparer<int>.Create((a, b) => b.CompareTo(a));
                    _ = values.{{statement}}.TakeWhile(x => x != 1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Contains stops at the first equal element and preserves captured writes when it continues")]
    [InlineData("Values().Contains(0)", 0)]
    [InlineData("Values().Contains(1)", 1)]
    [InlineData("Values().Contains(2)", 1)]
    [InlineData("Values().Contains(index)", 1)]
    [InlineData("Values().Select(selector).Contains(0)", 1)]
    [InlineData("Values().Take(1).Contains(1)", 0)]
    [InlineData("Names().Contains(\"A\", StringComparer.OrdinalIgnoreCase)", 0)]
    [InlineData("Names().Contains(\"A\", StringComparer.Ordinal)", 1)]
    public async Task Analyze_WhenTestingMembership_RespectsTheEqualityPolicy(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index, Func<int, int> selector)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    System.Collections.Generic.IEnumerable<string> Names()
                    {
                        yield return "a";
                        sortingParameters = SortingParameters.None;
                        yield return "b";
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Positional terminals consume through the selected index and preserve its value")]
    [InlineData("_ = Values().ElementAt(0);", 0)]
    [InlineData("_ = Values().ElementAt(1);", 1)]
    [InlineData("_ = Values().ElementAtOrDefault(1);", 1)]
    [InlineData("_ = Values().ElementAtOrDefault(2);", 1)]
    [InlineData("_ = Values().ElementAtOrDefault(-1);", 0)]
    [InlineData("_ = Values().ElementAt(index);", 1)]
    [InlineData("sortingParameters = Values().ElementAt(0);", 0)]
    [InlineData("sortingParameters = Values().ElementAt(1);", 1)]
    [InlineData("sortingParameters = Values().ElementAt(^2);", 0)]
    [InlineData("sortingParameters = Values().ElementAt(^1);", 1)]
    [InlineData("sortingParameters = Values().ElementAtOrDefault(^3)!;", 1)]
    [InlineData("sortingParameters = Values().ElementAtOrDefault(^0)!;", 1)]
    public async Task Analyze_WhenSelectingByIndex_StopsAtTheRequestedPosition(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Values()
                    {
                        var input = sortingParameters;
                        yield return input;
                        sortingParameters = SortingParameters.None;
                        yield return SortingParameters.None;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A shared buffer is exhausted once for the entire concatenation")]
    [InlineData("_ = e.Current;", 1)]
    [InlineData("sortingParameters = input; e.MoveNext();", 0)]
    [InlineData("sortingParameters = input; e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var other = new[] { 0 }.Concat(new[] { 1 }).Reverse().Where(value => false).GetEnumerator(); other.MoveNext();", 1)]
    public async Task Analyze_WhenReadingACombinedBuffer_DoesNotReplayAnOperand(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var input = sortingParameters;
                    var e = new[] { 0 }.Concat(new[] { 1 }).Reverse().Select(x => { sortingParameters = SortingParameters.None; return x; }).GetEnumerator();
                    e.MoveNext();
                    e.MoveNext();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Aggregate terminals consume input and invoke accumulator and result callbacks in order")]
    [InlineData("_ = Values().Sum();", 1)]
    [InlineData("_ = Values().Average();", 1)]
    [InlineData("_ = Values().Min();", 1)]
    [InlineData("_ = Values().Max();", 1)]
    [InlineData("_ = Values().Aggregate((x, y) => x + y);", 1)]
    [InlineData("_ = Values().Take(1).Aggregate((x, y) => { sortingParameters = SortingParameters.None; return x; });", 0)]
    [InlineData("_ = Values().Take(1).Aggregate(0, (x, y) => { sortingParameters = SortingParameters.None; return x; });", 1)]
    [InlineData("_ = Values().Take(1).Aggregate(0, (x, y) => x, x => { sortingParameters = SortingParameters.None; return x; });", 1)]
    [InlineData("_ = Values().Take(1).Sum(x => { sortingParameters = SortingParameters.None; return x; });", 1)]
    [InlineData("sortingParameters = Values().Aggregate(input, (x, y) => x);", 0)]
    [InlineData("sortingParameters = new[] { input, SortingParameters.None }.Aggregate((x, y) => y);", 1)]
    public async Task Analyze_WhenReducingAnIterator_TracksTerminalEffects(string statement, int count)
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
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Ordering runs a comparison delegate only when it must compare elements")]
    [InlineData("new[] { 1, 0 }.OrderBy(x => x, comparer).ToArray()", 1)]
    [InlineData("new[] { 1 }.OrderBy(x => x, comparer).ToArray()", 0)]
    [InlineData("new[] { 1, 0 }.OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a,b) => { sortingParameters = SortingParameters.None; return b.CompareTo(a); })).First()", 1)]
    [InlineData("new[] { 1, 0 }.OrderBy(x => x, comparer)", 0)]
    public async Task Analyze_WhenOrderingWithASideEffect_EvaluatesTheComparer(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var comparer = System.Collections.Generic.Comparer<int>.Create((a, b) =>
                    {
                        sortingParameters = SortingParameters.None;
                        return a.CompareTo(b);
                    });
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "SelectMany enumerators own independent inner positions and frames")]
    [InlineData("second.MoveNext(); sortingParameters = second.Current;", 1)]
    [InlineData("second.MoveNext(); first.MoveNext(); sortingParameters = first.Current;", 0)]
    [InlineData("second.MoveNext(); first.Dispose(); second.MoveNext(); sortingParameters = second.Current;", 0)]
    [InlineData("first.Dispose(); second.MoveNext(); sortingParameters = second.Current;", 1)]
    public async Task Analyze_WhenAdvancingAnotherEnumerator_PreservesInnerState(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var sequence = new[] { 0 }.SelectMany(_ => new[] { SortingParameters.None, sortingParameters });
                    var first = sequence.GetEnumerator();
                    var second = sequence.GetEnumerator();
                    first.MoveNext();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Ordering elements without a key selector controls downstream short circuits")]
    [InlineData("new[] { 1, 0 }.Order()", 0)]
    [InlineData("new[] { 1 }.Select(selector).Order()", 1)]
    [InlineData("new[] { 0, 1 }.OrderDescending()", 1)]
    [InlineData("new[] { 1, 0 }.OrderDescending(System.Collections.Generic.Comparer<int>.Create((a, b) => b.CompareTo(a)))", 0)]
    [InlineData("new[] { 0, 1 }.Order().ThenByDescending(x => x)", 0)]
    public async Task Analyze_WhenOrderingByElement_UsesTheElementAsTheKey(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<int, int> selector)
                {
                    {{statement}}
                        .TakeWhile(x => x != 0)
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "OfType accepts boxed values and compatible base types without promoting numbers")]
    [InlineData("new[] { 1 }.OfType<ValueType>()", 1)]
    [InlineData("new object[] { 1 }.OfType<IComparable>()", 1)]
    [InlineData("new[] { 1 }.OfType<long>()", 0)]
    [InlineData("new[] { 1 }.OfType<int?>()", 1)]
    [InlineData("new[] { \"text\" }.OfType<object>()", 1)]
    [InlineData("new[] { DayOfWeek.Friday }.OfType<Enum>()", 1)]
    [InlineData("new[] { new System.IO.MemoryStream() }.OfType<System.IO.Stream>()", 1)]
    [InlineData("new[] { value }.OfType<int>()", 1)]
    [InlineData("new[] { value }.OfType<int?>()", 1)]
    [InlineData("new[] { value }.OfType<IComparable>()", 1)]
    [InlineData("new[] { value }.OfType<long>()", 0)]
    [InlineData("new[] { value }.OfType<string>()", 0)]
    [InlineData("new int?[] { null }.OfType<int>()", 0)]
    [InlineData("new[] { new[] { 1 } }.OfType<int[]>()", 1)]
    [InlineData("new[] { new[] { 1 } }.OfType<int>()", 0)]
    [InlineData("new[] { array }.OfType<string[]>()", 1)]
    [InlineData("new[] { array }.OfType<int[]>()", 0)]
    [InlineData("new[] { array }.OfType<object[]>()", 1)]
    [InlineData("new[] { array }.OfType<System.Collections.Generic.IEnumerable<string>>()", 1)]
    public async Task Analyze_WhenFilteringByType_UsesRuntimeCompatibility(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    int? value = 1;
                    object[] array = new string[0];
                    {{statement}}.Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "LINQ binds the source and limit by parameter after evaluating named arguments")]
    [InlineData("Enumerable.Count(predicate: _ => true, source: Values())", 1)]
    [InlineData("Enumerable.Any(predicate: _ => true, source: Values())", 0)]
    [InlineData("Enumerable.Take(count: 1, source: Values()).ToArray()", 0)]
    [InlineData("Enumerable.Skip(count: 1, source: Values()).First()", 1)]
    public async Task Analyze_WhenUsingNamedArguments_EnumeratesTheBoundSource(string statement, int count)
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
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "SequenceEqual advances both inputs only as far as the first mismatch")]
    [InlineData("Values().SequenceEqual(new[] { 0 })", 1)]
    [InlineData("new[] { 0 }.SequenceEqual(Values())", 1)]
    [InlineData("Longer().SequenceEqual(new[] { 1, 1 })", 0)]
    [InlineData("new[] { 1, 1 }.SequenceEqual(Longer())", 0)]
    [InlineData("new[] { 0 }.SequenceEqual(Longer())", 1)]
    [InlineData("Longer().SequenceEqual(new[] { 0 })", 1)]
    [InlineData("Longer().SequenceEqual(new int[0])", 0)]
    [InlineData("new int[0].SequenceEqual(Values())", 1)]
    [InlineData("new[] { unknown }.SequenceEqual(Longer())", 1)]
    [InlineData("Longer().SequenceEqual(new[] { unknown, 1 })", 1)]
    [InlineData("external.SequenceEqual(Values())", 1)]
    [InlineData("new[] { 1 }.Select(selector).SequenceEqual(Values())", 1)]
    [InlineData("Values().SequenceEqual(new[] { 1 }.Select(selector))", 1)]
    [InlineData("new[] { 0, 1 }.SequenceEqual(Longer())", 1)]
    [InlineData("new[] { \"a\" }.SequenceEqual(new[] { \"A\" }, StringComparer.OrdinalIgnoreCase)", 0)]
    public async Task Analyze_WhenComparingSequences_StopsAtTheFirstMismatch(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int unknown, int[] external, Func<int, int> selector)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return 0;
                    }
                    System.Collections.Generic.IEnumerable<int> Longer()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An unknown comparer allows both stopping and continuing SequenceEqual")]
    [InlineData("_ = Values().SequenceEqual(new[] { \"a\", \"z\" }, comparer);", 1)]
    [InlineData("_ = Values().SequenceEqual(new[] { \"a\", \"z\" }, StringComparer.Ordinal);", 0)]
    [InlineData("_ = Values().SequenceEqual(new[] { \"a\", \"z\" }, StringComparer.OrdinalIgnoreCase);", 1)]
    [InlineData("_ = Values().SequenceEqual(new[] { \"a\", \"z\" }, external);", 1)]
    public async Task Analyze_WhenComparingWithAnUnknownComparer_MergesPossibleStops(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.IEqualityComparer<string> external)
                {
                    System.Collections.Generic.IEnumerable<string> Values()
                    {
                        yield return "A";
                        sortingParameters = SortingParameters.None;
                        yield return "z";
                    }
                    var comparer = StringComparer.OrdinalIgnoreCase;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A captured parameter in a key selector is independent of the current element")]
    [InlineData("_ => key", 1)]
    [InlineData("value => value", 0)]
    [InlineData("value => key", 1)]
    public async Task Analyze_WhenOrderingByACapturedParameter_PreservesStableTies(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int key)
                {
                    _ = new[] { 1, 0 }.OrderBy({{statement}}).TakeWhile(x => x != 0)
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Single stops at the second match and disposes its enumerator")]
    [InlineData("Values().Single()", 0)]
    [InlineData("Values().SingleOrDefault()", 0)]
    [InlineData("Values().Single(x => true)", 0)]
    [InlineData("Values().SingleOrDefault(x => x != 0)", 1)]
    [InlineData("Values().Single(x => x == 1)", 1)]
    [InlineData("WithDisposal().Single()", 1)]
    [InlineData("Values().Single(x => flag)", 1)]
    public async Task Analyze_WhenFindingASecondMatch_DoesNotReadPastTheFailure(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        yield return 1;
                        sortingParameters = SortingParameters.None;
                        yield return 2;
                    }
                    System.Collections.Generic.IEnumerable<int> WithDisposal()
                    {
                        try { yield return 0; yield return 1; }
                        finally { sortingParameters = SortingParameters.None; }
                    }
                    try { _ = {{statement}}; }
                    catch (InvalidOperationException) { }
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A rejecting TakeWhile disposes both SelectMany cursors")]
    [InlineData("new[] { 0 }.SelectMany(_ => Values()).TakeWhile(_ => false)", 1)]
    [InlineData("Values().SelectMany(_ => new[] { 0 }).TakeWhile(_ => false)", 1)]
    [InlineData("new[] { 0 }.SelectMany(_ => Values()).TakeWhile(_ => true)", 0)]
    [InlineData("Values().SelectMany(_ => Values()).TakeWhile(_ => false)", 1)]
    public async Task Analyze_WhenExhaustingAFlattenedSequence_DisposesSuspendedIterators(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        try { yield return 0; }
                        finally { sortingParameters = SortingParameters.None; }
                    }
                    var e = {{statement}}.GetEnumerator();
                    e.MoveNext();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Array-backed SelectMany enumerators expose the actual inner expression")]
    [InlineData("x => x != 1", 0)]
    [InlineData("x => x == 1", 1)]
    [InlineData("x => x == 0", 0)]
    public async Task Analyze_WhenFilteringFlattenedElements_RetainsLiteralValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var e = new[] { 0 }.SelectMany(_ => new[] { 1 }).Where({{statement}})
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).GetEnumerator();
                    e.MoveNext();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Zip advances its operands together and yields only complete pairs")]
    [InlineData("one.Zip(empty, reset).ToArray()", 0)]
    [InlineData("one.Zip(one.Take(0), reset).ToArray()", 0)]
    [InlineData("empty.Zip(one, reset).ToList()", 0)]
    [InlineData("one.Zip(one, reset).ToArray()", 1)]
    [InlineData("one.Zip(empty, (a, b) => { sortingParameters = SortingParameters.None; return a; }).ToArray()", 0)]
    [InlineData("one.Zip(one, reset)", 0)]
    [InlineData("one.Zip(Values()).ToList()", 0)]
    [InlineData("Values().Zip(one).ToList()", 1)]
    [InlineData("Values().Zip(Values()).First()", 0)]
    [InlineData("one.Zip(one, empty).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray()", 0)]
    [InlineData("one.Zip(one, one).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray()", 1)]
    [InlineData("one.Concat(one).Zip(Values()).ToList()", 1)]
    [InlineData("one.Zip(one.Concat(one), reset).First()", 1)]
    [InlineData("one.Zip(one, reset).GetEnumerator().MoveNext()", 1)]
    public async Task Analyze_WhenPairingSequences_StopsAtTheShortestOperand(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 1;
                        sortingParameters = SortingParameters.None;
                        yield return 2;
                    }
                    var one = new[] { 0 };
                    var empty = new int[0];
                    Func<int, int, int> reset = (left, right) => { sortingParameters = SortingParameters.None; return left; };
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "OfType ignores null elements even if the declared reference type matches")]
    [InlineData("new[] { value }.OfType<string>()", 1)]
    [InlineData("new[] { value }.OfType<object>()", 1)]
    [InlineData("new[] { \"text\" }.OfType<string>()", 0)]
    [InlineData("new[] { new object() }.OfType<object>()", 0)]
    [InlineData("new[] { new int[0] }.OfType<int[]>()", 0)]
    [InlineData("new[] { 1 }.OfType<int>()", 0)]
    [InlineData("new[] { value, \"text\" }.OfType<string>()", 0)]
    public async Task Analyze_WhenFilteringAReferenceType_PreservesSkippedNullElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, string? value)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    {{statement}}.Select(_ => { sortingParameters = saved; return 0; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
