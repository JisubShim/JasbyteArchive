from collections.abc import Awaitable, Callable

from fastapi import FastAPI, Request, Response
from fastapi.responses import JSONResponse
from fastapi.staticfiles import StaticFiles

from .api.health import router
from .config import API_HOST, DEV_HOST, Mode, static_root, validate_environment


def create_app(mode: Mode) -> FastAPI:
    validate_environment()
    app = FastAPI(openapi_url=None, docs_url=None, redoc_url=None)
    allowed_hosts = {API_HOST, DEV_HOST} if mode == "dev" else {API_HOST}

    @app.middleware("http")
    async def local_only(
        request: Request, call_next: Callable[[Request], Awaitable[Response]]
    ) -> Response:
        hosts = request.headers.getlist("host")
        origins = request.headers.getlist("origin")
        if (
            len(hosts) != 1
            or hosts[0] not in allowed_hosts
            or (origins and origins != [f"http://{hosts[0]}"])
        ):
            return JSONResponse(
                {"error": {"code": "FORBIDDEN", "message": "허용되지 않은 요청입니다."}},
                status_code=403,
            )
        return await call_next(request)

    app.include_router(router)

    @app.get("/api")
    @app.get("/api/{path:path}")
    async def unknown_api() -> JSONResponse:
        return JSONResponse(
            {"error": {"code": "NOT_FOUND", "message": "요청한 API를 찾을 수 없습니다."}},
            status_code=404,
        )

    if mode == "built":
        app.mount("/", StaticFiles(directory=static_root(), html=True))
    return app
