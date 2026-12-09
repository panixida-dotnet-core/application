#!/usr/bin/env bash
set -euo pipefail
api_sha=699f43cea17f4b62bf34c4dc0e27fa6af14d16e5
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
feed="$work/feed"
dotnet pack src/PANiXiDA.Core.Application/PANiXiDA.Core.Application.csproj --configuration Release --output "$feed"
package=$(find "$feed" -name 'PANiXiDA.Core.Application.*.nupkg' -print -quit)
version=$(basename "$package" .nupkg | sed 's/^PANiXiDA.Core.Application\.//')
printf 'Application package: %s\n' "$version"
git init "$work/api"
git -C "$work/api" fetch --depth=1 "https://github.com/tactical-heroes/api.git" "$api_sha"
git -C "$work/api" checkout --detach FETCH_HEAD
cd "$work/api"
test "$(git rev-parse HEAD)" = "$api_sha"
python3 - "$version" "$feed" <<'PY'
import re
import sys
from pathlib import Path
props = Path('Directory.Packages.props')
props.write_text(re.sub(r'(<PackageVersion Include="PANiXiDA.Core.Application" Version=")[^"]+', rf'\g<1>{sys.argv[1]}', props.read_text(), count=1))
targets = Path('Directory.Build.targets')
extra = '''    <PropertyGroup>
        <RestoreAdditionalProjectSources>$(RestoreAdditionalProjectSources);__FEED__</RestoreAdditionalProjectSources>
    </PropertyGroup>
    <Target Name="TrackQueryingAnalyzerInputs" BeforeTargets="CoreCompile">
        <ItemGroup>
            <_QueryingAnalyzer Include="@(Analyzer)" Condition="'%(Analyzer.Filename)%(Analyzer.Extension)' == 'PANiXiDA.Core.Application.Analyzers.dll'" />
            <_QueryingReference Include="@(ReferencePath)" Condition="'%(ReferencePath.Filename)%(ReferencePath.Extension)' == 'PANiXiDA.Core.Application.dll'" />
        </ItemGroup>
        <WriteLinesToFile File="$(IntermediateOutputPath)querying-inputs.txt"
            Lines="project=$(MSBuildProjectName);@(_QueryingAnalyzer);@(_QueryingReference)" Overwrite="true" />
    </Target>
'''
targets.write_text(targets.read_text().replace('</Project>', extra.replace('__FEED__', sys.argv[2]) + '</Project>'))
PY
solution=PANiXiDA.TacticalHeroes.slnx
dotnet restore "$solution"
dotnet build "$solution" --configuration Release --no-restore --nologo
dotnet test --project tests/PANiXiDA.TacticalHeroes.ArchitectureTests/PANiXiDA.TacticalHeroes.ArchitectureTests.csproj --configuration Release --no-build --no-restore -- --filter-class '*PaginationConventionTests'
python3 - "$version" <<'PY'
from pathlib import Path
import sys
version = sys.argv[1]
print('Release compiler inputs by production project')
for project in sorted(Path('src').rglob('*.csproj')):
    records = sorted(project.parent.glob('obj/Release/**/querying-inputs.txt'))
    if not records:
        print(f'{project.stem}: no CoreCompile record')
        continue
    lines = records[0].read_text().splitlines()
    analyzer = next((line for line in lines if line.endswith('PANiXiDA.Core.Application.Analyzers.dll')), None)
    reference = next((line for line in lines if line.endswith('PANiXiDA.Core.Application.dll')), None)
    if analyzer:
        assert version.lower() in analyzer, analyzer
    print(f'{project.stem}: analyzer={bool(analyzer)}, reference={bool(reference)}')
PY

project_prefix=src/Modules/Compendium/PANiXiDA.TacticalHeroes.Compendium
presentation="$project_prefix.Presentation"
infrastructure="$project_prefix.Infrastructure"
application_project="$project_prefix.Application"
probe='QueryingConventionProbe.cs'
write_method_probe() {
    printf 'namespace PANiXiDA.TacticalHeroes.Compendium.%s;\n\n' "$1"
    cat <<'CS'
internal static class QueryingConventionProbe
{
    internal static int Map(PaginationParameters paginationParameters, SortingParameters sortingParameters) => 0;
CS
    if [[ "$2" == invalid ]]; then
        cat <<'CS'
    internal static int WrongMethodName(PaginationParameters page, SortingParameters sortingParameters) => 0;
    internal static int MethodWithoutSorting(PaginationParameters paginationParameters) => 0;
CS
    fi
    printf '}\n'
}

write_method_probe Presentation valid > "$presentation/$probe"
dotnet build "$presentation/$(basename "$presentation").csproj" --configuration Release --no-restore --nologo
rm "$presentation/$probe"

expect_errors() {
    local project=$1 output_file=$2 diagnostic_source=$3
    shift 3
    if dotnet build "$project" --configuration Release --no-restore --nologo > "$output_file" 2>&1; then
        printf 'No diagnostics for %s\n' "$project"
        return 1
    fi
    cat "$output_file"
    for diagnostic in "$@"; do
        grep -E "$diagnostic_source.*error $diagnostic:" "$output_file" > /dev/null || return 1
    done
}

missing=0
for layer in Presentation Infrastructure; do
    project="$project_prefix.$layer"
    write_method_probe "$layer" invalid > "$project/$probe"
    if ! expect_errors "$project/$(basename "$project").csproj" "$work/$layer.log" "$probe" PAPPLICATION019 PAPPLICATION021; then
        missing=1
    fi
    rm "$project/$probe"
done

query_source="$application_project/Factions/Read/GetList/QueryingConventionProbeQuery.cs"
cat > "$query_source" <<'CS'
namespace PANiXiDA.TacticalHeroes.Compendium.Application.Factions.Read.GetList;

internal abstract class QueryingConventionProbeQuery : IQuery<Result>
{
    public PaginationParameters Page => null!;
}
CS
if ! expect_errors "$application_project/$(basename "$application_project").csproj" "$work/Application.log" "$(basename "$query_source")" PAPPLICATION020 PAPPLICATION022; then
    missing=1
fi
rm "$query_source"
git status --short --untracked-files=normal
test "$missing" = 0
