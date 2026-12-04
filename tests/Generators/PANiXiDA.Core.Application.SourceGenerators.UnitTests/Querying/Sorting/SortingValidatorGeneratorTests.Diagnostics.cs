namespace PANiXiDA.Core.Application.SourceGenerators.UnitTests.Querying.Sorting;

public sealed partial class SortingValidatorGeneratorTests
{
    [Theory(DisplayName = "Generator reports generic models instead of silently generating incomplete validators")]
    [InlineData("public record Model<T>(T Value) : IReadModel;")]
    [InlineData("public class Outer<T> { public record Model(string Name) : IReadModel; }")]
    public void Generate_WhenModelIsGeneric_ReportsDiagnostic(string source)
    {
        var result = Generate(source);

        result.GeneratedSources.ShouldBeEmpty();
        AssertError(result.Diagnostics.ShouldHaveSingleItem(), "PAPPLICATION101");
    }

    [Theory(DisplayName = "Generator reports sorting validator name collisions")]
    [InlineData("public record Model(string Name) : IReadModel; public class ModelSortingValidator { }", 1)]
    [InlineData("public class Outer { public record Model(string Name) : IReadModel; } public record Outer_Model(string Name) : IReadModel;", 2)]
    public void Generate_WhenValidatorNameIsTaken_ReportsDiagnostic(string source, int count)
    {
        var result = Generate(source);

        result.GeneratedSources.ShouldBeEmpty();
        result.Diagnostics.Length.ShouldBe(count);
        foreach (var diagnostic in result.Diagnostics)
        {
            AssertError(diagnostic, "PAPPLICATION102");
        }
    }

    [Theory(DisplayName = "Generator rejects paths that differ only by case")]
    [InlineData("public record Model(string Name, string name) : IReadModel;")]
    [InlineData("public record Nested(string Name); public record Model(Nested Department, Nested department) : IReadModel;")]
    public void Generate_WhenFieldNamesAreAmbiguous_ReportsDiagnostic(string source)
    {
        var result = Generate(source);

        result.GeneratedSources.ShouldBeEmpty();
        AssertError(result.Diagnostics.ShouldHaveSingleItem(), "PAPPLICATION103");
    }
}
