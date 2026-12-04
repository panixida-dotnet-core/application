using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

namespace PANiXiDA.Core.Application.SourceGenerators.UnitTests.Querying.Sorting;

public sealed partial class SortingValidatorGeneratorTests
{
    [Fact(DisplayName = "Generator emits inherited and nested CLR paths without JSON aliases")]
    public void Generate_WhenModelHasNestedProperties_UsesScalarClrPaths()
    {
        var source = """
            namespace Example;
            public abstract record BaseModel(string Inherited) : IReadModel;
            public sealed record UserReadModel(string Name, Department? Department, Department Other) : BaseModel("base")
            {
                [System.Text.Json.Serialization.JsonPropertyName("display_name")]
                public string DisplayName { get; init; } = "";
                public new int Inherited { get; init; }
            }
            public sealed record Department(string Name, int? Number);
            """;

        var result = Generate(source);

        var generated = result.GeneratedSources.ShouldHaveSingleItem();
        generated.HintName.ShouldBe("Example.UserReadModelSortingValidator.g.cs");
        Fields(generated).ShouldBe(["Department.Name", "Department.Number", "DisplayName", "Inherited", "Name", "Other.Name", "Other.Number"]);
        generated.SourceText.ToString().ShouldContain("public sealed class UserReadModelSortingValidator");
        result.Diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Generator recognizes supported scalar types and nullable values")]
    [InlineData("bool")]
    [InlineData("char")]
    [InlineData("sbyte")]
    [InlineData("byte")]
    [InlineData("short")]
    [InlineData("ushort")]
    [InlineData("int")]
    [InlineData("uint")]
    [InlineData("long")]
    [InlineData("ulong")]
    [InlineData("float")]
    [InlineData("double")]
    [InlineData("decimal")]
    [InlineData("string")]
    [InlineData("System.Guid")]
    [InlineData("System.DateTime")]
    [InlineData("System.DateTimeOffset")]
    [InlineData("System.DateOnly")]
    [InlineData("System.TimeOnly")]
    [InlineData("System.TimeSpan")]
    [InlineData("System.DayOfWeek")]
    public void Generate_WhenPropertyIsScalar_IncludesProperty(string type)
    {
        var result = Generate($"public record Model({type} Value, {type}? Optional) : IReadModel;");

        Fields(result.GeneratedSources.ShouldHaveSingleItem()).ShouldBe(["Optional", "Value"]);
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Generator skips unreadable properties, collections, and non-scalar system types")]
    public void Generate_WhenPropertiesCannotBeSorted_ExcludesThem()
    {
        var source = """
            public record BaseModel(string Hidden, string HiddenByField);
            public record Model : BaseModel, IReadModel
            {
                public Model() : base("", "") { }
                public string Name { get; init; } = "";
                private new string Hidden { get; init; } = "";
                public new string HiddenByField = "";
                public string Restricted { private get; set; } = "";
                public string WriteOnly { set { } }
                public static string Static { get; } = "";
                public string this[int index] { get { return ""; } }
                public string[] Array { get; } = [];
                public System.Collections.Generic.List<string> List { get; } = [];
                public System.Collections.Generic.IEnumerable<string>? Enumerable { get; }
                public System.Collections.IEnumerable? NonGenericEnumerable { get; }
                public System.Collections.Generic.Dictionary<string, string> Dictionary { get; } = [];
                public System.Uri? Uri { get; }
                public System.Text.StringBuilder? Builder { get; }
                public object? Object { get; }
                public dynamic? Dynamic { get; }
            }
            """;

        var result = Generate(source);

        Fields(result.GeneratedSources.ShouldHaveSingleItem()).ShouldBe(["Name"]);
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Generator follows inherited interface properties and closed generic nested values")]
    public void Generate_WhenNestedTypeIsInterfaceOrGeneric_IncludesReadablePaths()
    {
        var result = Generate("""
            public interface IBase { string Name { get; } }
            public interface IDepartment : IBase { int Number { get; } }
            public record Value<T>(T Item);
            public abstract record Base<T>(T Inherited) : IReadModel;
            public sealed record Model(IDepartment Department, Value<int>? Value,
                PANiXiDA.Core.Application.Querying.Limiting.LimitParameters External) : Base<string>("");
            """);

        Fields(result.GeneratedSources.ShouldHaveSingleItem()).ShouldBe(["Department.Name", "Department.Number", "External.Limit", "Inherited", "Value.Item"]);
    }

    [Fact(DisplayName = "Generator includes scalar fields at recursive boundaries and stops further descent")]
    public void Generate_WhenPropertiesAreRecursive_StopsAtRepeatedTypeDefinitions()
    {
        var result = Generate("""
            public record Node(string Name, Node? Parent);
            public record Recursive<T>(string Name, Recursive<System.Collections.Generic.List<T>>? Next);
            public record Model(string Name, Model? Parent, Model? Other, Node Node, Recursive<int> Recursive) : IReadModel;
            """);

        Fields(result.GeneratedSources.ShouldHaveSingleItem()).ShouldBe(
            ["Name", "Node.Name", "Node.Parent.Name", "Other.Name", "Parent.Name", "Recursive.Name", "Recursive.Next.Name"]);
    }

    [Fact(DisplayName = "Generator includes scalar fields when a nested model refers back to the root")]
    public void Generate_WhenPropertiesFormMutualCycle_IncludesBoundaryFields()
    {
        var result = Generate("""
            public record Department(string Name, Model? Owner);
            public record Model(string Name, Department? Department, Department? Other) : IReadModel;
            """);

        Fields(result.GeneratedSources.ShouldHaveSingleItem()).ShouldBe(
            ["Department.Name", "Department.Owner.Name", "Name", "Other.Name", "Other.Owner.Name"]);
    }

    [Fact(DisplayName = "Generator updates the field set after read model properties change")]
    public void Generate_WhenPropertyIsRenamed_ReplacesSupportedPath()
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new SortingValidatorGenerator());
        driver = driver.RunGenerators(CreateCompilation("public record Model(string Name) : IReadModel;"), TestContext.Current.CancellationToken);

        driver = driver.RunGenerators(CreateCompilation("public record Model(string DisplayName) : IReadModel;"), TestContext.Current.CancellationToken);

        var result = driver.GetRunResult().Results.ShouldHaveSingleItem();
        Fields(result.GeneratedSources.ShouldHaveSingleItem()).ShouldBe(["DisplayName"]);
    }
}
