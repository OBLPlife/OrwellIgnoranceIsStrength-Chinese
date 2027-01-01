"""Build, stage or verify the supplementary image layer independently of the frozen base layer."""
import argparse
from importlib.util import module_from_spec, spec_from_file_location
import json
from pathlib import Path
import sys


LAYER = Path(__file__).resolve().parent
ENGINE = LAYER.parent
sys.path.insert(0, str(ENGINE))


def private_engine(name):
    spec = spec_from_file_location("orwell_supplement_" + name, ENGINE / (name + ".py"))
    module = module_from_spec(spec)
    spec.loader.exec_module(module)
    # Use a separate module instance so a build process can import and apply both layers.
    module.HERE = LAYER
    return module


def stage(source, staging, dry_run=False):
    if Path(staging).resolve().is_relative_to((ENGINE.parent / "steam-original").resolve()):
        raise ValueError("The Steam backup cannot be used as a staging directory.")
    return private_engine("apply_visuals").stage_images(source, staging, dry_run)


def verify(source, staging):
    checker = private_engine("verify_visuals")
    checker.records = private_engine("apply_visuals").records
    return checker.audit(source, staging)


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("mode", choices=("build", "apply", "verify"))
    ap.add_argument("--source", type=Path, default=ENGINE.parent / "steam-original/Ignorance_Data")
    ap.add_argument("--staging", type=Path)
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--previews", type=Path)
    opt = ap.parse_args()
    if opt.mode == "build":
        from poster_letters import render
        builder = private_engine("build_deltas")
        builder.render = render
        result = {"unique_deltas": len(builder.build(opt.source, LAYER / "deltas", opt.previews))}
    else:
        if opt.staging is None:
            ap.error("apply and verify require --staging")
        result = (stage(opt.source, opt.staging, opt.dry_run) if opt.mode == "apply"
                  else verify(opt.source, opt.staging))
    print(json.dumps(result, indent=2, ensure_ascii=False))
