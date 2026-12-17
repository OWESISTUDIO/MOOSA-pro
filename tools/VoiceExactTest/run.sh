#!/bin/bash
# VoiceExactTest chalao: FAISAL ki voice file(s) par software
# wala exact rasta. Misal:
#   ./run.sh ~/workspace/user/files/upload.mp3
#   ./run.sh --wholesale file1.ogg file2.mp3
set -e
cd "$(dirname "$0")"
DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
exec "$DOTNET" run -c Release -- "$@"
