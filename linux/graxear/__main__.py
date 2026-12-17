import sys

if "--version" in sys.argv[1:]:
    from . import VERSION
    print("Graxear " + VERSION)
    sys.exit(0)

from .check import missing, report  # noqa: E402

problem = missing()
if problem:
    sys.exit(report(problem))

from .app import main  # noqa: E402

sys.exit(main(sys.argv))
