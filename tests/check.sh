#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build
compiler=(mcs -langversion:5 -warnaserror+ -r:System.Xml.dll,System.Runtime.Serialization.dll)
core=(src/01-Plan.cs src/02-Webhook.cs)
"${compiler[@]}" -out:build/Claim.exe "${core[@]}" tests/Claim.cs
python3 tests/process.py
"${compiler[@]}" -r:System.Security.dll,System.Windows.Forms.dll,System.Drawing.dll \
  -out:build/Flow.exe "${core[@]}" src/0[345]*.cs tests/FlowTests.cs
mono build/Flow.exe
