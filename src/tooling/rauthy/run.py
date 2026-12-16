"""Run the isolated Full WebAPI OIDC contract from the repository checkout."""
from contextlib import contextmanager
import json
from pathlib import Path
import subprocess
import time

from fixture import _docker, free_port, rauthy

HERE = Path(__file__).resolve().parent
PROJECT = HERE.parents[1] / "Tests" / "RauthyContract"
NATS = "nats:2.14@sha256:504c5f01b1ad591c4b0d39730d444bfcd91035f801e90e8d3776e56539ea728d"


@contextmanager
def tickets():
    container = _docker("run", "-d", "-p", "127.0.0.1::4222", NATS, "-js")
    try:
        yield "nats://" + _docker("port", container, "4222/tcp")
    finally:
        _docker("rm", "-fv", container)


@contextmanager
def child(*command):
    with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as proc:
        try:
            yield proc
        finally:
            if proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    proc.kill()


def send(proc, value):
    print(value, file=proc.stdin, flush=True)


def expect(proc, step):
    if proc.stdout.readline().strip() != step:
        raise RuntimeError(f"Contract check failed before {step}")
    print(f"PASS {step}", flush=True)


def main():
    subprocess.run(["dotnet", "build", PROJECT, "-m:1", "-v:q", "-clp:NoSummary"], check=True)
    origin = f"http://localhost:{free_port()}"
    with tickets() as nats, rauthy(origin) as provider, child(
        "dotnet", PROJECT / "bin/Debug/net11.0/RauthyContract.dll"
    ) as host:
        public = dict(origin=origin, issuer=provider.issuer)
        send(host, json.dumps(dict(public, clientSecret=provider.client_secret, directoryKey=provider.directory_key, nats=nats)))
        expect(host, "ready")
        with child("node", HERE / "browser.mjs") as browser:
            send(browser, json.dumps(dict(public, users=provider.users)))
            expect(browser, "logged-in")
            provider.remove_groups("member")
            send(browser, "demoted")
            expect(browser, "demotion-verified")
            # Existing sessions must refresh against the new signing key without a restart.
            provider._api("/oidc/rotate_jwk", "POST")
            # 75-second tokens, 60-second BFF refresh lead. Cross the threshold
            # for the last login before making the parallel cookie requests.
            time.sleep(16)
            send(browser, "refresh")
            expect(browser, "refreshed")
            provider.revoke("member")
            time.sleep(16)
            send(browser, "logout")
            expect(browser, "done")
            browser.stdin.close()
            if browser.wait(timeout=10):
                raise RuntimeError("Browser check failed")
        send(host, "finish")
        if host.wait(timeout=90):
            raise RuntimeError("Server-side token checks failed")
        print("PASS expired access token rejected")


if __name__ == "__main__":
    main()
