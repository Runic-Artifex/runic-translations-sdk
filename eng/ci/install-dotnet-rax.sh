#!/usr/bin/env bash
# Installs sdk's tool, RunicArtifex.Tool (command rax), at the sdk release the Translations Editor is built on
# (RaxSdkDependencyVersion in eng/Versions.props) into a tool path, for dotnet rax package in
# .github/workflows/release-editor.yml. Usage: install-dotnet-rax.sh <tool-path>
set -euo pipefail
tools=$1
version=$(sed -n 's:.*<RaxSdkDependencyVersion>\([^<]*\)</RaxSdkDependencyVersion>.*:\1:p' eng/Versions.props)
test -n "$version"
"$(dirname "$0")/retry.sh" 3 60 dotnet tool install RunicArtifex.Tool --version "$version" --tool-path "$tools"
"$tools/rax" --version
