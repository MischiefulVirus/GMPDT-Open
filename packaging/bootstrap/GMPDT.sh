#!/bin/sh
# SPDX-License-Identifier: GPL-3.0-or-later
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$(readlink -f -- "$0")")" && pwd -P)
if [ ! -x "$root/runtime/dotnet" ] || [ ! -x "$root/app/GMPDT" ]; then
    printf '%s\n' 'Extract the entire GMPDT download before running its launcher.' >&2
    exit 1
fi
export DOTNET_ROOT="$root/runtime" DOTNET_ROOT_X64="$root/runtime"
exec "$root/app/GMPDT" "$@"
