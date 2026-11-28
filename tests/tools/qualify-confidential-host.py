#!/usr/bin/env python3
"""Run the ChatBot 8.8-P3-H browser fixture against a pinned Platform provider."""
import argparse
import base64
import hashlib
import json
import os
import re
from pathlib import Path
import secrets
import socket
import ssl
import subprocess
import sys
import time
import urllib.request
import xml.etree.ElementTree as ET


IMAGE = "quay.io/keycloak/keycloak@sha256:0aae0de7fca85525f727d3354df17896092de8bb26ae4c12d89c77e5df8cbce4"
OPERATION = "chatbot:probe-mount"
TEST_CLASS = "Hexalith.ChatBot.UI.E2E.Tests.Confidential.ConfidentialHostQualificationTests"


def realm(password, workload_secret):
    def mapper(attribute, claim):
        return dict(name=claim, protocol="openid-connect", protocolMapper="oidc-usermodel-attribute-mapper", config={
            "user.attribute": attribute, "claim.name": claim, "jsonType.label": "String",
            "id.token.claim": "true", "access.token.claim": "true", "introspection.token.claim": "true"})

    scopes = ["eventstore-audience.chatbot-host", "eventstore-audience.other-host", "eventstore-operation.chatbot.probe-mount"]
    clients = [dict(clientId="hexalith-chatbot-probe", enabled=True, publicClient=True,
        standardFlowEnabled=True, directAccessGrantsEnabled=False, redirectUris=["http://127.0.0.1:*/signin-oidc", "http://127.0.0.1:*"],
        defaultClientScopes=["profile"], optionalClientScopes=[],
        protocolMappers=[mapper("tenant", "eventstore:tenant"), mapper("actor-class", "projects_actor_class"),
            dict(name="mount-introspection-audience", protocol="openid-connect", protocolMapper="oidc-audience-mapper", config={
                "included.client.audience": "chatbot-qualification", "id.token.claim": "false", "access.token.claim": "true"}),
            dict(name="subject", protocol="openid-connect", protocolMapper="oidc-sub-mapper", config={
                "access.token.claim": "true", "introspection.token.claim": "true"})])]
    now = int(time.time())
    for workload in ("chatbot-qualification", "other-qualification"):
        grants = [dict(grantId=audience, revision=revision, clientId=workload, workload=workload, audience=audience,
            operations=[OPERATION], bindings={}, allowUnbound=True, allowQueryAuthorityDigest=False,
            notBefore=now - 10, expiresAt=now + 3600, revoked=False)
            for revision, audience in enumerate(("chatbot-host", "other-host"), 1)]
        clients.append(dict(clientId=workload, enabled=True, publicClient=False, secret=workload_secret,
            serviceAccountsEnabled=True, standardFlowEnabled=False, directAccessGrantsEnabled=False,
            fullScopeAllowed=False, defaultClientScopes=[], optionalClientScopes=scopes,
            attributes={"hexalith.workload-binding.workload": workload, "hexalith.workload-binding.grants": json.dumps(grants)},
            protocolMappers=[dict(name="workload-binding", protocol="openid-connect",
                protocolMapper="hexalith-workload-binding-v1", config={})]))
    users = [dict(id=actor_id, username=actor_class, enabled=True, emailVerified=True,
        firstName="Fixture", lastName="Actor", email=f"{actor_class}@example.test",
        attributes={"tenant": [tenant], "actor-class": [actor_class]}, credentials=[dict(type="password", value=password)])
        for actor_id, actor_class, tenant in (
            ("6cc63450-e376-4728-912a-404f883de433", "project-user", "fixture-tenant"),
            ("dcc63450-e376-4728-912a-404f883de434", "tenant-role", "fixture-tenant-role"))]
    return dict(realm="chatbot-probe", enabled=True, sslRequired="all", defaultSignatureAlgorithm="RS256", accessTokenLifespan=600,
        attributes={"hexalith.workload-binding.enabled": "true", "hexalith.workload-binding.signer-not-after": str(now + 1800)},
        clients=clients, users=users, clientScopes=[dict(name=scope, protocol="openid-connect", protocolMappers=[]) for scope in ["profile", *scopes]],
        clientProfiles={"profiles": [dict(name="workload-binding", executors=[dict(executor="hexalith-workload-binding-v1", configuration={})])]},
        clientPolicies={"policies": [dict(name="workload-binding", enabled=True,
            conditions=[dict(condition="any-client", configuration={})], profiles=["workload-binding"])]})


