namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "List mutations change the stored sequence through all of its aliases")]
    [InlineData("values.Add(other);", 1)]
    [InlineData("var alias = values; alias.Add(other);", 1)]
    [InlineData("values.Add(other); values.RemoveAt(1);", 0)]
    [InlineData("values.Add(other); values.Reverse();", 0)]
    [InlineData("values.AddRange(new[] { other });", 1)]
    [InlineData("values.Clear(); values.Add(sortingParameters);", 0)]
    [InlineData("values.Insert(1, other);", 1)]
    [InlineData("values.Insert(0, other);", 0)]
    [InlineData("values.Insert(index, other);", 1)]
    [InlineData("values.Add(other); values.RemoveAt(index);", 1)]
    [InlineData("values.Add(other); values.Reverse(0, 2);", 1)]
    [InlineData("values.Add(other); values.Sort();", 1)]
    [InlineData("values = new System.Collections.Generic.List<SortingParameters> { other, sortingParameters };", 0)]
    [InlineData("values = new System.Collections.Generic.List<SortingParameters>(values);", 0)]
    [InlineData("System.Collections.Generic.IList<SortingParameters> items = values; items.Insert(1, other);", 1)]
    [InlineData("System.Collections.Generic.ICollection<SortingParameters> items = values; items.Add(other);", 1)]
    [InlineData("_ = values.Contains(sortingParameters);", 0)]
    public async Task Analyze_WhenMutatingAMaterializedList_TracksTheResultingElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    var values = new[] { sortingParameters }.ToList();
                    var other = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, values.Last());
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "List construction and range mutation enumerate deferred arguments in source order")]
    [InlineData("values.AddRange(Added()); sortingParameters = values.Last();", 1)]
    [InlineData("values.AddRange(Added());", 1)]
    [InlineData("values.AddRange(Added().Take(1));", 0)]
    [InlineData("values.AddRange(Added().Select(x => sortingParameters).Take(1)); sortingParameters = values.Last();", 0)]
    [InlineData("values.InsertRange(0, Added()); sortingParameters = values.First();", 1)]
    [InlineData("values.InsertRange(index, Added());", 1)]
    [InlineData("values.InsertRange(3, Added());", 1)]
    [InlineData("values = new System.Collections.Generic.List<SortingParameters>(Added()); sortingParameters = values.First();", 1)]
    [InlineData("values = new System.Collections.Generic.List<SortingParameters>(Added().Take(1));", 0)]
    public async Task Analyze_WhenInsertingARange_EvaluatesTheSuppliedSequence(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    var values = new[] { sortingParameters }.ToList();
                    System.Collections.Generic.IEnumerable<SortingParameters> Added()
                    {
                        yield return SortingParameters.None;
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

    [Theory(DisplayName = "Updates through uncertain receivers retain the original contents of unselected lists")]
    [InlineData("selected.Clear(); selected.Add(sortingParameters); sortingParameters = first.Last();", 1)]
    [InlineData("selected.Clear(); selected.Add(sortingParameters); sortingParameters = second.Last();", 1)]
    [InlineData("selected.Add(sortingParameters); sortingParameters = first.Last();", 1)]
    [InlineData("selected.Reverse(); sortingParameters = first.Last();", 1)]
    [InlineData("first.Clear(); first.Add(sortingParameters); sortingParameters = first.Last();", 0)]
    public async Task Analyze_WhenMutatingAlternativeReceivers_PreservesUnmodifiedPaths(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var first = new[] { SortingParameters.None }.ToList();
                    var second = new[] { SortingParameters.None }.ToList();
                    var selected = flag ? first : second;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Repeated additions reach a stable summary without losing possible replacements")]
    [InlineData("values.Add(sortingParameters);", 0)]
    [InlineData("values.Add(SortingParameters.None);", 1)]
    [InlineData("values.AddRange(new[] { sortingParameters, SortingParameters.None });", 1)]
    [InlineData("values.Reverse();", 0)]
    public async Task Analyze_WhenAppendingInALoop_MergesTheVariableTail(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int count)
                {
                    var values = new[] { sortingParameters }.ToList();
                    for (var index = 0; index < count; index++)
                    {
                        {{statement}}
                    }
                    return new PageQuery(paginationParameters, values.Last());
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Tracked lists evaluate callbacks and preserve elements that are retained")]
    [InlineData("values.RemoveAll(x => { sortingParameters = SortingParameters.None; return false; });", 1)]
    [InlineData("var copy = new System.Collections.Generic.List<SortingParameters>(values); copy[0] = SortingParameters.None; sortingParameters = copy[0];", 1)]
    [InlineData("values[0] = SortingParameters.None; sortingParameters = values[0];", 1)]
    [InlineData("System.Collections.Generic.List<SortingParameters> copy = [sortingParameters]; copy[0] = SortingParameters.None; sortingParameters = copy[0];", 1)]
    [InlineData("values.RemoveAll(x => true); values.ForEach(x => sortingParameters = SortingParameters.None);", 0)]
    [InlineData("values.ForEach(x => sortingParameters = SortingParameters.None);", 1)]
    [InlineData("values.RemoveAll(x => false); sortingParameters = values.First();", 0)]
    [InlineData("values.Add(SortingParameters.None); values.RemoveAll(predicate); sortingParameters = values.First();", 1)]
    [InlineData("var other = new[] { input }.ToList(); var alias = flag ? values : other; alias.RemoveAll(x => false); sortingParameters = values.First();", 0)]
    public async Task Analyze_WhenRemovingListItems_ExecutesThePredicate(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, Predicate<SortingParameters> predicate)
                {
                    var values = new[] { sortingParameters }.ToList();
                    var input = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Sorting evaluates the comparison only for a range with at least two elements")]
    [InlineData("values.Sort(reset);", 1)]
    [InlineData("values.Sort((a, b) => { sortingParameters = SortingParameters.None; return a.CompareTo(b); });", 1)]
    [InlineData("values.Sort();", 0)]
    [InlineData("values.Sort(comparer);", 1)]
    [InlineData("values.Sort(comparer: comparer, count: 2, index: 0);", 1)]
    [InlineData("values.Sort(0, 1, comparer);", 0)]
    [InlineData("values.Sort(offset, 2, comparer);", 1)]
    [InlineData("values.Sort(1, count, comparer);", 0)]
    [InlineData("values.RemoveAt(0); values.Sort(reset);", 0)]
    public async Task Analyze_WhenSortingAList_AppliesCapturedWrites(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int offset, int count)
                {
                    var values = new[] { 1, 0 }.ToList();
                    Comparison<int> reset = (a, b) => { sortingParameters = SortingParameters.None; return a.CompareTo(b); };
                    var comparer = System.Collections.Generic.Comparer<int>.Create(reset);
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "RemoveAll retains element writes from a predicate that keeps the item")]
    [InlineData("values.RemoveAll(_ => { values[0] = SortingParameters.None; return false; });", 1)]
    [InlineData("values[0] = SortingParameters.None; values.RemoveAll(_ => { values[0] = sortingParameters; return false; });", 0)]
    [InlineData("values.Add(sortingParameters); values.RemoveAll(_ => { values[0] = SortingParameters.None; return false; });", 1)]
    [InlineData("var alias = values; values.RemoveAll(_ => { alias[0] = SortingParameters.None; return false; });", 1)]
    public async Task Analyze_WhenMutatingTheFilteredList_UsesUpdatedElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters }.ToList();
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Collection copies preserve optional positions when expanding their input")]
    [InlineData("var values = new System.Collections.Generic.List<SortingParameters>(source);", 1)]
    [InlineData("SortingParameters[] values = [.. source];", 1)]
    [InlineData("System.Collections.Generic.List<SortingParameters> values = [.. source];", 1)]
    [InlineData("var values = new System.Collections.Generic.List<SortingParameters>(); values.AddRange(source);", 1)]
    [InlineData("var values = new[] { sortingParameters }.ToList(); values.InsertRange(0, source);", 1)]
    [InlineData("var values = new System.Collections.Generic.List<SortingParameters>(source.ToArray());", 1)]
    [InlineData("SortingParameters[] values = [sortingParameters, .. source];", 0)]
    public async Task Analyze_WhenExpandingFilteredCollections_TracksOptionalItems(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var source = new[] { sortingParameters }.Where(_ => flag).Concat(new[] { SortingParameters.None });
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Optional list elements do not guarantee execution of their callbacks")]
    [InlineData("values.ForEach(x => sortingParameters = saved);", 1)]
    [InlineData("values.RemoveAll(x => { sortingParameters = saved; return false; });", 1)]
    [InlineData("values.RemoveAll(x => { sortingParameters = saved; return true; });", 1)]
    [InlineData("values.Add(1); values.ForEach(x => sortingParameters = saved);", 0)]
    [InlineData("values.Add(1); values.RemoveAll(x => { sortingParameters = saved; return false; });", 0)]
    public async Task Analyze_WhenVisitingAFilteredList_PreservesSkippedCallbacks(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var values = new[] { 0 }.Where(_ => flag).ToList();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Indexed list mutations consider every possible position after a filter")]
    [InlineData("values.RemoveAt(0); values.Add(SortingParameters.None);", 1)]
    [InlineData("values.RemoveAt(0); values.Add(sortingParameters);", 0)]
    [InlineData("values.RemoveRange(0, 1); values.Add(SortingParameters.None);", 1)]
    [InlineData("values.RemoveRange(0, 1); values.Add(sortingParameters);", 0)]
    [InlineData("values.RemoveRange(index, 1);", 1)]
    [InlineData("values.RemoveRange(0, index);", 1)]
    [InlineData("values.RemoveRange(4, 1);", 1)]
    [InlineData("values.RemoveRange(1, 2);", 1)]
    [InlineData("values.Insert(0, sortingParameters);", 0)]
    [InlineData("values.InsertRange(0, new[] { sortingParameters });", 0)]
    [InlineData("values.Insert(1, sortingParameters);", 1)]
    public async Task Analyze_WhenRemovingFromAFilteredList_KeepsPossibleRuntimePositions(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, int index)
                {
                    var values = new[] { SortingParameters.None }.Where(_ => flag).Concat(new[] { sortingParameters }).ToList();
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Copying an untracked collection preserves empty and nonempty possibilities")]
    [InlineData("SortingParameters[] values = [.. external, input]; sortingParameters = values[0];", 1)]
    [InlineData("SortingParameters[] values = [.. empty, input]; sortingParameters = values[0];", 0)]
    [InlineData("SortingParameters[] values = [input, .. external]; sortingParameters = values[0];", 0)]
    [InlineData("var copy = new System.Collections.Generic.List<SortingParameters>(external) { input }; sortingParameters = copy[0];", 1)]
    [InlineData("list.InsertRange(0, external); sortingParameters = list[0];", 1)]
    [InlineData("list.AddRange(external); sortingParameters = list.Last();", 1)]
    [InlineData("list.AddRange(empty); sortingParameters = list.Last();", 0)]
    [InlineData("list.AddRange(external); sortingParameters = list[0];", 0)]
    [InlineData("var first = flag ? new[] { input } : new[] { SortingParameters.None }; list.InsertRange(0, first); sortingParameters = list[0];", 1)]
    [InlineData("var first = flag ? new[] { input } : empty; list.InsertRange(0, first); sortingParameters = list[0];", 0)]
    public async Task Analyze_WhenCopyingASequence_AccountForUnknownElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, SortingParameters[] external)
                {
                    var input = sortingParameters;
                    var empty = new SortingParameters[0];
                    var list = new System.Collections.Generic.List<SortingParameters>(1) { input };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Converting a list to an array creates an independent copy")]
    [InlineData("sortingParameters = values.ToArray()[0];", 0)]
    [InlineData("values[0] = SortingParameters.None; sortingParameters = values.ToArray()[0];", 1)]
    [InlineData("var copy = values.ToArray(); values.Clear(); sortingParameters = copy[0];", 0)]
    [InlineData("var copy = values.ToArray(); copy[0] = SortingParameters.None; sortingParameters = values[0];", 0)]
    [InlineData("var copy = values.ToArray(); copy[0] = SortingParameters.None; sortingParameters = copy[0];", 1)]
    [InlineData("var alias = values; var copy = alias.ToArray(); values[0] = SortingParameters.None; sortingParameters = copy[0];", 0)]
    [InlineData("values.Add(SortingParameters.None); sortingParameters = values.ToArray().Last();", 1)]
    [InlineData("var source = new[] { sortingParameters }.Where(_ => flag).Append(SortingParameters.None).ToList(); sortingParameters = source.ToArray()[0];", 1)]
    public async Task Analyze_WhenMaterializingAListAsAnArray_KeepsAnIndependentCopy(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var values = new[] { sortingParameters }.ToList();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "List searches respect their range and stop when the predicate decides the result")]
    [InlineData("values.Exists(reset);", 1)]
    [InlineData("values.Exists(_ => { sortingParameters = SortingParameters.None; return true; });", 1)]
    [InlineData("values.TrueForAll(reset);", 1)]
    [InlineData("values.Find(reset);", 1)]
    [InlineData("values.FindLast(reset);", 1)]
    [InlineData("values.FindAll(reset);", 1)]
    [InlineData("values.FindIndex(reset);", 1)]
    [InlineData("values.FindLastIndex(reset);", 1)]
    [InlineData("values.FindIndex(1, 0, reset);", 0)]
    [InlineData("values.FindLastIndex(0, 0, reset);", 0)]
    [InlineData("values.FindLastIndex(0, reset);", 1)]
    [InlineData("values.FindIndex(1, reset);", 1)]
    [InlineData("values.Clear(); values.Exists(reset);", 0)]
    [InlineData("values.FindIndex(start, reset);", 1)]
    [InlineData("values.FindLastIndex(1, count, reset);", 1)]
    [InlineData("external.TrueForAll(reset);", 1)]
    [InlineData("values.FindAll(x => false).Exists(reset);", 0)]
    [InlineData("values.FindAll(x => true).FindLast(reset);", 1)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); sortingParameters = list.Find(_ => true)!;", 0)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); sortingParameters = list.FindLast(_ => true)!;", 1)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); sortingParameters = list.Find(_ => false)!;", 1)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.TrueForAll(x => { sortingParameters = x; return false; });", 0)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.Exists(x => { sortingParameters = x; return true; });", 0)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.Exists(x => { sortingParameters = x; return false; });", 1)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.FindLastIndex(0, x => { sortingParameters = x; return true; });", 0)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.FindIndex(1, x => { sortingParameters = x; return true; });", 1)]
    [InlineData("Array.Exists(new int[0], reset);", 0)]
    public async Task Analyze_WhenSearchingLists_ExecutesOnlyApplicablePredicates(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int start, int count, System.Collections.Generic.List<int> external)
                {
                    var values = new System.Collections.Generic.List<int> { 0, 1 };
                    var saved = sortingParameters;
                    Predicate<int> reset = x => { sortingParameters = SortingParameters.None; return true; };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "List callbacks on untracked receivers can run or be skipped")]
    [InlineData("values.ForEach(_ => sortingParameters = SortingParameters.None);", 1)]
    [InlineData("values.RemoveAll(_ => { sortingParameters = SortingParameters.None; return true; });", 1)]
    [InlineData("sortingParameters = SortingParameters.None; values.ForEach(_ => sortingParameters = input);", 1)]
    [InlineData("sortingParameters = SortingParameters.None; values.RemoveAll(_ => { sortingParameters = input; return false; });", 1)]
    [InlineData("values.ForEach(_ => sortingParameters = input);", 0)]
    [InlineData("values.RemoveAll(_ => false);", 0)]
    [InlineData("values.Add(1);", 0)]
    [InlineData("var alias = values; alias.ForEach(_ => sortingParameters = SortingParameters.None);", 1)]
    public async Task Analyze_WhenInvokingCallbacksOnAnUnknownList_PreservesBothPaths(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.List<int> values)
                {
                    var input = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Alternative list receivers execute on independent paths")]
    [InlineData("selected.ForEach(_ => sortingParameters = saved);", 1)]
    [InlineData("selected.RemoveAll(_ => { sortingParameters = saved; return true; });", 1)]
    [InlineData("selected.RemoveAll(_ => { sortingParameters = saved; return false; });", 1)]
    [InlineData("empty.Add(1); selected.ForEach(_ => sortingParameters = saved);", 0)]
    [InlineData("empty.Add(1); selected.RemoveAll(_ => { sortingParameters = saved; return true; });", 0)]
    [InlineData("sortingParameters = saved; selected.ForEach(_ => sortingParameters = SortingParameters.None);", 1)]
    public async Task Analyze_WhenChoosingAList_MergesIndependentCallbackEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var full = new System.Collections.Generic.List<int> { 1 };
                    var empty = new System.Collections.Generic.List<int>();
                    var selected = flag ? empty : full;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "CopyTo updates destination slots through list and array aliases")]
    [InlineData("values.CopyTo(destination); sortingParameters = destination[0];", 0)]
    [InlineData("values.CopyTo(destination); sortingParameters = destination[1];", 1)]
    [InlineData("var alias = destination; values.CopyTo(alias, 0); sortingParameters = destination[0];", 0)]
    [InlineData("values.CopyTo(1, destination, 1, 1); sortingParameters = destination[1];", 1)]
    [InlineData("values.CopyTo(0, destination, 0, 1); sortingParameters = destination[1];", 0)]
    [InlineData("values.CopyTo(0, destination, 0, 1); sortingParameters = destination[0];", 0)]
    [InlineData("values.CopyTo(index, destination, 0, 1); sortingParameters = destination[0];", 1)]
    [InlineData("values.CopyTo(0, destination, index, 1); sortingParameters = destination[1];", 1)]
    [InlineData("values.CopyTo(0, destination, 0, index); sortingParameters = destination[1];", 1)]
    [InlineData("new[] { input }.CopyTo(destination, 0); sortingParameters = destination[0];", 0)]
    [InlineData("external.CopyTo(destination); sortingParameters = destination[1];", 1)]
    [InlineData("new[] { input }.Where(_ => flag).ToList().CopyTo(destination); sortingParameters = destination[0];", 1)]
    [InlineData("new[] { other }.Where(_ => flag).ToList().CopyTo(destination, 1); sortingParameters = destination[1];", 1)]
    [InlineData("new[] { input }.Where(_ => flag).ToList().CopyTo(destination, 1); sortingParameters = destination[1];", 0)]
    [InlineData("\"x\".CopyTo(0, new char[1], 0, 1);", 0)]
    public async Task Analyze_WhenCopyingToAnArray_UpdatesOnlyTheDestinationRange(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index, bool flag, System.Collections.Generic.List<SortingParameters> external)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var destination = new[] { other, input };
                    var values = new[] { input, other }.ToList();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
