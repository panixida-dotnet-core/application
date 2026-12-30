namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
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
