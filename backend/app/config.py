import os
from pathlib import Path
from typing import Literal

Mode = Literal["dev", "built"]
HOST = "127.0.0.1"
PORT = 8000
API_HOST = f"{HOST}:{PORT}"
DEV_HOST = f"{HOST}:4321"
REPOSITORY = Path(__file__).resolve().parents[2]


def validate_environment() -> None:
    for name, value in (("APP_HOST", HOST), ("APP_PORT", str(PORT)), ("AI_ENABLED", "false")):
        if os.getenv(name, value) != value:
            raise ValueError(f"{name} must be {value}.")


def static_root() -> Path:
    dist = REPOSITORY / "frontend" / "dist"
    if dist.resolve() != dist or not (dist / "index.html").is_file():
        raise ValueError("Missing or unsafe UI build. Run npm.cmd run build --workspace frontend.")

    def check_path(entry: Path) -> None:
        if entry.is_symlink() or entry.is_junction():
            raise ValueError("Links are not allowed in the UI build.")

    check_path(dist.parent)
    check_path(dist)
    for root, directories, files in dist.walk():
        for name in directories + files:
            check_path(root / name)
    return dist
