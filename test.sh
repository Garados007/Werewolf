#!/bin/bash
# Writes the HTML test report to TestResults/ (git-ignored).
set -e
# the test projects reference the generated mode group projects
bash modes/generate-projects.sh
mkdir -p TestResults
report="$(pwd)/TestResults/test-report.html"
dotnet test --nologo --no-restore --logger:"html;LogFileName=$report"
sed -i \
    -e "s/display:none;//" \
    -e "s@$(pwd)@.@" \
    -e "s/width : 150px;/min-width : 150px;/" \
    "$report"
