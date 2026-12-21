from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from app import config
from app.main import create_app

HEALTH = "/api/v1/health"
ORIGIN = "http://127.0.0.1:8000"


@pytest.fixture(autouse=True)
def isolated_settings(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(config, "REPOSITORY", tmp_path)
    for name in ("APP_HOST", "APP_PORT", "AI_ENABLED"):
        monkeypatch.delenv(name, raising=False)
    monkeypatch.setenv("ARCHIVE_DATA_DIR", str(tmp_path / "unused"))


def test_health_without_build_or_data(tmp_path: Path) -> None:
    with TestClient(create_app("dev"), base_url=ORIGIN) as client:
        result = client.get(HEALTH)
        assert result.status_code == 200
        assert result.headers["content-type"] == "application/json"
        assert result.json() == {"status": "ok"}
        assert "access-control-allow-origin" not in result.headers
        dev = f"http://{config.DEV_HOST}"
        assert client.get(dev + HEALTH, headers={"origin": dev}).status_code == 200
    assert not (tmp_path / "unused").exists()


@pytest.mark.parametrize("headers", [
    [("Host", "outside.invalid")],
    [("Host", config.API_HOST), ("Host", config.API_HOST)],
    [("Origin", "null")],
    [("Origin", "http://outside.invalid")],
    [("Origin", f"http://{config.DEV_HOST}")],
    [("Origin", ORIGIN), ("Origin", ORIGIN)],
])
def test_rejects_untrusted_requests(headers: list[tuple[str, str]]) -> None:
    with TestClient(create_app("dev"), base_url=ORIGIN) as client:
        assert client.get(HEALTH, headers=headers).status_code == 403


def test_built_ui_cannot_shadow_api(tmp_path: Path) -> None:
    with pytest.raises(ValueError, match="npm.cmd run build"):
        create_app("built")

    dist = tmp_path / "frontend" / "dist"
    (dist / "api").mkdir(parents=True)
    (dist / "index.html").write_text("home")
    (dist / "api" / "unknown").write_text("must not be served")
    with TestClient(create_app("built"), base_url=ORIGIN) as client:
        assert client.get("/").text == "home"
        for path in ("/api", "/api/unknown"):
            result = client.get(path)
            assert result.status_code == 404
            assert result.json()["error"]["code"] == "NOT_FOUND"
        assert client.get(f"http://{config.DEV_HOST}/").status_code == 403
