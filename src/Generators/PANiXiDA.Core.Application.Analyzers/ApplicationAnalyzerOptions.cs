using Microsoft.CodeAnalysis.Diagnostics;

namespace PANiXiDA.Core.Application.Analyzers;

internal static class ApplicationAnalyzerOptions
{
    private const string IsTestProjectProperty = "build_property.IsTestProject";
    private const string IsTestingPlatformApplicationProperty = "build_property.IsTestingPlatformApplication";
    private const string TrueValue = "true";

    internal static bool IsTestProject(AnalyzerOptions options)
    {
        var globalOptions = options.AnalyzerConfigOptionsProvider.GlobalOptions;
        return IsEnabled(globalOptions, IsTestProjectProperty) || IsEnabled(globalOptions, IsTestingPlatformApplicationProperty);
    }

    private static bool IsEnabled(AnalyzerConfigOptions options, string property)
    {
        return options.TryGetValue(property, out var value) && string.Equals(value, TrueValue, StringComparison.OrdinalIgnoreCase);
    }
}
