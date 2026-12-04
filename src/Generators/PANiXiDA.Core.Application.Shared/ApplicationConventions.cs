using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace PANiXiDA.Core.Application.Shared;

internal static class ApplicationConventions
{
    internal const string DiagnosticCategory = "PApplication";
    internal const string PublicValidatorsOption = "panixida_application.public_validators";
    internal const string CommaSeparator = ", ";
    internal const string ApplicationSuffix = ".Application";
    internal const char InterfacePrefix = 'I';

    internal static bool Enabled(AnalyzerConfigOptions options, string name)
    {
        return options.TryGetValue(name, out var value) && bool.TryParse(value, out var enabled) && enabled;
    }

    internal static bool IsPublic(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility != Accessibility.Public || current.IsFileLocal)
            {
                return false;
            }
        }

        return true;
    }

    internal static string? RepositoryParameterName(ITypeSymbol type)
    {
        var name = type.Name;
        if (name.Length == 0)
        {
            return null;
        }

        var start = type.TypeKind == TypeKind.Interface && name.Length > 1 && name[0] == InterfacePrefix && char.IsUpper(name[1]) ? 1 : 0;
        return char.ToLowerInvariant(name[start]) + name.Substring(start + 1);
    }
}
