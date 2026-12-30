using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Schema;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Querying.Sorting;
using PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;
using PANiXiDA.Core.ResultPattern;

namespace PANiXiDA.Core.Application.SourceGenerators.UnitTests.Enumerations;

public sealed class EnumerationGeneratorTests
{
    private const string Status = """
        [EnumerationValue("Pending", null, Id = 42)]
        [EnumerationValue("Rejected", null, Id = 93)]
        [EnumerationValue("Active", "Active user", 1, Id = 90)]
        public sealed class Status(int id, string name) : Enumeration<Status>(id, name)
        {
            public static readonly Status Pending = new(42, nameof(Pending));
            public static readonly Status Rejected = new(93, nameof(Rejected));
            public static readonly Status Active = new(90, nameof(Active));
            public static readonly string Label = "Example";
            public readonly string Description = name;
            public static Status Mutable = new(4, nameof(Mutable));
            internal static readonly Status Internal = new(5, nameof(Internal));
            private static readonly Status Hidden = new(3, nameof(Hidden));
            public static Status Default => Active;
            public static Status FromId(int id) =>
                System.Linq.Enumerable.Single(new[] { Pending, Rejected, Active }, item => item.Id == id);
            public static bool TryFromId(int id, out Status? item)
            {
                item = System.Linq.Enumerable.SingleOrDefault(new[] { Pending, Rejected, Active }, value => value.Id == id);
                return item is not null;
            }
        }
        """;

