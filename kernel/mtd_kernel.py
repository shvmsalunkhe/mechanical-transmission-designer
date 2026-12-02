"""Frozen entry point for the MTD CAD kernel.

  mtd-kernel.exe                 read one JSON job on stdin, print one JSON line (step_service)
  mtd-kernel.exe check FILES...  import STEP files back and report (check_step)
  mtd-kernel.exe version         print versions
The kernel scripts themselves are the unchanged v2 files in ../../v2/cq.
"""
import sys


def run() -> int:
    args = sys.argv[1:]
    if args and args[0] == "check":
        import check_step
        return check_step.main(args[1:])
    if args and args[0] == "version":
        import json, cadquery, OCP
        print(json.dumps({"kernel": "mtd-kernel", "cadquery": cadquery.__version__,
                          "ocp": getattr(OCP, "__version__", "?"), "python": sys.version.split()[0]}))
        return 0
    import step_service
    return step_service.main()


if __name__ == "__main__":
    sys.exit(run())
