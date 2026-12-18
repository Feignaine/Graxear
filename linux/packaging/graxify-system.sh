#!/bin/sh
# Starts Graxify installed from the .deb or .rpm package.
exec python3 -I -c 'import runpy, sys; sys.path.insert(0, "/usr/share/graxify"); runpy.run_module("graxify", run_name="__main__", alter_sys=True)' "$@"
