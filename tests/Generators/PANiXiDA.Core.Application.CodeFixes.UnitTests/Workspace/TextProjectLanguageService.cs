using System.Composition;
using Microsoft.CodeAnalysis.Host;
using Microsoft.CodeAnalysis.Host.Mef;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

[ExportLanguageService(typeof(TextProjectLanguageService), LanguageName), Shared]
internal sealed class TextProjectLanguageService : ILanguageService
{
    internal const string LanguageName = "Application.Tests.Text";
}
