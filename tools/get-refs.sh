#!/bin/sh
# Downloads Microsoft's .NET Framework 4.8 reference assemblies (compile-time only,
# never shipped; MIT licensed) into ./ref-net48 for tools/build.ps1.
set -e
cd "$(dirname "$0")/.."
curl -sSL -o refs.nupkg https://www.nuget.org/api/v2/package/Microsoft.NETFramework.ReferenceAssemblies.net48/1.0.3
mkdir -p ref-net48
unzip -joq refs.nupkg 'build/.NETFramework/v4.8/*.dll' -d ref-net48
rm refs.nupkg
echo "Reference assemblies are in ref-net48/"
