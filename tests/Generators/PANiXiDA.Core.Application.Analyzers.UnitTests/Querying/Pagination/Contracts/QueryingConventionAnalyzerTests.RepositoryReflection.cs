using System.Reflection;
using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Application.Persistence;
using PANiXiDA.Core.Application.Querying.Pagination;
using PANiXiDA.Core.ResultPattern;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private static string[] ReflectUnpairedReadRepositories(Compilation compilation)
    {
        using var stream = new MemoryStream();
        compilation.Emit(stream, cancellationToken: ApplicationWorkspace.CancellationToken).Success.ShouldBeTrue();
        return
        [
            .. Assembly.Load(stream.ToArray()).GetTypes()
                .Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                    && type.GetInterfaces().Append(type).Any(contract => contract.IsGenericType
                        && contract.GetGenericTypeDefinition() == typeof(IReadRepository<>)))
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                .Where(method => (method.IsPublic || method.IsPrivate && method.IsFinal) && !method.IsSpecialName
                    && !method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
                .Where(method => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(PaginationParameters))
                    != IsReflectedPaginationResult(method.ReturnType))
                .Select(method => method.Name.Split('.').Last()).Order(StringComparer.Ordinal)
        ];
    }

    private static bool IsReflectedPaginationResult(Type type)
    {
        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(PaginationResult<>)
            || ((definition == typeof(Task<>) || definition == typeof(ValueTask<>) || definition == typeof(Result<>))
                && IsReflectedPaginationResult(type.GetGenericArguments()[0]));
    }
}
