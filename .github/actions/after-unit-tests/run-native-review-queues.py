"""Run ChatBot native review queue integration tests against a disposable Dapr state store."""

from __future__ import annotations

import http.client
import io
import json
import os
import secrets
import socket
import subprocess
import tarfile
import time
import urllib.error
import urllib.parse
import urllib.request

REDIS_IMAGE = "redis:7-alpine"
DAPR_IMAGE = "daprio/daprd:1.19.3"
DEFAULT_DOCKER_HOST = "unix:///var/run/docker.sock"


class UnixHTTPConnection(http.client.HTTPConnection):
    """HTTP/1.1 connection over a local Docker Engine Unix domain socket."""

    def __init__(self, socket_path: str, timeout: float = 30.0) -> None:
        super().__init__("localhost", timeout=timeout)
        self._socket_path = socket_path

    def connect(self) -> None:
        sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        sock.settimeout(self.timeout)
        sock.connect(self._socket_path)
        self.sock = sock


def resolve_docker_host() -> str:
    """Resolve the active Docker daemon endpoint from DOCKER_HOST or docker context."""
    configured = os.environ.get("DOCKER_HOST")
    if configured:
        return configured
    probe = subprocess.run(
        ["docker", "context", "inspect", "--format", "{{.Endpoints.docker.Host}}"],
        check=False,
        capture_output=True,
        text=True,
        timeout=15,
    )
    endpoint = probe.stdout.strip() if probe.returncode == 0 else ""
    return endpoint or DEFAULT_DOCKER_HOST


def docker_request(
    docker_host: str,
    method: str,
    path: str,
    *,
    body: bytes | None = None,
    content_type: str | None = None,
    timeout: float = 60.0,
) -> tuple[int, bytes]:
    """Send one HTTP request to the local Docker Engine API."""
    parsed = urllib.parse.urlsplit(docker_host)
    if parsed.scheme == "unix":
        connection: http.client.HTTPConnection = UnixHTTPConnection(parsed.path, timeout=timeout)
    elif parsed.scheme in {"tcp", "http"}:
        host = parsed.hostname or "127.0.0.1"
        port = parsed.port or 2375
        connection = http.client.HTTPConnection(host, port, timeout=timeout)
    else:
        raise ValueError(f"Unsupported Docker host scheme: {docker_host}")

    headers: dict[str, str] = {}
    if content_type is not None:
        headers["Content-Type"] = content_type
    try:
        connection.request(method, path, body=body, headers=headers)
        response = connection.getresponse()
        payload = response.read()
        return response.status, payload
    finally:
        connection.close()


def docker_json(
    docker_host: str,
    method: str,
    path: str,
    payload: object | None = None,
    *,
    expected: tuple[int, ...] = (200, 201, 204),
    timeout: float = 60.0,
) -> object:
    """Issue a JSON Docker Engine API request and assert its status code."""
    encoded = None if payload is None else json.dumps(payload).encode("utf-8")
    status, response_body = docker_request(
        docker_host,
        method,
        path,
        body=encoded,
        content_type="application/json" if encoded is not None else None,
        timeout=timeout,
    )
    if status not in expected:
        detail = response_body.decode("utf-8", errors="replace").strip()
        raise RuntimeError(f"Docker API {method} {path} failed with HTTP {status}: {detail}")
    if not response_body:
        return None
    return json.loads(response_body.decode("utf-8"))


def ensure_image(docker_host: str, image: str) -> None:
    """Pull an image through the Docker Engine API only when absent locally."""
    encoded_ref = urllib.parse.quote(image, safe="")
    status, _ = docker_request(docker_host, "GET", f"/images/{encoded_ref}/json", timeout=30.0)
    if status == 200:
        return
    repository, _, tag = image.partition(":")
    query = urllib.parse.urlencode({"fromImage": repository, "tag": tag or "latest"})
    pull_status, pull_body = docker_request(docker_host, "POST", f"/images/create?{query}", timeout=300.0)
    if pull_status != 200:
        detail = pull_body.decode("utf-8", errors="replace").strip()
        raise RuntimeError(f"Docker image pull failed for {image} (HTTP {pull_status}): {detail}")


def build_components_archive(redis_host: str) -> bytes:
    """Build an in-memory tar archive containing components/store.yaml."""
    store_yaml = (
        "apiVersion: dapr.io/v1alpha1\n"
        "kind: Component\n"
        "metadata:\n"
        "  name: chatbot-statestore\n"
        "spec:\n"
        "  type: state.redis\n"
        "  version: v1\n"
        "  metadata:\n"
        "    - name: redisHost\n"
        f'      value: "{redis_host}:6379"\n'
    ).encode("utf-8")
    buffer = io.BytesIO()
    with tarfile.open(fileobj=buffer, mode="w") as archive:
        directory = tarfile.TarInfo("components")
        directory.type = tarfile.DIRTYPE
        directory.mode = 0o755
        archive.addfile(directory)

        entry = tarfile.TarInfo("components/store.yaml")
        entry.size = len(store_yaml)
        entry.mode = 0o644
        archive.addfile(entry, io.BytesIO(store_yaml))
    return buffer.getvalue()


def extract_host_port(container_info: object, container_port: str) -> str:
    """Extract the published host:port binding for one container port."""
    if not isinstance(container_info, dict):
        raise RuntimeError("Docker container inspect did not return an object")
    ports = container_info.get("NetworkSettings", {}).get("Ports", {})
    bindings = ports.get(container_port) if isinstance(ports, dict) else None
    if not isinstance(bindings, list) or not bindings:
        raise RuntimeError(f"Docker container did not expose port {container_port}")
    host_ip = bindings[0].get("HostIp") or "127.0.0.1"
    host_port = bindings[0].get("HostPort")
    if not host_port:
        raise RuntimeError(f"Docker container exposed an empty host port for {container_port}")
    return f"{host_ip}:{host_port}"