    private static readonly ImmutableArray<MetadataReference> References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
    ];

    [Fact(DisplayName = "Presentation can use generated public enums without referencing Domain")]
    public void Generate_WhenDomainContainsEnumerations_ExposesPublicNamesAndDomainIds()
    {
        var domain = Domain("Shop.Domain", $"namespace Shop.Domain.Orders {{ {Status} }}");
        var other = Domain("Other.Domain", $"namespace Other.Domain {{ {Status} }}");

        var (result, application) = Generate([domain, other]);

        result.Diagnostics.ShouldBeEmpty();
        result.GeneratedSources.Length.ShouldBe(1);
        var bytes = Emit(application);
        var assembly = Assembly.Load(bytes);
        var type = assembly.GetType("Shop.Application.Enumerations.Status", throwOnError: true)!;
        type.IsEnum.ShouldBeTrue();
        Enum.GetNames(type).ShouldBe(["Pending", "Active", "Rejected"]);
        ((int[])Enum.GetValuesAsUnderlyingType(type)).ShouldBe([42, 90, 93]);
        Enum.IsDefined(type, 0).ShouldBeFalse();
        var presentation = Compilation("Shop.Presentation", """
            using Shop.Application.Enumerations;
            public record Request(Status? Filter = null);
            public record Response(Status Status);
            """, [MetadataReference.CreateFromImage(bytes)]);
        Assembly.Load(Emit(presentation)).GetReferencedAssemblies().ShouldNotContain(reference => reference.Name == "Shop.Domain");
    }

    [Fact(DisplayName = "Generated conversions return the declared domain instance and preserve optional values")]
    public void Generate_WithDomainValues_RoundTripsById()
    {
        const string source = """
            using Shop.Application.Enumerations;
            public static class Probe
            {
                public static bool RoundTrip()
                {
                    Status? optional = null;
                    return ReferenceEquals(Status.Pending.ToDomain(), Shop.Domain.Status.Pending)
                        && Shop.Domain.Status.Rejected.ToEnum() == Status.Rejected
                        && optional?.ToDomain()?.ToEnum() is null;
                }

                public static void UnknownId() => ((Status)1).ToDomain();
                public static void UndeclaredValue() => Shop.Domain.Status.Mutable.ToEnum();
                public static void NullValue() => ((Shop.Domain.Status)null!).ToEnum();
            }
            """;

        WithProbe(Status, source, probe =>
        {
            probe.GetMethod("RoundTrip")!.CreateDelegate<Func<bool>>()().ShouldBeTrue();
            Should.Throw<InvalidOperationException>(probe.GetMethod("UnknownId")!.CreateDelegate<Action>());
            Should.Throw<InvalidOperationException>(probe.GetMethod("UndeclaredValue")!.CreateDelegate<Action>());
            Should.Throw<ArgumentNullException>(probe.GetMethod("NullValue")!.CreateDelegate<Action>());
        });
    }

    [Fact(DisplayName = "ToDomainResult returns the declared instance or a field validation error for an unknown ID")]
    public void Generate_WithDomainResults_ConvertsByIdWithoutThrowing()
    {
        var domain = Status.Replace("Status", "OrderStatus", StringComparison.Ordinal);
        const string source = """
            using PANiXiDA.Core.ResultPattern;
            using Shop.Application.Enumerations;
            public static class Probe
            {
                public static bool KnownId()
                {
                    Result<Shop.Domain.OrderStatus> result = OrderStatus.Active.ToDomainResult();
                    return result.IsSuccess && ReferenceEquals(result.Value, Shop.Domain.OrderStatus.Active);
                }

                public static Result UnknownId() => ((OrderStatus)99).ToDomainResult();
            }
            """;

        WithProbe(domain, source, probe =>
        {
            probe.GetMethod("KnownId")!.CreateDelegate<Func<bool>>()().ShouldBeTrue();
            var failure = probe.GetMethod("UnknownId")!.CreateDelegate<Func<Result>>()();

            failure.IsFailure.ShouldBeTrue();
            var error = failure.Errors.ShouldHaveSingleItem();
            error.Type.ShouldBe(ErrorType.Validation);
            error.Message.ShouldBe("Order status '99' is invalid.");
            error.Metadata[Error.FieldMetadataKey].ShouldBe("OrderStatus");
        });
    }

    private static void WithProbe(string enumeration, string source, Action<Type> verify)
    {
        var domain = Emit(Compilation("Shop.Domain", $$"""
            using PANiXiDA.Core.Domain.Enumerations;
            namespace Shop.Domain;
            {{enumeration}}
            """, []));
        var (result, application) = Generate([MetadataReference.CreateFromImage(domain)], source: source);
        result.Diagnostics.ShouldBeEmpty();
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            context.LoadFromStream(new MemoryStream(domain));
            var probe = context.LoadFromStream(new MemoryStream(Emit(application))).GetType("Probe")!;

            verify(probe);
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact(DisplayName = "Generated members retain labels and optional ranks from the compiled domain")]
    public void Generate_WithValueMetadata_AddsDisplayAttributesByFieldName()
    {
        var domain = Domain("Shop.Domain", """
            [EnumerationValue("Pending", "В \"работе\"\n", 0, Id = 22)]
            [EnumerationValue("Rejected", null, -5, Id = 33)]
            [EnumerationValue("Active", "Активный", Id = 11)]
            [EnumerationValue("Zero", null, Id = 0)]
            [EnumerationValue("Negative", null, Id = -55)]
            [EnumerationValue(null!, "Ignored")]
            [System.ComponentModel.Description("Other")]
            public sealed class Status(int id, string name) : Enumeration<Status>(id, name)
            {
                public static readonly Status Active = new(11, nameof(Active));
                public static readonly Status Pending = new(22, nameof(Pending));
                public static readonly Status Rejected = new(33, nameof(Rejected));
                public static readonly Status Zero = new(0, nameof(Zero));
                public static readonly Status Negative = new(-55, nameof(Negative));
                public static Status FromId(int id) => throw new System.NotSupportedException();
                public static bool TryFromId(int id, out Status? item) => throw new System.NotSupportedException();
            }
            """);

        var (result, application) = Generate([domain]);

        result.Diagnostics.ShouldBeEmpty();
        var assembly = Assembly.Load(Emit(application));
        var type = assembly.GetType("Shop.Application.Enumerations.Status", throwOnError: true)!;
        var active = type.GetField("Active")!.GetCustomAttribute<DisplayAttribute>().ShouldNotBeNull();
        active.Name.ShouldBe("Активный");
        active.GetOrder().ShouldBeNull();
        var pending = type.GetField("Pending")!.GetCustomAttribute<DisplayAttribute>().ShouldNotBeNull();
        pending.Name.ShouldBe("В \"работе\"\n");
        pending.GetOrder().ShouldBe(0);
        var rejected = type.GetField("Rejected")!.GetCustomAttribute<DisplayAttribute>().ShouldNotBeNull();
        rejected.Name.ShouldBeNull();
        rejected.GetOrder().ShouldBe(-5);
        type.GetField("Zero")!.GetCustomAttribute<DisplayAttribute>().ShouldBeNull();
        type.GetField("Zero")!.GetRawConstantValue().ShouldBe(0);
        type.GetField("Negative")!.GetRawConstantValue().ShouldBe(-55);
        JsonSerializer.Serialize(Enum.Parse(type, "Active"), type).ShouldBe("\"Active\"");
        var schema = JsonSerializerOptions.Default.GetJsonSchemaAsNode(type);
        schema["enum"]!.AsArray().Select(item => item!.GetValue<string>()).ShouldBe(Enum.GetNames(type));
    }

    [Fact(DisplayName = "Generated enums follow the configured root namespace even for non-identifier assembly names")]
    public void Generate_WhenProjectSpecifiesRootNamespace_UsesItForEnums()
    {
        var domain = Domain("My-Shop.Domain", Status);

        var (result, application) = Generate([domain], "My-Shop.Application", rootNamespace: "Shop.Orders");

        result.Diagnostics.ShouldBeEmpty();
        application.GetTypeByMetadataName("Shop.Orders.Enumerations.Status").ShouldNotBeNull();
    }

    [Fact(DisplayName = "Invalid namespace segments do not produce malformed source")]
    public void Generate_WhenNamespaceIsInvalid_SkipsGeneration()
    {
        var (result, _) = Generate([Domain("My-Shop.Domain", Status)], "My-Shop.Application");

        result.GeneratedSources.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Enumerations without declared values do not reserve a generated type name")]
    public void Generate_WhenAnEmptyTypeHasTheSameName_EmitsThePopulatedEnum()
    {
        var domain = Domain("Shop.Domain", $$"""
            namespace Sales { {{Status}} }
            namespace Drafts { public class Status() : Enumeration<Status>(1, "Draft"); }
            """);

        var (result, _) = Generate([domain]);

        result.Diagnostics.ShouldBeEmpty();
        result.GeneratedSources.Length.ShouldBe(1);
    }

    [Fact(DisplayName = "Sorting includes generated enums on read models in the same compilation")]
    public void Generate_WhenReadModelUsesGeneratedEnums_IncludesDirectNullableAndNestedPaths()
    {
        var domain = Domain("Shop.Domain", Status);
        var (result, application) = Generate([domain], source: """
            using PANiXiDA.Core.Application.Querying;
            using State = Shop.Application.Enumerations.Status;
            public sealed record Details(State? Payment);
            public sealed record OrderReadModel(State Status, State? Next, Details Details) : IReadModel;
            """);

        result.Diagnostics.ShouldBeEmpty();
        var assembly = Assembly.Load(Emit(application));
        var type = assembly.GetType("OrderReadModelSortingValidator", throwOnError: true)!;
        var validator = (SortingParametersValidator)Activator.CreateInstance(type)!;
        foreach (var field in new[] { "Details.Payment", "Next", "Status" })
        {
            validator.Validate(SortingParameters.Ascending(field)).IsValid.ShouldBeTrue();
        }

        validator.Validate(SortingParameters.Ascending("Details")).IsValid.ShouldBeFalse();
    }

    [Fact(DisplayName = "Generated enum JSON uses field names and rejects integer representations")]
    public void Generate_WhenSerializingEnums_RoundTripsNamesOnly()
    {
        var (_, application) = Generate([Domain("Shop.Domain", Status)]);
        var type = Assembly.Load(Emit(application)).GetType("Shop.Application.Enumerations.Status", throwOnError: true)!;

        var value = JsonSerializer.Deserialize("\"Pending\"", type);

        value.ShouldBe(Enum.Parse(type, "Pending"));
        JsonSerializer.Deserialize("\" Pending \"", type).ShouldBe(value);
        JsonSerializer.Deserialize("\"pending\"", type).ShouldBe(value);
        JsonSerializer.Deserialize("\"Active, Active\"", type).ShouldBe(Enum.Parse(type, "Active"));
        JsonSerializer.Serialize(value, type).ShouldBe("\"Pending\"");
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize("1", type));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize("\"1\"", type));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize("\"Missing\"", type));
        Should.Throw<JsonException>(() => JsonSerializer.Serialize(Enum.ToObject(type, 0), type));
    }

    [Fact(DisplayName = "Generated enum dictionary keys round trip by name")]
    public void Generate_WhenEnumIsADictionaryKey_RoundTripsNames()
    {
        var (_, application) = Generate([Domain("Shop.Domain", Status)]);
        var type = Assembly.Load(Emit(application)).GetType("Shop.Application.Enumerations.Status", throwOnError: true)!;
        var dictionary = typeof(Dictionary<,>).MakeGenericType(type, typeof(int));
        const string json = """{"Active":1}""";

        var value = JsonSerializer.Deserialize(json, dictionary);

        JsonSerializer.Serialize(value, dictionary).ShouldBe(json);
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize("""{"1":1}""", dictionary));
    }

    [Theory(DisplayName = "Generation requires the Application assembly and its matching Domain")]
    [InlineData("Shop.Presentation", "Shop.Domain")]
    [InlineData("Shop.Application.Tests", "Shop.Domain")]
    [InlineData("Shop.Application", "Other.Domain")]
    public void Generate_WhenModuleDoesNotMatch_SkipsGeneration(string application, string domain)
    {
        var (result, _) = Generate([Domain(domain, Status)], application);

        result.Diagnostics.ShouldBeEmpty();
        result.GeneratedSources.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Only public concrete self-typed enumerations with declared values are generated")]
    public void Generate_WhenDomainContainsUnrelatedTypes_SkipsThem()
    {
        var domain = Domain("Shop.Domain", """
            public class Ordinary;
            public abstract class Base : Enumeration<Base> { protected Base() : base(1, "Base") {} }
            public class Child : Base { public static readonly Child Item = new(); }
            public class Empty() : Enumeration<Empty>(1, "Empty");
            public class Outer<T> { public class Generic() : Enumeration<Generic>(1, "Item")
            {
                public static readonly Generic Item = new();
            } }
            internal class Container { public class Hidden() : Enumeration<Hidden>(1, "Item")
            {
                public static readonly Hidden Item = new();
            } }
            """);

        var (result, _) = Generate([domain]);

        result.GeneratedSources.ShouldBeEmpty();
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Nested public enumerations support indirect inheritance and escaped identifiers")]
    public void Generate_WhenNamesAreKeywords_EscapesIdentifiers()
    {
        var domain = Domain("event.Domain", """
            public abstract class Base<T>() : Enumeration<T>(1, "class") where T : Enumeration<T>;
            public static class Container
            {
                [EnumerationValue("class", null, Id = 1)]
                public sealed class @enum : Base<@enum>
                {
                    public static readonly @enum @class = new();
                    public static @enum FromId(int id) => @class;
                    public static bool TryFromId(int id, out @enum? item) => (item = @class).Id == id;
                }
            }
            """);

        var (result, application) = Generate([domain], "event.Application");

        result.Diagnostics.ShouldBeEmpty();
        var type = Assembly.Load(Emit(application)).GetType("event.Application.Enumerations.enum", throwOnError: true)!;
        Enum.GetNames(type).ShouldBe(["class"]);
    }

    [Fact(DisplayName = "Extension classes do not collide with existing or generated types")]
    public void Generate_WhenExtensionNamesAreReserved_UsesAnAvailableName()
    {
        var domain = Domain("Shop.Domain", Status + Status.Replace("Status", "StatusExtensions", StringComparison.Ordinal));

        var (result, application) = Generate([domain],
            source: "namespace Shop.Application.Enumerations; public class StatusExtensions1;");

        result.Diagnostics.ShouldBeEmpty();
        Emit(application);
    }

    [Theory(DisplayName = "Missing and ambiguous domain IDs report a diagnostic instead of assigning ordinals")]
    [InlineData("")]
    [InlineData("[EnumerationValue(\"Pending\", null)]")]
    [InlineData("[EnumerationValue(\"Pending\", null, Id = 90)]")]
    [InlineData("[EnumerationValue(\"Pending\", null, Id = 42), EnumerationValue(\"Pending\", null, Id = 41)]")]
    public void Generate_WhenMemberIdIsInvalid_ReportsDiagnostic(string metadata)
    {
        var domain = Domain("Shop.Domain", Status.Replace(
            "[EnumerationValue(\"Pending\", null, Id = 42)]", metadata, StringComparison.Ordinal));

        var (result, _) = Generate([domain]);

        result.GeneratedSources.ShouldBeEmpty();
        result.Diagnostics.ShouldHaveSingleItem().Id.ShouldBe("PAPPLICATION106");
    }

    [Theory(DisplayName = "Existing or duplicate enum type names report a diagnostic")]
    [InlineData(true)]
    [InlineData(false)]
    public void Generate_WhenTypeNameIsAmbiguous_ReportsCollision(bool existing)
    {
        var domain = Domain("Shop.Domain", $"namespace Orders {{ {Status} }}" +
            (existing ? "" : $"namespace Payments {{ {Status} }}"));
        var source = existing ? "namespace Shop.Application.Enumerations; public enum Status { Draft }" : "";

        var (result, _) = Generate([domain], source: source);

        result.GeneratedSources.ShouldBeEmpty();
        result.Diagnostics.ShouldHaveSingleItem().Id.ShouldBe("PAPPLICATION104");
    }

    [Theory(DisplayName = "Ambiguous or reserved enum members report a diagnostic")]
    [InlineData("active")]
    [InlineData("value__")]
    public void Generate_WhenFieldNameIsInvalid_ReportsInvalidValues(string name)
    {
        var domain = Domain("Shop.Domain", Status.Replace("Pending", name, StringComparison.Ordinal));

        var (result, _) = Generate([domain]);

        result.GeneratedSources.ShouldBeEmpty();
        result.Diagnostics.ShouldHaveSingleItem().Id.ShouldBe("PAPPLICATION105");
    }

    private static PortableExecutableReference Domain(string name, string source)
    {
        var domain = Compilation(name, "using PANiXiDA.Core.Domain.Enumerations;\n" + source, []);
        return MetadataReference.CreateFromImage(Emit(domain));
    }

    private static (GeneratorRunResult Result, Compilation Output) Generate(
        MetadataReference[] domains, string name = "Shop.Application", string source = "", string? rootNamespace = null)
    {
        var input = Compilation(name, source, domains);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new SortingValidatorGenerator());
        if (rootNamespace is not null)
        {
            driver = driver.WithUpdatedAnalyzerConfigOptions(new ProjectOptions(rootNamespace));
        }

        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out _, TestContext.Current.CancellationToken);
        var result = driver.GetRunResult().Results.ShouldHaveSingleItem();
        result.Exception.ShouldBeNull();
        return (result, output);
    }

    private static CSharpCompilation Compilation(string name, string source, MetadataReference[] references)
    {
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken);
        return CSharpCompilation.Create(name, [tree], References.AddRange(references),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, metadataImportOptions: MetadataImportOptions.All));
    }

    private sealed class ProjectOptions(string rootNamespace) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new GlobalProjectOptions(rootNamespace);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }

    private sealed class GlobalProjectOptions(string rootNamespace) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = rootNamespace;
            return key == "build_property.RootNamespace";
        }
    }

    private static byte[] Emit(Compilation compilation)
    {
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        result.Success.ShouldBeTrue(string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }
}
