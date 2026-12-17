#!/bin/sh
# Starts Graxear installed from the .deb or .rpm package.
exec python3 -I -c 'import runpy, sys; sys.path.insert(0, "/usr/share/graxear"); runpy.run_module("graxear", run_name="__main__", alter_sys=True)' "$@"
