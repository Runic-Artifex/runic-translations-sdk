#!/usr/bin/env bash
# Installs rax-sdk's dotnet-runic tool at the rax-sdk release the Translations Editor is built on
# (RaxSdkDependencyVersion in eng/Versions.props) into a tool path, for dotnet runic package in
# .github/workflows/release-editor.yml. Usage: install-dotnet-rax.sh <tool-path>
set -euo pipefail
tools=$1
version=$(sed -n 's:.*<RaxSdkDependencyVersion>\([^<]*\)</RaxSdkDependencyVersion>.*:\1:p' eng/Versions.props)
test -n "$version"
"$(dirname "$0")/retry.sh" 3 60 dotnet tool install dotnet-runic --version "$version" --tool-path "$tools"
"$tools/dotnet-runic" --version
