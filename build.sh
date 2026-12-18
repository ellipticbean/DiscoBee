#!/usr/bin/env bash
# Builds bin/Release/mb_DiscoBee.dll on Linux with the Roslyn C# compiler from the .NET SDK,
# against Mono's copy of the .NET Framework 4.8 reference assemblies.
#   needs: dotnet-sdk-8.0 (or newer) and mono-devel
# On Windows just run:  dotnet build -c Release
set -euo pipefail
cd "$(dirname "$0")"

REF=${REF:-/usr/lib/mono/4.8-api}
CSC=${CSC:-$( (ls -d /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll /usr/share/dotnet/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null || true) | sort -V | tail -1)}
OUT=bin/Release
mkdir -p "$OUT"

mapfile -t SOURCES < <(find . -name '*.cs' -not -path './bin/*' -not -path './obj/*' -not -path './tests/*' | sort)

dotnet "$CSC" -nologo -target:library -optimize+ -debug:embedded -deterministic \
  -langversion:7.3 -nostdlib -noconfig -warn:4 -nowarn:1591 \
  -out:"$OUT/mb_DiscoBee.dll" \
  -r:"$REF/mscorlib.dll" -r:"$REF/System.dll" -r:"$REF/System.Core.dll" \
  -r:"$REF/System.Drawing.dll" -r:"$REF/System.Windows.Forms.dll" \
  -r:"$REF/System.Net.Http.dll" -r:"$REF/System.Runtime.Serialization.dll" \
  -r:"$REF/System.Web.Extensions.dll" -r:"$REF/System.Xml.dll" -r:"$REF/System.Xml.Linq.dll" \
  "${SOURCES[@]}"

echo "Built $OUT/mb_DiscoBee.dll"
