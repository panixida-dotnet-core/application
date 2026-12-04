using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace PANiXiDA.Core.Application;

internal static class ApplicationConventions
{
    internal const string DiagnosticCategory = "PApplication";
    internal const string CoreAssembly = "PANiXiDA.Core.Application";
    internal const string ReadModelName = CoreAssembly + ".Querying.IReadModel";
    internal const string PublicValidatorsOption = "panixida_application.public_validators";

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
}
