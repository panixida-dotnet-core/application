using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

public sealed partial class SortingValidatorGenerator
{
    private const string ContainingTypeSeparator = "_";
    private const string ValidatorSuffix = "SortingValidator";

    private static IEnumerable<INamedTypeSymbol> GetContainingTypes(INamedTypeSymbol model)
    {
        for (var type = model; type is not null; type = type.ContainingType)
        {
            yield return type;
        }
    }

    internal static string GetValidatorName(INamedTypeSymbol model, Func<INamedTypeSymbol, string>? getName = null)
    {
        return string.Join(ContainingTypeSeparator, GetContainingTypes(model).Reverse().Select(getName ?? (type => type.Name))) + ValidatorSuffix;
    }

    internal static string GetQualifiedValidatorName(INamedTypeSymbol model)
    {
        return model.ContainingNamespace.IsGlobalNamespace
            ? GetValidatorName(model)
            : model.ContainingNamespace.ToDisplayString() + ApplicationMetadataNames.NamespaceSeparator + GetValidatorName(model);
    }
}
