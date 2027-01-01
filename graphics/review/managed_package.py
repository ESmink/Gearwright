"""Publish a complete decision package without disturbing the previous review on failure."""
from pathlib import Path
import shutil


def prepare(repo, review):
    root = Path(repo).resolve()/"generated"
    parent = Path(repo).resolve()/review
    if parent.parent != root or parent.resolve() != parent or not parent.name.endswith("-review"):
        raise ValueError("Expected one generated review directory")
    stage,current,old = (parent/p for p in (".current-build","current",".current-old"))
    if any(p.resolve()!=parent/p.name for p in (stage,current,old)):
        raise ValueError("Unexpected review path")
    if old.exists() and not current.exists():
        old.rename(current)
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir(parents=True)
    return stage, current, old


def publish_ready(repo, review):
    """Retry the same final rename after the user closes a Windows preview."""
    root = Path(repo).resolve()/"generated"
    parent = Path(repo).resolve()/review
    paths = [parent/p for p in (".current-build","current",".current-old")]
    if (parent.parent!=root or not parent.name.endswith("-review") or
            any(p.resolve()!=p for p in paths) or paths[2].exists()):
        raise ValueError("Unexpected submission directory")
    publish(*paths)


def publish(stage, current, old):
    if not (stage/".gearwright-review.json").is_file():
        raise ValueError("Incomplete review package")
    if old.exists():
        shutil.rmtree(old)
    if current.exists():
        current.rename(old)
    try:
        stage.rename(current)
    except OSError:
        if old.exists():
            old.rename(current)
        raise
    if old.exists():
        shutil.rmtree(old)
