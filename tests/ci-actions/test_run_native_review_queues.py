"""Exercise ChatBot's disposable Dapr/Redis native review queue runner."""

from http.server import BaseHTTPRequestHandler, HTTPServer
import io
import json
import os
from pathlib import Path
import runpy
import subprocess
import tarfile
import tempfile
import threading
import unittest
from unittest.mock import patch

REPO_ROOT = Path(__file__).resolve().parents[2]
RUNNER = runpy.run_path(str(REPO_ROOT / ".github/actions/after-unit-tests/run-native-review-queues.py"))


class RunNativeReviewQueuesTests(unittest.TestCase):
    def test_builds_components_tar_with_expected_modes_and_redis_host(self):
        raw = RUNNER["build_components_archive"]("chatbot-review-abc-redis")
        with tarfile.open(fileobj=io.BytesIO(raw), mode="r") as archive:
            names = archive.getnames()
            self.assertEqual(names, ["components", "components/store.yaml"])
            self.assertEqual(archive.getmember("components").mode, 0o755)
            store = archive.getmember("components/store.yaml")
            self.assertEqual(store.mode, 0o644)
            content = archive.extractfile(store).read().decode("utf-8")
            self.assertIn('value: "chatbot-review-abc-redis:6379"', content)

    def test_starts_disposable_stack_runs_whole_project_and_cleans_up(self):
        recorded: list[tuple[str, str]] = []

        class HealthHandler(BaseHTTPRequestHandler):
            def do_GET(self):  # noqa: N802
                if self.path == "/v1.0/healthz/outbound":
                    self.send_response(204)
                    self.end_headers()
                    return
                self.send_response(404)
                self.end_headers()

            def log_message(self, format, *args):  # noqa: A002
                pass

        health_server = HTTPServer(("127.0.0.1", 0), HealthHandler)
        health_port = health_server.server_port
        health_thread = threading.Thread(target=health_server.serve_forever, daemon=True)
        health_thread.start()

        class DockerHandler(BaseHTTPRequestHandler):
            def do_GET(self):  # noqa: N802
                recorded.append(("GET", self.path))
                if self.path.startswith("/images/"):
                    self.send_response(200)
                    self.send_header("Content-Type", "application/json")
                    self.end_headers()
                    self.wfile.write(b"{}")
                    return
                if self.path == "/containers/dapr-id/json":
                    payload = json.dumps({
                        "NetworkSettings": {
                            "Ports": {
                                "3500/tcp": [{"HostIp": "127.0.0.1", "HostPort": str(health_port)}],
                                "50001/tcp": [{"HostIp": "127.0.0.1", "HostPort": "50099"}],
                            },
                        },
                    }).encode("utf-8")
                    self.send_response(200)
                    self.send_header("Content-Type", "application/json")
                    self.end_headers()
                    self.wfile.write(payload)
                    return
                self.send_response(404)
                self.end_headers()

            def do_POST(self):  # noqa: N802
                length = int(self.headers.get("Content-Length", "0"))
                _ = self.rfile.read(length) if length else b""
                recorded.append(("POST", self.path))
                if self.path == "/networks/create":
                    self.send_response(201)
                    self.end_headers()
                    self.wfile.write(b'{"Id":"net-id"}')
                    return
                if self.path.startswith("/containers/create?name=") and self.path.endswith("-redis"):
                    self.send_response(201)
                    self.end_headers()
                    self.wfile.write(b'{"Id":"redis-id"}')
                    return
                if self.path.startswith("/containers/create?name=") and self.path.endswith("-dapr"):
                    self.send_response(201)
                    self.end_headers()
                    self.wfile.write(b'{"Id":"dapr-id"}')
                    return
                if self.path.endswith("/start"):
                    self.send_response(204)
                    self.end_headers()
                    return
                self.send_response(404)
                self.end_headers()

            def do_PUT(self):  # noqa: N802
                length = int(self.headers.get("Content-Length", "0"))
                _ = self.rfile.read(length) if length else b""
                recorded.append(("PUT", self.path))
                self.send_response(200)
                self.end_headers()

            def do_DELETE(self):  # noqa: N802
                recorded.append(("DELETE", self.path))
                self.send_response(204)
                self.end_headers()

            def log_message(self, format, *args):  # noqa: A002
                pass

        docker_server = HTTPServer(("127.0.0.1", 0), DockerHandler)
        docker_port = docker_server.server_port
        docker_thread = threading.Thread(target=docker_server.serve_forever, daemon=True)
        docker_thread.start()

        try:
            with (
                patch.dict(os.environ, {"DOCKER_HOST": f"tcp://127.0.0.1:{docker_port}"}, clear=True),
                patch("subprocess.run", return_value=subprocess.CompletedProcess([], 0)) as run,
            ):
                RUNNER["main"]()

            self.assertEqual(run.call_count, 1)
            argv = run.call_args.args[0]
            self.assertEqual(argv[:3], ["dotnet", "test", "--project"])
            self.assertIn("Hexalith.ChatBot.NativeReviewQueue.IntegrationTests.csproj", argv[3])
            self.assertEqual(
                run.call_args.kwargs["env"]["HEXALITH_CHATBOT_TEST_DAPR_GRPC_ENDPOINT"],
                "http://127.0.0.1:50099",
            )
            deleted = [path for method, path in recorded if method == "DELETE"]
            self.assertEqual(len(deleted), 3)
            self.assertTrue(any(path.endswith("-dapr?force=true") for path in deleted))
            self.assertTrue(any(path.endswith("-redis?force=true") for path in deleted))
            self.assertTrue(any(path.startswith("/networks/") for path in deleted))
        finally:
            docker_server.shutdown()
            docker_server.server_close()
            health_server.shutdown()
            health_server.server_close()

    def test_reuses_existing_endpoint_without_touching_docker(self):
        with (
            patch.dict(os.environ, {"HEXALITH_CHATBOT_TEST_DAPR_GRPC_ENDPOINT": "http://127.0.0.1:50001"}, clear=True),
            patch("subprocess.run", return_value=subprocess.CompletedProcess([], 0)) as run,
        ):
            RUNNER["main"]()
        self.assertEqual(run.call_count, 1)
        self.assertEqual(
            run.call_args.kwargs["env"]["HEXALITH_CHATBOT_TEST_DAPR_GRPC_ENDPOINT"],
            "http://127.0.0.1:50001",
        )


if __name__ == "__main__":
    unittest.main()
