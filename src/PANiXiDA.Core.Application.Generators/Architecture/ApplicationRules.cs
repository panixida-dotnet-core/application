using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Generators.Architecture;

internal static class ApplicationRules
{
    internal const string Category = "ApplicationArchitecture";
    internal const string ExpectedName = "ExpectedName";
    internal const string ExpectedNamespace = "ExpectedNamespace";
    internal const string GeneratedCode = "GeneratedCode";

    internal static ImmutableDictionary<string, string?> GeneratedProperties { get; } =
        ImmutableDictionary<string, string?>.Empty.Add(GeneratedCode, "true");

    internal static readonly DiagnosticDescriptor ValidatorVisibility = Create("PANAPP001", "Expose Application validator",
        "Validator '{0}' must be public and visible from outside the assembly");
    internal static readonly DiagnosticDescriptor SealHandler = Create("PANAPP002", "Seal Application handler",
        "Handler '{0}' must be sealed");
    internal static readonly DiagnosticDescriptor RoleSuffix = Create("PANAPP003", "Use the Application role suffix",
        "Type '{0}' must end with '{1}'");
    internal static readonly DiagnosticDescriptor ReadModelMarker = Create("PANAPP004", "Implement IReadModel",
        "Type '{0}' must implement IReadModel");
    internal static readonly DiagnosticDescriptor RecordShape = Create("PANAPP005", "Use a sealed record",
        "{0} '{1}' must be a sealed record");
    internal static readonly DiagnosticDescriptor RepositoryIdentifier = Create("PANAPP006", "Use a primitive read repository identifier",
        "Read repository '{0}' must use a primitive identifier; found '{1}'");
    internal static readonly DiagnosticDescriptor RepositoryInput = Create("PANAPP007", "Use primitive read repository inputs",
        "Parameter '{0}' in '{1}' contains unsupported input type '{2}'");
    internal static readonly DiagnosticDescriptor RepositoryResult = Create("PANAPP008", "Use a read repository result type",
        "Read repository method '{0}' must return a read model, its repository identifier, or a predicate; found '{1}' in '{2}'");
    internal static readonly DiagnosticDescriptor QueryResult = Create("PANAPP009", "Use a query handler result type",
        "Query handler '{0}' must return a read model or a Core Application type; found '{1}' in '{2}'");
    internal static readonly DiagnosticDescriptor FeatureLayout = Create("PANAPP010", "Use the Application feature layout",
        "'{0}' must be declared under {1} with a matching namespace{2}");
    internal static readonly DiagnosticDescriptor UseCaseParts = Create("PANAPP011", "Keep Application use case parts together",
        "Use case '{0}' {1}");
    internal static readonly DiagnosticDescriptor Abstractions = Create("PANAPP012", "Keep Application abstractions together",
        "'{0}' must be an interface, abstract type or delegate in Abstractions with a matching namespace and file");
    internal static readonly DiagnosticDescriptor RepositoryLocation = Create("PANAPP013", "Place read repositories in Abstractions",
        "Read repository '{0}' must be in Abstractions with a matching namespace and file");
    internal static readonly DiagnosticDescriptor RepositoryName = Create("PANAPP014", "Name read repository after its aggregate feature",
        "Read repository '{0}' must use a plural aggregate feature and a corresponding name: {1}");
    internal static readonly DiagnosticDescriptor InjectedRepositoryName = Create("PANAPP015", "Name injected read repository after its type",
        "Constructor parameter '{0}' of type '{1}' must be named '{2}'");
    internal static readonly DiagnosticDescriptor HandlerValidator = Create("PANAPP016", "Validate command and query requests",
        "Handler '{0}' requires a validator implementing IValidator<{1}> in this Application project");
    internal static readonly DiagnosticDescriptor RecordKeyword = Create("PANAPP017", "Omit class from record declarations",
        "Record '{0}' must omit the explicit 'class' keyword");
    internal static readonly DiagnosticDescriptor SealValidator = Create("PANAPP018", "Seal Application validator",
        "Validator '{0}' must be sealed");

    internal static ImmutableArray<DiagnosticDescriptor> All { get; } =
    [
        ValidatorVisibility, SealHandler, RoleSuffix, ReadModelMarker, RecordShape, RepositoryIdentifier, RepositoryInput,
        RepositoryResult, QueryResult, FeatureLayout, UseCaseParts, Abstractions, RepositoryLocation, RepositoryName,
        InjectedRepositoryName, HandlerValidator, RecordKeyword, SealValidator
    ];

    private static DiagnosticDescriptor Create(string id, string title, string message)
    {
        return new DiagnosticDescriptor(id, title, message, Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);
    }
}
