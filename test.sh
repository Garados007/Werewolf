#!/bin/bash
# Writes the HTML test report to TestResults/ (git-ignored).
set -e
mkdir -p TestResults
report="$(pwd)/TestResults/test-report.html"
dotnet test --nologo --no-restore --logger:"html;LogFileName=$report"
sed -i \
    -e "s/display:none;//" \
    -e "s@$(pwd)@.@" \
    -e "s/width : 150px;/min-width : 150px;/" \
    "$report"
