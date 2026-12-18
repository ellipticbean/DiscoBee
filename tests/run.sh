#!/usr/bin/env bash
# Compiles the plugin sources together with tests/SmokeTests.cs and runs them on Mono.
set -euo pipefail
cd "$(dirname "$0")/.."
REF=${REF:-/usr/lib/mono/4.8-api}
CSC=${CSC:-$( (ls -d /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll /usr/share/dotnet/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null || true) | sort -V | tail -1)}
mkdir -p bin/Tests
mapfile -t SOURCES < <(find . -name '*.cs' -not -path './bin/*' -not -path './obj/*' | sort)
dotnet "$CSC" -nologo -target:exe -debug:portable -langversion:7.3 -nostdlib -noconfig -nowarn:1591 \
  -out:bin/Tests/DiscoBee.Tests.exe \
  -r:"$REF/mscorlib.dll" -r:"$REF/System.dll" -r:"$REF/System.Core.dll" \
  -r:"$REF/System.Drawing.dll" -r:"$REF/System.Windows.Forms.dll" \
  -r:"$REF/System.Net.Http.dll" -r:"$REF/System.Runtime.Serialization.dll" \
  -r:"$REF/System.Web.Extensions.dll" -r:"$REF/System.Xml.dll" -r:"$REF/System.Xml.Linq.dll" \
  "${SOURCES[@]}"
mono --debug bin/Tests/DiscoBee.Tests.exe