def redact(output, values):
    for value in values:
        output = output.replace(value, "[redacted]")
    return re.sub(r"eyJ[A-Za-z0-9_-]+\.eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+", "[redacted-token]", output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform_provider", type=Path)
    parser.add_argument("assembly", type=Path)
    parser.add_argument("results", type=Path)
    args = parser.parse_args()
    provider = args.platform_provider.resolve(strict=True)
    assembly = args.assembly.resolve(strict=True)
    results = args.results.resolve()
    sys.path.insert(0, str(provider.parent.parent))
    from component_fixture import ComponentFixture, command

    with ComponentFixture("chatbot-p3h-" + secrets.token_hex(6)) as fixture:
        directory = fixture.directory
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            port = listener.getsockname()[1]
        authority = f"https://localhost:{port}/realms/chatbot-probe/"
        password, workload_secret, admin_secret = (secrets.token_urlsafe(32) for _ in range(3))
        fixture.secrets.extend([password, workload_secret, admin_secret])
        cert, key = directory / "tls.pem", directory / "tls.key"
        command("openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1", "-subj", "/CN=localhost",
                "-addext", "subjectAltName=DNS:localhost", "-keyout", str(key), "-out", str(cert))
        realm_file = directory / "chatbot-probe-realm.json"
        realm_file.write_text(json.dumps(realm(password, workload_secret)), encoding="utf-8")
        command("docker", "run", "--detach", "--rm", "--name", fixture.name,
            "--label", "hexalith.component.fixture=" + fixture.owner_token, "--user", f"{os.getuid()}:{os.getgid()}",
            "--publish", f"127.0.0.1:{port}:8443", "--env", "KC_BOOTSTRAP_ADMIN_USERNAME=probe-admin",
            "--env", "KC_BOOTSTRAP_ADMIN_PASSWORD=" + admin_secret,
            "--volume", f"{provider}:/opt/keycloak/providers/workload-binding.jar:ro", "--volume", f"{directory}:/component:ro",
            "--volume", f"{realm_file}:/opt/keycloak/data/import/chatbot-probe-realm.json:ro",
            IMAGE, "start-dev", "--import-realm", "--http-enabled=false", "--hostname=" + authority.split("/realms/")[0],
            "--https-certificate-file=/component/tls.pem", "--https-certificate-key-file=/component/tls.key")
        tls = ssl.create_default_context(cafile=str(cert))
        deadline = time.monotonic() + 120
        while True:
            try:
                with urllib.request.urlopen(authority + ".well-known/openid-configuration", context=tls, timeout=5) as response:
                    if json.load(response)["issuer"] == authority.rstrip("/"):
                        break
            except OSError:
                pass
            if time.monotonic() >= deadline:
                raise RuntimeError("Disposable identity issuer did not become ready.")
            time.sleep(0.5)
        public_key = command("openssl", "x509", "-in", str(cert), "-pubkey", "-noout")
        spki = subprocess.run(["openssl", "pkey", "-pubin", "-outform", "DER"],
            input=public_key.encode(), check=True, capture_output=True).stdout
        browser_spki = base64.b64encode(hashlib.sha256(spki).digest()).decode()
        settings = directory / "fixture.json"
        settings.write_text(json.dumps(dict(authority=authority, password=password, workloadSecret=workload_secret,
            adminSecret=admin_secret, browserSpki=browser_spki)), encoding="utf-8")
        fixture.emit(dict(issuerReady=True, image=IMAGE, platformProviderSha256=hashlib.sha256(provider.read_bytes()).hexdigest()))
        native_results = directory / "native-results.xml"
        command_line = ["dotnet", str(assembly), "-noLogo", "-noColor", "-explicit", "on", "-showLiveOutput", "-class", TEST_CLASS, "-result-xml", str(native_results)]
        # The authenticator and fixture client use standard OpenSSL validation with this run's private trust root.
        env = dict(os.environ, CHATBOT_CONFIDENTIAL_FIXTURE=str(settings), SSL_CERT_FILE=str(cert),
            Authentication__OpenIdConnect__Authority=authority.rstrip("/"),
            Authentication__OpenIdConnect__ClientId="hexalith-chatbot-probe",
            Authentication__OpenIdConnect__Audience="hexalith-chatbot-probe",
            Authentication__OpenIdConnect__Issuer=authority.rstrip("/"), Logging__LogLevel__Default="Warning")
        env["Logging__LogLevel__Microsoft.AspNetCore"] = "Warning"
        child = subprocess.run(command_line, env=env, timeout=240, capture_output=True, text=True, check=False)
        print(redact(child.stdout + child.stderr, fixture.secrets), end="")
        if native_results.is_file():
            results.write_text(redact(native_results.read_text(encoding="utf-8"), fixture.secrets), encoding="utf-8")
        fixture.emit(dict(xunitExitCode=child.returncode))
        if child.returncode == 0:
            assembly_result = ET.parse(results).getroot().find("assembly")
            if assembly_result is None or assembly_result.get("total") != "1" or assembly_result.get("passed") != "1":
                raise RuntimeError("The exact qualification test did not report a native pass.")
        return child.returncode


if __name__ == "__main__":
    sys.exit(main())
