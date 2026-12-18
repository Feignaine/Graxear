#!/bin/sh
# Starts Graxify from this folder (no installation needed).
here="$(dirname "$(readlink -f "$0")")"
exec python3 -c 'import runpy, sys; sys.path.insert(0, sys.argv.pop(1)); runpy.run_module("graxify", run_name="__main__", alter_sys=True)' "$here" "$@"