def wait_for_dapr_health(http_address: str, *, retries: int = 30, delay_seconds: float = 1.0) -> None:
    """Poll the disposable Dapr sidecar outbound health endpoint until healthy."""
    url = f"http://{http_address}/v1.0/healthz/outbound"
    last_error: Exception | None = None
    for attempt in range(retries):
        try:
            with urllib.request.urlopen(url, timeout=5.0) as response:
                if 200 <= response.status < 300:
                    return
                last_error = RuntimeError(f"Dapr health endpoint returned HTTP {response.status}")
        except (urllib.error.URLError, OSError) as error:
            last_error = error
        if attempt + 1 < retries:
            time.sleep(delay_seconds)
    raise RuntimeError(f"Disposable Dapr sidecar did not become healthy at {url}: {last_error}")


def cleanup_disposable_stack(docker_host: str, instance: str) -> None:
    """Force-remove the disposable Dapr and Redis containers and their network."""
    for name in (f"{instance}-dapr", f"{instance}-redis"):
        try:
            docker_request(docker_host, "DELETE", f"/containers/{name}?force=true", timeout=30.0)
        except OSError:
            pass
    try:
        docker_request(docker_host, "DELETE", f"/networks/{instance}", timeout=30.0)
    except OSError:
        pass


def start_disposable_stack(docker_host: str, instance: str) -> str:
    """Create the disposable Redis and Dapr containers and return the gRPC endpoint URL."""
    ensure_image(docker_host, REDIS_IMAGE)
    ensure_image(docker_host, DAPR_IMAGE)

    docker_json(docker_host, "POST", "/networks/create", {"Name": instance}, expected=(201,))

    redis_name = f"{instance}-redis"
    redis_created = docker_json(
        docker_host,
        "POST",
        f"/containers/create?name={redis_name}",
        {
            "Image": REDIS_IMAGE,
            "HostConfig": {"NetworkMode": instance},
        },
        expected=(201,),
    )
    if not isinstance(redis_created, dict) or not isinstance(redis_created.get("Id"), str):
        raise RuntimeError("Docker did not return a container ID for disposable Redis")
    docker_json(docker_host, "POST", f"/containers/{redis_created['Id']}/start", expected=(204, 304))

    dapr_name = f"{instance}-dapr"
    dapr_created = docker_json(
        docker_host,
        "POST",
        f"/containers/create?name={dapr_name}",
        {
            "Image": DAPR_IMAGE,
            "Cmd": [
                "./daprd",
                "--app-id",
                "chatbot",
                "--dapr-listen-addresses",
                "0.0.0.0",
                "--resources-path",
                "/components",
            ],
            "ExposedPorts": {"3500/tcp": {}, "50001/tcp": {}},
            "HostConfig": {
                "NetworkMode": instance,
                "PortBindings": {
                    "3500/tcp": [{"HostIp": "127.0.0.1", "HostPort": ""}],
                    "50001/tcp": [{"HostIp": "127.0.0.1", "HostPort": ""}],
                },
            },
        },
        expected=(201,),
    )
    if not isinstance(dapr_created, dict) or not isinstance(dapr_created.get("Id"), str):
        raise RuntimeError("Docker did not return a container ID for disposable Dapr")
    dapr_id = dapr_created["Id"]

    archive_status, archive_body = docker_request(
        docker_host,
        "PUT",
        f"/containers/{dapr_id}/archive?path=/",
        body=build_components_archive(redis_name),
        content_type="application/x-tar",
        timeout=30.0,
    )
    if archive_status != 200:
        detail = archive_body.decode("utf-8", errors="replace").strip()
        raise RuntimeError(f"Docker archive upload failed (HTTP {archive_status}): {detail}")

    docker_json(docker_host, "POST", f"/containers/{dapr_id}/start", expected=(204, 304))
    inspected = docker_json(docker_host, "GET", f"/containers/{dapr_id}/json", expected=(200,))
    http_address = extract_host_port(inspected, "3500/tcp")
    grpc_address = extract_host_port(inspected, "50001/tcp")
    wait_for_dapr_health(http_address)
    return f"http://{grpc_address}"


def main() -> None:
    """Run the complete native review queue integration test project."""
    reuse_endpoint = os.environ.get("HEXALITH_CHATBOT_TEST_DAPR_GRPC_ENDPOINT", "")
    docker_host = ""
    instance = ""
    try:
        if reuse_endpoint:
            grpc_endpoint = reuse_endpoint
        else:
            docker_host = resolve_docker_host()
            instance = f"chatbot-review-{secrets.token_hex(6)}"
            grpc_endpoint = start_disposable_stack(docker_host, instance)

        test_env = dict(os.environ, HEXALITH_CHATBOT_TEST_DAPR_GRPC_ENDPOINT=grpc_endpoint)
        subprocess.run(
            [
                "dotnet",
                "test",
                "--project",
                "tests/Hexalith.ChatBot.NativeReviewQueue.IntegrationTests/"
                "Hexalith.ChatBot.NativeReviewQueue.IntegrationTests.csproj",
                "--configuration",
                "Release",
                "--no-build",
                "--no-restore",
                "--minimum-expected-tests",
                "2",
            ],
            check=True,
            env=test_env,
        )
    finally:
        if docker_host and instance:
            cleanup_disposable_stack(docker_host, instance)


if __name__ == "__main__":
    main()
