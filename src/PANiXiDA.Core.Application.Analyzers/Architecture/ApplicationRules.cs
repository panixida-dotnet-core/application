using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal static class ApplicationRules
{
    internal const string ExpectedName = "ExpectedName";
    internal const string ExpectedNamespace = "ExpectedNamespace";
    internal const string GeneratedCode = "GeneratedCode";

    internal static ImmutableDictionary<string, string?> GeneratedProperties { get; } =
        ImmutableDictionary<string, string?>.Empty.Add(GeneratedCode, "true");

    internal static readonly DiagnosticDescriptor ValidatorVisibility = Create("PAPPLICATION001", "Expose Application validator",
        "Validator '{0}' must be public and visible from outside the assembly");
    internal static readonly DiagnosticDescriptor SealHandler = Create("PAPPLICATION002", "Seal Application handler",
        "Handler '{0}' must be sealed");
    internal static readonly DiagnosticDescriptor RoleSuffix = Create("PAPPLICATION003", "Use the Application role suffix",
        "Type '{0}' must end with '{1}'");
    internal static readonly DiagnosticDescriptor ReadModelMarker = Create("PAPPLICATION004", "Implement IReadModel",
        "Type '{0}' must implement IReadModel");
    internal static readonly DiagnosticDescriptor RecordShape = Create("PAPPLICATION005", "Use a sealed record",
        "{0} '{1}' must be a sealed record");
    internal static readonly DiagnosticDescriptor RepositoryIdentifier = Create("PAPPLICATION006", "Use a primitive read repository identifier",
        "Read repository '{0}' must use a primitive identifier; found '{1}'");
    internal static readonly DiagnosticDescriptor RepositoryInput = Create("PAPPLICATION007", "Use primitive read repository inputs",
        "Parameter '{0}' in '{1}' contains unsupported input type '{2}'");
    internal static readonly DiagnosticDescriptor RepositoryResult = Create("PAPPLICATION008", "Use a read repository result type",
        "Read repository member '{0}' must return a read model, its repository identifier, or a predicate; found '{1}' in '{2}'");
    internal static readonly DiagnosticDescriptor QueryResult = Create("PAPPLICATION009", "Use a query handler result type",
        "Query handler '{0}' must return a read model or a Core Application type; found '{1}' in '{2}'");
    internal static readonly DiagnosticDescriptor FeatureLayout = Create("PAPPLICATION010", "Use the Application feature layout",
        "'{0}' must be declared under {1} with a matching namespace{2}");
    internal static readonly DiagnosticDescriptor UseCaseParts = Create("PAPPLICATION011", "Keep Application use case parts together",
        "Use case '{0}' {1}");
    internal static readonly DiagnosticDescriptor Abstractions = Create("PAPPLICATION012", "Keep Application abstractions together",
        "'{0}' must be an interface, abstract type or delegate in Abstractions with a matching namespace and file");
    internal static readonly DiagnosticDescriptor RepositoryLocation = Create("PAPPLICATION013", "Place read repositories in Abstractions",
        "Read repository '{0}' must be in Abstractions with a matching namespace and file");
    internal static readonly DiagnosticDescriptor RepositoryName = Create("PAPPLICATION014", "Name read repository after its aggregate feature",
        "Read repository '{0}' must use a plural aggregate feature and a corresponding name: {1}");
    internal static readonly DiagnosticDescriptor InjectedRepositoryName = Create("PAPPLICATION015", "Name injected read repository after its type",
        "Constructor parameter '{0}' of type '{1}' must be named '{2}'");
    internal static readonly DiagnosticDescriptor HandlerValidator = Create("PAPPLICATION016", "Validate command and query requests",
        "Handler '{0}' requires a validator implementing IValidator<{1}> in this Application project");
    internal static readonly DiagnosticDescriptor RecordKeyword = Create("PAPPLICATION017", "Omit class from record declarations",
        "Record '{0}' must omit the explicit 'class' keyword");
    internal static readonly DiagnosticDescriptor SealValidator = Create("PAPPLICATION018", "Seal Application validator",
        "Validator '{0}' must be sealed");

    internal static ImmutableArray<DiagnosticDescriptor> All { get; } =
    [
        ValidatorVisibility, SealHandler, RoleSuffix, ReadModelMarker, RecordShape, RepositoryIdentifier, RepositoryInput,
        RepositoryResult, QueryResult, FeatureLayout, UseCaseParts, Abstractions, RepositoryLocation, RepositoryName,
        InjectedRepositoryName, HandlerValidator, RecordKeyword, SealValidator
    ];

    private static DiagnosticDescriptor Create(string id, string title, string message)
    {
        return new DiagnosticDescriptor(id, title, message, ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Warning, isEnabledByDefault: true);
    }
}
