import argparse

import uvicorn

from .config import HOST, PORT
from .main import create_app


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--mode", choices=("dev", "built"), required=True)
    args = parser.parse_args()
    try:
        app = create_app(args.mode)
    except ValueError as error:
        parser.error(str(error))

    uvicorn.run(app, host=HOST, port=PORT, proxy_headers=False, access_log=False)


if __name__ == "__main__":
    main()
